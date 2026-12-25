using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace ClubControl.Shared.Games;

/// <summary>
/// Lets other PCs copy a game from this one. It listens only while the server has asked this PC to send something, gives files
/// only to the PC the server named, and only files that are on the game's list.
/// </summary>
public sealed class GameSender : IDisposable
{
    public const int DefaultPort = 5052;

    /// <summary>
    /// An offer nobody has used for this long is over. The server closes offers itself, so this is only for when the server is gone.
    /// Long, because a PC that goes on with a big game first reads what it already has and asks for nothing meanwhile.
    /// </summary>
    public static readonly TimeSpan OfferLifetime = TimeSpan.FromHours(2);

    private const int MaxConnections = 32;

    private sealed class OpenOffer
    {
        public required GameOffer Offer { get; init; }
        public required byte[] Manifest { get; init; }
        public required HashSet<string> Files { get; init; }
        public required IPAddress Receiver { get; init; }
        public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;
        public CancellationTokenSource Stop { get; } = new();
    }

    private readonly IPAddress _address;
    private readonly int _port;
    private readonly GameRoots _roots;
    private readonly Action<string, Exception> _log;
    private readonly ConcurrentDictionary<string, OpenOffer> _offers = new();
    private readonly object _lock = new();
    private TcpListener? _listener;
    private int _connections;

    public GameSender(GameRoots roots, Action<string, Exception> log, IPAddress? address = null, int port = DefaultPort)
    {
        _roots = roots;
        _log = log;
        _address = address ?? IPAddress.Any;
        _port = port;
    }

    /// <summary>Another PC is allowed to copy from this one right now.</summary>
    public bool IsSending => !_offers.IsEmpty;

    public void Open(GameOffer offer, byte[] manifestBytes, GameManifest manifest)
    {
        var receiver = IPAddress.Parse(offer.ReceiverAddress);
        lock (_lock)
        {
            if (_listener is null)
            {
                var listener = new TcpListener(_address, _port);
                listener.Start();
                _listener = listener;
                _ = AcceptAsync(listener);
            }

            _offers[offer.Id] = new OpenOffer
            {
                Offer = offer,
                Manifest = manifestBytes,
                Files = manifest.Files.Select(file => file.Path).ToHashSet(),
                Receiver = receiver,
            };
        }
    }

    public void Close(string id)
    {
        lock (_lock)
        {
            if (_offers.TryRemove(id, out var offer))
                offer.Stop.Cancel();
            StopListeningWhenUnused();
        }
    }

    /// <summary>Ends everything at once: somebody wants to play on this PC.</summary>
    public void CloseAll()
    {
        foreach (var id in _offers.Keys)
            Close(id);
    }

    /// <summary>Called now and then: forgets offers whose receiver never came or disappeared.</summary>
    public void CloseUnused(DateTime nowUtc)
    {
        foreach (var (id, offer) in _offers)
        {
            if (nowUtc - offer.LastUsedUtc > OfferLifetime)
                Close(id);
        }
    }

    private void StopListeningWhenUnused()
    {
        if (!_offers.IsEmpty || _listener is null)
            return;

        _listener.Stop();
        _listener = null;
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or InvalidOperationException)
            {
                lock (_lock)
                {
                    if (!ReferenceEquals(_listener, listener))
                        return; // stopped on purpose
                }

                _log("GameSender.Accept", ex); // one connection failed, the next one may work
                await Task.Delay(200);
                continue;
            }

            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        if (Interlocked.Increment(ref _connections) > MaxConnections)
        {
            Interlocked.Decrement(ref _connections);
            return;
        }

        try
        {
            client.NoDelay = true;
            var from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4();
            var stream = client.GetStream();
            var buffer = new byte[GameWire.BufferSize];

            using var silence = new CancellationTokenSource(GameWire.Silence);
            while (await GameWire.ReceiveAsync<GameFileRequest>(stream, silence.Token) is { } request)
            {
                if (!_offers.TryGetValue(request.Id, out var offer))
                    return; // not (or no longer) allowed: no answer at all
                if (!offer.Receiver.Equals(from))
                {
                    _log("GameSender", new UnauthorizedAccessException($"{from} asked for a game that is meant for {offer.Receiver}."));
                    return;
                }

                using var stop = CancellationTokenSource.CreateLinkedTokenSource(offer.Stop.Token, silence.Token);
                await AnswerAsync(stream, offer, request, buffer, silence, stop.Token);
                silence.CancelAfter(GameWire.Silence);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
            // The other PC went away or this one is needed; the receiver sees a closed connection and the server tries again.
        }
        catch (Exception ex)
        {
            _log("GameSender.Serve", ex);
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    private async Task AnswerAsync(Stream stream, OpenOffer offer, GameFileRequest request, byte[] buffer, CancellationTokenSource silence, CancellationToken stop)
    {
        offer.LastUsedUtc = DateTime.UtcNow;
        if (request.File is null)
        {
            await GameWire.SendAsync(stream, new GameFileReply(true, offer.Manifest.Length), stop);
            await stream.WriteAsync(offer.Manifest, stop);
            return;
        }

        using var file = Open(offer, request);
        if (file is null)
        {
            await GameWire.SendAsync(stream, new GameFileReply(false, 0), stop);
            return;
        }

        var left = file.Length - request.Offset;
        await GameWire.SendAsync(stream, new GameFileReply(true, left), stop);
        file.Position = request.Offset;
        while (left > 0)
        {
            var count = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), stop);
            if (count == 0)
                throw new IOException("The file became shorter while it was being sent.");

            await stream.WriteAsync(buffer.AsMemory(0, count), stop);
            left -= count;
            offer.LastUsedUtc = DateTime.UtcNow;
            silence.CancelAfter(GameWire.Silence);
        }
    }

    private FileStream? Open(OpenOffer offer, GameFileRequest request)
    {
        if (!offer.Files.Contains(request.File!))
            return null;

        try
        {
            var (root, name) = _roots.Find(offer.Offer.Game);
            var path = GameFolder.PathIn(GameFolder.PathIn(root, name), request.File!);
            GameFolder.RefuseLinks(root, path);
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1,
                FileOptions.SequentialScan | FileOptions.Asynchronous);
            if (request.Offset >= 0 && request.Offset <= file.Length)
                return file;

            file.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose() => CloseAll();
}
