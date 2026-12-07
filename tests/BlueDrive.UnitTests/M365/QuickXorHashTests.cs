using BlueDrive.Application.Features.M365;
using FluentAssertions;

namespace BlueDrive.UnitTests.M365;

/// <summary>
/// BlueDrive's QuickXorHash against Microsoft's published reference implementation (copied verbatim below, from
/// https://learn.microsoft.com/en-us/onedrive/developer/code-snippets/quickxorhash, read 07/12/2026). Microsoft publishes no test vectors.
/// </summary>
public class QuickXorHashTests
{
    [Fact]
    public void Empty_content_hashes_to_zeros()
        => QuickXorHash.Of([]).Should().Be(Convert.ToBase64String(new byte[20]));

    [Theory]
    [InlineData(1)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(159)]
    [InlineData(160)]
    [InlineData(161)]
    [InlineData(1000)]
    [InlineData(65_537)]
    [InlineData(3_000_001)]
    public void Matches_the_reference_whatever_the_chunks(int size)
    {
        var data = new byte[size];
        new Random(size).NextBytes(data);
        var expected = Convert.ToBase64String(new MicrosoftReference().ComputeHash(data));

        QuickXorHash.Of(data).Should().Be(expected);
        // Streamed in uneven pieces, like a download in ranges.
        var random = new Random(size + 1);
        var h = new QuickXorHash();
        for (var at = 0; at < size;)
        {
            var n = Math.Min(size - at, random.Next(1, 40_000));
            h.Append(data.AsSpan(at, n));
            at += n;
        }
        h.FinishBase64().Should().Be(expected);
    }

    [Fact]
    public void Matches_the_reference_on_all_byte_values()
    {
        var data = Enumerable.Range(0, 4096).Select(i => (byte)(i * 7 + i / 256)).ToArray();
        QuickXorHash.Of(data).Should().Be(Convert.ToBase64String(new MicrosoftReference().ComputeHash(data)));
    }

#pragma warning disable // Microsoft's code as published.
    private sealed class MicrosoftReference : System.Security.Cryptography.HashAlgorithm
    {
        private const int BitsInLastCell = 32;
        private const byte Shift = 11;
        private const int Threshold = 600;
        private const byte WidthInBits = 160;

        private UInt64[] _data;
        private Int64 _lengthSoFar;
        private int _shiftSoFar;

        public MicrosoftReference()
        {
            this.Initialize();
        }

        protected override void HashCore(byte[] array, int ibStart, int cbSize)
        {
            unchecked
            {
                int currentShift = this._shiftSoFar;

                // The bitvector where we'll start xoring
                int vectorArrayIndex = currentShift / 64;

                // The position within the bit vector at which we begin xoring
                int vectorOffset = currentShift % 64;
                int iterations = Math.Min(cbSize, MicrosoftReference.WidthInBits);

                for (int i = 0; i < iterations; i++)
                {
                    bool isLastCell = vectorArrayIndex == this._data.Length - 1;
                    int bitsInVectorCell = isLastCell ? MicrosoftReference.BitsInLastCell : 64;

                    // There's at least 2 bitvectors before we reach the end of the array
                    if (vectorOffset <= bitsInVectorCell - 8)
                    {
                        for (int j = ibStart + i; j < cbSize + ibStart; j += MicrosoftReference.WidthInBits)
                        {
                            this._data[vectorArrayIndex] ^= (ulong)array[j] << vectorOffset;
                        }
                    }
                    else
                    {
                        int index1 = vectorArrayIndex;
                        int index2 = isLastCell ? 0 : (vectorArrayIndex + 1);
                        byte low = (byte)(bitsInVectorCell - vectorOffset);

                        byte xoredByte = 0;
                        for (int j = ibStart + i; j < cbSize + ibStart; j += MicrosoftReference.WidthInBits)
                        {
                            xoredByte ^= array[j];
                        }
                        this._data[index1] ^= (ulong)xoredByte << vectorOffset;
                        this._data[index2] ^= (ulong)xoredByte >> low;
                    }
                    vectorOffset += MicrosoftReference.Shift;
                    while (vectorOffset >= bitsInVectorCell)
                    {
                        vectorArrayIndex = isLastCell ? 0 : vectorArrayIndex + 1;
                        vectorOffset -= bitsInVectorCell;
                    }
                }

                // Update the starting position in a circular shift pattern
                this._shiftSoFar = (this._shiftSoFar + MicrosoftReference.Shift * (cbSize % MicrosoftReference.WidthInBits)) % MicrosoftReference.WidthInBits;
            }

            this._lengthSoFar += cbSize;
        }

        protected override byte[] HashFinal()
        {
            // Create a byte array big enough to hold all our data
            byte[] rgb = new byte[(MicrosoftReference.WidthInBits - 1) / 8 + 1];

            // Block copy all our bitvectors to this byte array
            for (Int32 i = 0; i < this._data.Length - 1; i++)
            {
                Buffer.BlockCopy(
                    BitConverter.GetBytes(this._data[i]), 0,
                    rgb, i * 8,
                    8);
            }

            Buffer.BlockCopy(
                BitConverter.GetBytes(this._data[this._data.Length - 1]), 0,
                rgb, (this._data.Length - 1) * 8,
                rgb.Length - (this._data.Length - 1) * 8);

            // XOR the file length with the least significant bits
            // Note that GetBytes is architecture-dependent, so care should
            // be taken with porting. The expected value is 8-bytes in length in little-endian format
            var lengthBytes = BitConverter.GetBytes(this._lengthSoFar);
            System.Diagnostics.Debug.Assert(lengthBytes.Length == 8);
            for (int i = 0; i < lengthBytes.Length; i++)
            {
                rgb[(MicrosoftReference.WidthInBits / 8) - lengthBytes.Length + i] ^= lengthBytes[i];
            }

            return rgb;
        }

        public override sealed void Initialize()
        {
            this._data = new ulong[(MicrosoftReference.WidthInBits - 1) / 64 + 1];
            this._shiftSoFar = 0;
            this._lengthSoFar = 0;
        }

        public override int HashSize
        {
            get
            {
                return MicrosoftReference.WidthInBits;
            }
        }
    }
#pragma warning restore
}
