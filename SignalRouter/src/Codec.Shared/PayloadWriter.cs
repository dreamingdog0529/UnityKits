using System;
using System.Buffers;
using System.Text;

namespace UnityKits.SignalRouter.Codec.Shared
{
    internal struct PayloadWriter : IDisposable
    {
        internal static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private byte[] _buffer;
        private int _written;

        internal static PayloadWriter Rent()
        {
            return new PayloadWriter { _buffer = ArrayPool<byte>.Shared.Rent(4096), _written = 0 };
        }

        internal ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);

        public void Dispose()
        {
            var rented = _buffer;
            var used = _written;
            _buffer = null!;
            _written = 0;
            if (rented != null)
            {
                Array.Clear(rented, 0, used);
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private void Ensure(int additional)
        {
            // checkedにする。サイズが回り込んだとき、拡張を飛ばさずはっきり失敗させるため
            var required = checked(_written + additional);
            if (required <= _buffer.Length)
            {
                return;
            }

            var grown = ArrayPool<byte>.Shared.Rent(Math.Max(required, _buffer.Length * 2));
            _buffer.AsSpan(0, _written).CopyTo(grown);
            Array.Clear(_buffer, 0, _written); // ドメインごとのバイト列が読める形でプールに戻らないよう消す
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = grown;
        }

        internal void WriteRaw(byte value)
        {
            Ensure(1);
            _buffer[_written++] = value;
        }

        internal void WriteBytes(ReadOnlySpan<byte> values)
        {
            Ensure(values.Length);
            values.CopyTo(_buffer.AsSpan(_written));
            _written += values.Length;
        }

        internal void WriteMagic(byte b0, byte b1, byte b2, byte b3)
        {
            Ensure(4);
            _buffer[_written++] = b0;
            _buffer[_written++] = b1;
            _buffer[_written++] = b2;
            _buffer[_written++] = b3;
        }

        internal void WriteVaruint(int value)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            Ensure(5);
            var remaining = (uint)value;
            do
            {
                var group = (byte)(remaining & 0x7F);
                remaining >>= 7;
                if (remaining != 0)
                {
                    group |= 0x80;
                }

                _buffer[_written++] = group;
            } while (remaining != 0);
        }

        internal void WriteString(string text)
        {
            int byteCount;
            try
            {
                byteCount = _strictUtf8.GetByteCount(text);
                WriteVaruint(byteCount);
                Ensure(byteCount);
                _strictUtf8.GetBytes(text.AsSpan(), _buffer.AsSpan(_written));
            }
            catch (EncoderFallbackException exception)
            {
                throw new ArgumentException("Canonical text must be a well-formed Unicode scalar sequence.", exception);
            }

            _written += byteCount;
        }

        internal void WriteBool(bool value)
        {
            Ensure(1);
            _buffer[_written++] = value ? (byte)0x01 : (byte)0x00;
        }

        internal void WriteOption(bool present)
        {
            Ensure(1);
            _buffer[_written++] = present ? (byte)0x01 : (byte)0x00;
        }

        internal void WriteInt64(long value)
        {
            Ensure(8);
            for (var shift = 56; shift >= 0; shift -= 8)
            {
                _buffer[_written++] = (byte)(value >> shift);
            }
        }

        internal void WriteFloatBits(double value) => WriteInt64(BitConverter.DoubleToInt64Bits(value));

        internal byte[] ToArray() => _buffer.AsSpan(0, _written).ToArray();
    }
}
