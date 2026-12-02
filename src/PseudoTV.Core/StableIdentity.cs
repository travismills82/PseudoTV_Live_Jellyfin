using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PseudoTV.Core;

internal static class StableIdentity
{
    public static Guid ForChannel(string key) =>
        FromHash(SHA256.HashData(Encoding.UTF8.GetBytes("PseudoTV.Core/auto/v1/" + key)));

    public static Guid ForProgramme(Guid channelId, DateTimeOffset start)
    {
        Span<byte> input = stackalloc byte[24];
        channelId.TryWriteBytes(input);
        BinaryPrimitives.WriteInt64LittleEndian(input[16..], start.UtcTicks);
        return FromHash(SHA256.HashData(input));
    }

    public static ulong Seed(Guid channelId, Guid scopeId, long index, ulong salt)
    {
        Span<byte> input = stackalloc byte[48];
        channelId.TryWriteBytes(input);
        scopeId.TryWriteBytes(input[16..]);
        BinaryPrimitives.WriteInt64LittleEndian(input[32..], index);
        BinaryPrimitives.WriteUInt64LittleEndian(input[40..], salt);
        return BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(input));
    }

    private static Guid FromHash(ReadOnlySpan<byte> hash)
    {
        Span<byte> bytes = stackalloc byte[16];
        hash[..16].CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
