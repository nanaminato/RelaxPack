using System.Buffers.Binary;

namespace RelaxPack.Core;

/// <summary>
/// Deterministic, lossless x86/x64 BCJ (Branch/Call/Jump) filter compatible with
/// streaming chunked encoding and decoding for PE binaries (.exe/.dll/.sys).
/// </summary>
public static class BcjFilter
{
    private static ReadOnlySpan<bool> MaskToAllowedStatus => [true, true, true, false, true, false, false, false];
    private static ReadOnlySpan<byte> MaskToBitNumber => [0, 1, 2, 2, 3, 3, 3, 3];

    private static bool Test86MsByte(byte b) => b is 0x00 or 0xFF;

    /// <summary>
    /// Transforms up to <paramref name="data"/>.Length bytes in place and returns the number
    /// of finalized bytes. Up to 4 trailing bytes may remain unfinalized when not at EOF.
    /// </summary>
    public static int Transform(Span<byte> data, ref uint ip, ref uint prevMask, bool encode, bool isFinal)
    {
        if (data.Length < 5)
            return isFinal ? data.Length : 0;

        int limit = data.Length - 5;
        int pos = 0;
        uint mask = prevMask;
        int prevPos = -1;

        while (pos <= limit)
        {
            byte b = data[pos];
            if (b is not (0xE8 or 0xE9))
            {
                pos++;
                continue;
            }

            int offset = pos - prevPos;
            prevPos = pos;
            if (offset > 5)
            {
                mask = 0;
            }
            else
            {
                for (int i = 0; i < offset; i++)
                {
                    mask &= 0x77;
                    mask <<= 1;
                }
            }

            byte msByte = data[pos + 4];
            if (Test86MsByte(msByte) && MaskToAllowedStatus[(int)((mask >> 1) & 7)] && (mask >> 1) < 0x10)
            {
                uint src = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 1, 4));
                uint dest;
                while (true)
                {
                    if (encode)
                        dest = src + (ip + (uint)pos + 5);
                    else
                        dest = src - (ip + (uint)pos + 5);

                    if (mask == 0)
                        break;

                    int index = MaskToBitNumber[(int)(mask >> 1)];
                    byte check = (byte)(dest >> (24 - index * 8));
                    if (!Test86MsByte(check))
                        break;

                    src = dest ^ ((1u << (32 - index * 8)) - 1u);
                }

                uint signMask = ((dest >> 24) & 1u) != 0 ? 0xFF000000u : 0x00000000u;
                dest = (dest & 0x00FFFFFFu) | signMask;
                BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(pos + 1, 4), dest);
                pos += 5;
                mask = 0;
            }
            else
            {
                pos++;
                mask |= 1;
                if (Test86MsByte(msByte))
                    mask |= 0x10;
            }
        }

        int processed = isFinal ? data.Length : pos;
        int tailAdvance = processed - prevPos;
        if (tailAdvance > 5)
        {
            mask = 0;
        }
        else if (prevPos >= 0)
        {
            for (int i = 0; i < tailAdvance; i++)
            {
                mask &= 0x77;
                mask <<= 1;
            }
        }

        ip += (uint)processed;
        prevMask = mask;
        return processed;
    }

    public static void EncodeInPlace(Span<byte> data)
    {
        uint ip = 0;
        uint mask = 0;
        Transform(data, ref ip, ref mask, encode: true, isFinal: true);
    }

    public static void DecodeInPlace(Span<byte> data)
    {
        uint ip = 0;
        uint mask = 0;
        Transform(data, ref ip, ref mask, encode: false, isFinal: true);
    }

    /// <summary>
    /// Streaming BCJ encoder that wraps an output stream and emits filtered bytes.
    /// Does not dispose the underlying stream.
    /// </summary>
    public sealed class EncodeStream(Stream output) : Stream
    {
        private readonly byte[] carry = new byte[64 * 1024 + 4];
        private int carryCount;
        private uint ip;
        private uint mask;
        private bool finished;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                int space = carry.Length - carryCount;
                int take = Math.Min(space, source.Length);
                source[..take].CopyTo(carry.AsSpan(carryCount));
                carryCount += take;
                source = source[take..];

                if (carryCount >= 5)
                {
                    int processed = Transform(carry.AsSpan(0, carryCount), ref ip, ref mask, encode: true, isFinal: false);
                    if (processed > 0)
                    {
                        output.Write(carry, 0, processed);
                        int rem = carryCount - processed;
                        if (rem > 0)
                            Buffer.BlockCopy(carry, processed, carry, 0, rem);
                        carryCount = rem;
                    }
                }
            }
        }

        public void Finish()
        {
            if (finished)
                return;
            finished = true;
            if (carryCount > 0)
            {
                Transform(carry.AsSpan(0, carryCount), ref ip, ref mask, encode: true, isFinal: true);
                output.Write(carry, 0, carryCount);
                carryCount = 0;
            }
        }

        public override void Flush() => output.Flush();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Finish();
            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>
    /// Streaming BCJ decoder that reads exactly <paramref name="expectedBytes"/> from an inner
    /// compressed stream and outputs the original restored PE bytes.
    /// </summary>
    public sealed class DecodeStream(Stream input, long expectedBytes) : Stream
    {
        private readonly byte[] buffer = new byte[64 * 1024 + 4];
        private readonly long length = expectedBytes;
        private int readyOffset;
        private int readyCount;
        private int rawCount;
        private long remainingInput = expectedBytes;
        private uint ip;
        private uint mask;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] destination, int offset, int count) => Read(destination.AsSpan(offset, count));

        public override int Read(Span<byte> destination)
        {
            if (destination.IsEmpty)
                return 0;

            if (readyCount == 0)
                Fill();

            if (readyCount == 0)
                return 0;

            int copy = Math.Min(destination.Length, readyCount);
            buffer.AsSpan(readyOffset, copy).CopyTo(destination);
            readyOffset += copy;
            readyCount -= copy;
            if (readyCount == 0 && rawCount > 0)
            {
                Buffer.BlockCopy(buffer, readyOffset, buffer, 0, rawCount);
                readyOffset = 0;
            }
            return copy;
        }

        private void Fill()
        {
            if (readyOffset > 0)
            {
                if (rawCount > 0)
                    Buffer.BlockCopy(buffer, readyOffset, buffer, 0, rawCount);
                readyOffset = 0;
            }

            while (remainingInput > 0 && rawCount < buffer.Length)
            {
                int toRead = (int)Math.Min(remainingInput, buffer.Length - rawCount);
                int read = Bundle.ReadPayload(input, buffer.AsSpan(rawCount, toRead));
                if (read == 0)
                    break;
                rawCount += read;
                remainingInput -= read;
            }

            if (rawCount == 0)
                return;

            bool isFinal = remainingInput == 0;
            int processed = Transform(buffer.AsSpan(0, rawCount), ref ip, ref mask, encode: false, isFinal: isFinal);
            readyOffset = 0;
            readyCount = processed;
            rawCount -= processed;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
