using System.Buffers.Binary;
using System.Text.Json;

namespace ClubControl.Shared.Games;

/// <summary>Asks for one file of the game, from <paramref name="Offset"/> on. No file name = the list of files itself.</summary>
public sealed record GameFileRequest(string Id, string? File, long Offset);

/// <summary>In front of the contents: how many bytes follow, or that there is no such file.</summary>
public sealed record GameFileReply(bool Found, long Length);

/// <summary>
/// How two gaming PCs talk while copying: a small message (4 bytes length, then JSON), and after a reply the contents of the
/// file as they are. One connection is used for many files, one after the other.
/// </summary>
internal static class GameWire
{
    public const int BufferSize = 1024 * 1024;

    /// <summary>A PC that says nothing for this long is gone (switched off, cable pulled).</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    private const int MaxMessage = 64 * 1024;

    public static async Task SendAsync<T>(Stream stream, T message, CancellationToken stop)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message);
        var frame = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, json.Length);
        json.CopyTo(frame, 4);
        await stream.WriteAsync(frame, stop);
    }

    /// <summary>Null when the other side closed the connection between two messages.</summary>
    public static async Task<T?> ReceiveAsync<T>(Stream stream, CancellationToken stop) where T : class
    {
        var header = new byte[4];
        var got = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, stop);
        if (got == 0)
            return null;

        var length = got < 4 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessage)
            throw new InvalidDataException("Not a CTime message.");

        var json = new byte[length];
        await stream.ReadExactlyAsync(json, stop);
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a CTime message.", ex);
        }
    }
}
