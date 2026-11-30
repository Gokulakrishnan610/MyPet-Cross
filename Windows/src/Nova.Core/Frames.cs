using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Nova.Core;

public class LinkException : Exception
{
    public LinkException(string message) : base(message) { }
}

public static class Frames
{
    public const int Max = 256_000;

    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value, NovaLink.Json);
        if (body.Length > Max) throw new LinkException("The message is too large.");
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, token);
        await stream.FlushAsync(token);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await ReadExactAsync(stream, header, token);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length is < 1 or > Max) throw new LinkException("The other side sent an invalid message.");
        var body = new byte[length];
        await ReadExactAsync(stream, body, token);
        try { return JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(body), NovaLink.Json)!; }
        catch (JsonException) { throw new LinkException("The other side sent an invalid message."); }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), token);
            if (n == 0) throw new LinkException("The connection closed.");
            read += n;
        }
    }
}
