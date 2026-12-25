using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace ClubControl.Shared.Games;

/// <summary>Work that could not be finished, with a reason the admin can act on.</summary>
public sealed class GameWorkException : Exception
{
    public GameWorkProblem Problem { get; }

    public GameWorkException(GameWorkProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;
}

/// <summary>
/// Copies one game from another PC. Only files this PC does not have yet are copied. They first go into
/// <see cref="GameFolder.IncomingName"/> (next to the game's folder, so with the same Windows rights) and move into the game's folder when everything is there and its checksums are right, so
/// a game that worked before keeps working if the copy never finishes. Starting again goes on where it stopped.
/// Nothing that is only on this PC (saved games) is ever deleted.
/// </summary>
public sealed class GameReceiver
{
    /// <summary>Stays free on the disk, so that Windows and the games keep working.</summary>
    public const long KeepFreeBytes = 5L * 1024 * 1024 * 1024;

    /// <summary>What an interrupted copy left behind is thrown away after this long.</summary>
    public static readonly TimeSpan KeepIncoming = TimeSpan.FromDays(3);

    // Several at once: most games are thousands of small files, and waiting for each one alone would take most of the time.
    private const int Connections = 4;
    private const int MaxManifestBytes = 64 * 1024 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);

    private readonly string _root;
    private readonly IPEndPoint _sender;
    private readonly string _id;
    private readonly string _game;
    private readonly string _manifestSha256;
    private readonly Func<long> _freeBytes;
    private readonly IPAddress? _from;
    private readonly Action? _flushDisk;

    private readonly string _gameFolder;
    private readonly string _incoming;
    private long _done;

    /// <summary>Bytes of the game this PC already has.</summary>
    public long DoneBytes => Interlocked.Read(ref _done);
    public long TotalBytes { get; private set; }
    public byte[] ManifestBytes { get; private set; } = Array.Empty<byte>();

    /// <param name="freeBytes">Free space on the disk of the games folder.</param>
    /// <param name="from">Own address to connect from; only the tests need it.</param>
    /// <param name="flushDisk">Makes sure that everything written so far is really on the disk.</param>
    public GameReceiver(GameRoots roots, GameWorkOrder order, int port, Func<long> freeBytes, IPAddress? from = null, Action? flushDisk = null)
    {
        if (!GameRoots.IsGameId(order.Game))
            throw new GameWorkException(GameWorkProblem.Other, "Wrong game name.");

        var (root, name) = roots.Find(order.Game);
        _root = root;
        _sender = new IPEndPoint(IPAddress.Parse(order.SenderAddress), port);
        _id = order.Id;
        _game = order.Game;
        _manifestSha256 = order.ManifestSha256;
        _freeBytes = freeBytes;
        _from = from;
        _flushDisk = flushDisk;
        _gameFolder = GameFolder.PathIn(root, name);
        _incoming = Path.Combine(root, GameFolder.IncomingName, name);
    }

    public async Task<GameManifest> RunAsync(CancellationToken stop)
    {
        using var first = new Connection(ConnectAsync);
        ManifestBytes = await ReadManifestAsync(first, stop);
        var manifest = GameManifest.Parse(ManifestBytes);
        if (!manifest.Game.Equals(_game, StringComparison.Ordinal))
            throw new GameWorkException(GameWorkProblem.FilesChanged, "The list is for another game.");

        TotalBytes = manifest.TotalBytes();
        var needed = await Task.Run(() => manifest.Files.Where(file => !IsHere(file)).ToList(), stop);
        Interlocked.Add(ref _done, TotalBytes - needed.Sum(file => file.Size));

        CheckSpace(needed);
        await CopyAllAsync(first, needed, stop);

        await Task.Run(() => MoveIntoPlace(manifest, needed, stop), CancellationToken.None);
        return manifest;
    }

    /// <summary>Same size and same time as on the other PC: the same file, without reading it.</summary>
    private bool IsHere(GameFile file)
    {
        var here = new FileInfo(GameFolder.PathIn(_gameFolder, file.Path));
        return here.Exists && here.Length == file.Size && (here.LastWriteTimeUtc - file.ModifiedUtc).Duration() < TimeSpan.FromSeconds(2);
    }

    private void CheckSpace(List<GameFile> needed)
    {
        var alreadyIncoming = needed.Sum(file => Math.Min(file.Size, LengthOf(GameFolder.PathIn(_incoming, file.Path))));
        var missing = needed.Sum(file => file.Size) - alreadyIncoming + KeepFreeBytes - _freeBytes();
        if (needed.Count > 0 && missing > 0)
            throw new GameWorkException(GameWorkProblem.NotEnoughSpace, $"{Math.Ceiling(missing / (1024.0 * 1024 * 1024)):0} GB");
    }

    private static long LengthOf(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

    // ---- copying ----

    private async Task CopyAllAsync(Connection first, List<GameFile> needed, CancellationToken stop)
    {
        var waiting = new ConcurrentQueue<GameFile>(needed);
        using var oneFailed = CancellationTokenSource.CreateLinkedTokenSource(stop);

        async Task CopyWaitingAsync(Connection connection)
        {
            using var _ = connection;
            try
            {
                while (waiting.TryDequeue(out var file))
                    await CopyFileAsync(connection, file, oneFailed.Token);
            }
            catch
            {
                oneFailed.Cancel(); // no need to go on with the others
                throw;
            }
        }

        var workers = Enumerable.Range(0, Math.Clamp(needed.Count, 1, Connections))
            .Select(i => Task.Run(() => CopyWaitingAsync(i == 0 ? first : new Connection(ConnectAsync)), CancellationToken.None))
            .ToList();
        try
        {
            await Task.WhenAll(workers);
        }
        catch (Exception)
        {
            stop.ThrowIfCancellationRequested();

            // The first real reason, not the "cancelled" of the others that were stopped because of it.
            var reason = workers.Where(w => w.IsFaulted).SelectMany(w => w.Exception!.InnerExceptions).OrderBy(ex => ex is GameWorkException ? 0 : 1).First();

            // It could be reached before, so it is not a firewall in the way: that PC has just stopped sending.
            if (reason is GameWorkException { Problem: GameWorkProblem.CannotConnect })
                throw new GameWorkException(GameWorkProblem.ConnectionLost, reason.Message, reason);
            throw reason;
        }
    }

    private async Task CopyFileAsync(Connection connection, GameFile file, CancellationToken stop)
    {
        // What a power cut left in the file can be wrong. Then it is copied once more from the start.
        if (await TryCopyFileAsync(connection, file, stop) || await TryCopyFileAsync(connection, file, stop))
            return;

        throw new GameWorkException(GameWorkProblem.FilesChanged, file.Path);
    }

    private async Task<bool> TryCopyFileAsync(Connection connection, GameFile file, CancellationToken stop)
    {
        var path = GameFolder.PathIn(_incoming, file.Path);
        var counted = 0L;
        try
        {
            GameFolder.RefuseLinks(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var here = LengthOf(path);
            await using (var target = await OpenIncomingAsync(path, here > file.Size ? FileMode.Create : FileMode.OpenOrCreate, stop))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                void Count(ReadOnlySpan<byte> data)
                {
                    hash.AppendData(data);
                    counted += data.Length;
                    Interlocked.Add(ref _done, data.Length);
                }

                int count;
                while ((count = await target.ReadAsync(connection.Buffer, stop)) > 0)
                    Count(connection.Buffer.AsSpan(0, count));

                if (target.Length < file.Size)
                {
                    var length = await connection.AskAsync(new GameFileRequest(_id, file.Path, target.Length), stop);
                    if (length != file.Size - target.Length)
                        throw new GameWorkException(GameWorkProblem.FilesChanged, file.Path);

                    while (length > 0)
                    {
                        count = await connection.ReadAsync(length, stop);
                        Count(connection.Buffer.AsSpan(0, count));
                        await target.WriteAsync(connection.Buffer.AsMemory(0, count), stop);
                        length -= count;
                    }
                }

                if (Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    if (file.Size > GameWire.BufferSize)
                        target.Flush(flushToDisk: true); // a power cut now must not leave a big file with holes
                    return true;
                }

                target.SetLength(0);
            }

            Interlocked.Add(ref _done, -counted);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) // the disk: network failures arrive as GameWorkException
        {
            throw new GameWorkException(GameWorkProblem.CannotWrite, ex.Message, ex);
        }
    }

    /// <summary>Like <see cref="WithFile"/>: after a lost connection the virus scanner may still be looking at the unfinished file.</summary>
    private static async Task<FileStream> OpenIncomingAsync(string path, FileMode mode, CancellationToken stop)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, mode, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.Asynchronous);
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(500, stop);
            }
        }
    }

    private void MoveIntoPlace(GameManifest manifest, List<GameFile> needed, CancellationToken stop)
    {
        // Small files may still be on their way to the disk. After a power cut they would have the right size and date but
        // nothing in them, and would never be copied again.
        if (needed.Count > 0)
            _flushDisk?.Invoke();

        // First all of them are tried: one that is in use (the last player left the game open), or that the virus scanner has taken
        // away since it was copied, must not leave the game half new.
        foreach (var file in needed)
        {
            stop.ThrowIfCancellationRequested();
            WithFile(file.Path, () =>
            {
                MakeReplaceable(GameFolder.PathIn(_gameFolder, file.Path));
                CheckIncoming(file);
            });
        }

        // From here on it only takes a moment and is not interrupted: a game that is half old and half new does not work.
        stop.ThrowIfCancellationRequested();
        foreach (var file in needed)
        {
            WithFile(file.Path, () =>
            {
                var from = GameFolder.PathIn(_incoming, file.Path);
                var to = GameFolder.PathIn(_gameFolder, file.Path);
                GameFolder.RefuseLinks(_root, from);
                GameFolder.RefuseLinks(_root, to);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.SetLastWriteTimeUtc(from, file.ModifiedUtc);
                File.Move(from, to, overwrite: true);
            });
        }

        foreach (var folder in manifest.EmptyFolders)
        {
            WithFile(folder, () =>
            {
                var path = GameFolder.PathIn(_gameFolder, folder);
                GameFolder.RefuseLinks(_root, path);
                Directory.CreateDirectory(path);
            });
        }

        WithFile(GameFolder.IncomingName, () =>
        {
            GameFolder.RefuseLinks(_root, _incoming);
            DeleteIncoming(_incoming);
            DeleteWhenEmpty(Path.Combine(_root, GameFolder.IncomingName));
        });
    }

    /// <summary>Throws when this file of the old game cannot be replaced now.</summary>
    private void MakeReplaceable(string path)
    {
        GameFolder.RefuseLinks(_root, path);
        if (!File.Exists(path))
            return;

        File.SetAttributes(path, FileAttributes.Normal); // Windows refuses to replace a read-only file
        using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); // a running program can be read, but not written
    }

    private void CheckIncoming(GameFile file)
    {
        var path = GameFolder.PathIn(_incoming, file.Path);
        GameFolder.RefuseLinks(_root, path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length != file.Size)
            throw new IOException($"{file.Path} has {stream.Length} bytes, not {file.Size}.");
    }

    /// <summary>Tries for about two seconds: a virus scanner that looks at a file for a moment is no reason to give up.</summary>
    private static void WithFile(string name, Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5)
                    throw new GameWorkException(GameWorkProblem.CannotWrite, name, ex);
                Thread.Sleep(500);
            }
        }
    }

    /// <summary>Throws away what copies that never went on have left (at the start of the client).</summary>
    public static void CleanUp(string root, DateTime nowUtc)
    {
        var incoming = new DirectoryInfo(Path.Combine(root, GameFolder.IncomingName));
        if (!incoming.Exists)
            return;

        GameFolder.RefuseLinks(root, incoming.FullName);
        foreach (var game in incoming.EnumerateDirectories("*", GameFolder.TopLevel).ToList())
        {
            var lastWrite = game.EnumerateFileSystemInfos("*", GameFolder.AllBelow).Select(f => f.LastWriteTimeUtc).Append(game.LastWriteTimeUtc).Max();
            if (nowUtc - lastWrite > KeepIncoming)
                DeleteIncoming(game.FullName);
        }

        DeleteWhenEmpty(incoming.FullName);
    }

    private static void DeleteIncoming(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static void DeleteWhenEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    // ---- the connection to the other PC ----

    private async Task<byte[]> ReadManifestAsync(Connection connection, CancellationToken stop)
    {
        var length = await connection.AskAsync(new GameFileRequest(_id, null, 0), stop);
        if (length is <= 0 or > MaxManifestBytes)
            throw new GameWorkException(GameWorkProblem.FilesChanged, "No list of files.");

        var bytes = new byte[length];
        for (var got = 0; got < length;)
        {
            var count = await connection.ReadAsync(length - got, stop);
            connection.Buffer.AsSpan(0, count).CopyTo(bytes.AsSpan(got));
            got += count;
        }

        if (!GameManifest.Sha256Of(bytes).Equals(_manifestSha256, StringComparison.OrdinalIgnoreCase))
            throw new GameWorkException(GameWorkProblem.FilesChanged, "The list of files is not the one the server signed.");
        return bytes;
    }

    private async Task<TcpClient> ConnectAsync(CancellationToken stop)
    {
        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            if (_from is not null)
                client.Client.Bind(new IPEndPoint(_from, 0));
            await client.ConnectAsync(_sender, timeout.Token);
            return client;
        }
        catch (Exception ex) when (ex is SocketException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
        {
            client.Dispose();
            throw new GameWorkException(GameWorkProblem.CannotConnect, _sender.Address.ToString(), ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Connects when it is first needed, and again when the other PC closed it because nothing was asked for a while.</summary>
    private sealed class Connection : IDisposable
    {
        private readonly Func<CancellationToken, Task<TcpClient>> _connect;
        private TcpClient? _client;

        public byte[] Buffer { get; } = new byte[GameWire.BufferSize];

        public Connection(Func<CancellationToken, Task<TcpClient>> connect) => _connect = connect;

        /// <summary>Asks for a file and gives the number of bytes that follow.</summary>
        public async Task<long> AskAsync(GameFileRequest request, CancellationToken stop)
        {
            var usedBefore = _client is not null;
            GameFileReply reply;
            try
            {
                reply = await AskOnceAsync(request, stop);
            }
            catch (GameWorkException ex) when (usedBefore && ex.Problem == GameWorkProblem.ConnectionLost)
            {
                reply = await AskOnceAsync(request, stop);
            }

            return reply.Found ? reply.Length : throw new GameWorkException(GameWorkProblem.FilesChanged, request.File ?? "");
        }

        private async Task<GameFileReply> AskOnceAsync(GameFileRequest request, CancellationToken stop)
        {
            _client ??= await _connect(stop);
            var stream = _client.GetStream();
            return await GuardAsync(async token =>
            {
                await GameWire.SendAsync(stream, request, token);
                return await GameWire.ReceiveAsync<GameFileReply>(stream, token) ?? throw new EndOfStreamException();
            }, stop);
        }

        /// <summary>Reads the next piece into <see cref="Buffer"/>, never more than <paramref name="atMost"/>.</summary>
        public Task<int> ReadAsync(long atMost, CancellationToken stop) => GuardAsync(async token =>
        {
            var count = await _client!.GetStream().ReadAsync(Buffer.AsMemory(0, (int)Math.Min(Buffer.Length, atMost)), token);
            return count > 0 ? count : throw new EndOfStreamException();
        }, stop);

        private async Task<T> GuardAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken stop)
        {
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(stop);
            silence.CancelAfter(GameWire.Silence);
            try
            {
                return await action(silence.Token);
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
            {
                Dispose();
                throw new GameWorkException(GameWorkProblem.ConnectionLost, ex.Message, ex);
            }
        }

        public void Dispose()
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
