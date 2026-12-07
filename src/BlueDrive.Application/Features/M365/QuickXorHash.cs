namespace BlueDrive.Application.Features.M365;

/// <summary>
/// QuickXorHash, the hash OneDrive for Business and SharePoint report for every file (<c>file.hashes.quickXorHash</c>, base64), written from
/// Microsoft's description (https://learn.microsoft.com/en-us/onedrive/developer/code-snippets/quickxorhash): byte <c>i</c> of the content is
/// XORed into a 160-bit block at bit <c>(i * 11) mod 160</c>, wrapping round; the content length (8 bytes, little-endian) is XORed into the last
/// 8 bytes of the block. Streaming: <see cref="Append"/> any number of times, then <see cref="Finish"/>.
/// </summary>
public sealed class QuickXorHash
{
    private const int WidthInBits = 160, Shift = 11;
    private readonly byte[] _block = new byte[WidthInBits / 8];
    private long _length;
    /// <summary>Bit position of the next byte: <c>(length * 11) mod 160</c>.</summary>
    private int _position;

    public void Append(ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            if (b != 0)
            {
                // The byte covers bits [position, position + 8) of the 160-bit block (little-endian bit order), wrapping round.
                var byteIndex = _position >> 3;
                var bit = _position & 7;
                var spread = (ushort)(b << bit);
                _block[byteIndex] ^= (byte)spread;
                if (bit != 0) _block[(byteIndex + 1) % _block.Length] ^= (byte)(spread >> 8);
            }
            _position += Shift;
            if (_position >= WidthInBits) _position -= WidthInBits;
        }
        _length += data.Length;
    }

    public byte[] Finish()
    {
        var result = (byte[])_block.Clone();
        Span<byte> length = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(length, _length);
        for (var i = 0; i < 8; i++) result[result.Length - 8 + i] ^= length[i];
        return result;
    }

    /// <summary>The base64 form Graph returns.</summary>
    public string FinishBase64() => Convert.ToBase64String(Finish());

    public static string Of(ReadOnlySpan<byte> data)
    {
        var h = new QuickXorHash();
        h.Append(data);
        return h.FinishBase64();
    }
}
