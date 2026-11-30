using System;
using System.Text;

namespace SignalRouter.Codec.Shared
{
    internal sealed class PayloadReader
    {
        private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true
        );

        private readonly byte[] _data;
        private readonly int _maxStringLength;
        private int _position;

        internal PayloadReader(byte[] data)
            : this(data, int.MaxValue) { }

        internal PayloadReader(byte[] data, int maxStringLength)
        {
            this._data = data;
            this._maxStringLength = maxStringLength;
        }

        internal int Position => _position;

        private int Remaining => _data.Length - _position;

        internal byte ReadByte()
        {
            if (Remaining < 1)
            {
                throw new CodecFormatException(
                    "Truncated",
                    _position,
                    "Unexpected end of payload."
                );
            }

            return _data[_position++];
        }

        internal int ReadVaruint()
        {
            var start = _position;
            var value = 0L;
            var shift = 0;
            byte group;
            var length = 0;
            do
            {
                if (length == 5)
                {
                    throw new CodecFormatException(
                        "VarintOverflow",
                        start,
                        "A varint exceeds five bytes."
                    );
                }

                group = ReadByte();
                value |= (long)(group & 0x7F) << shift;
                shift += 7;
                length++;
            } while ((group & 0x80) != 0);

            if (length > 1 && (group & 0x7F) == 0)
            {
                throw new CodecFormatException(
                    "NonMinimalVarint",
                    start,
                    "A varint must use its minimal form."
                );
            }

            if (value > int.MaxValue)
            {
                throw new CodecFormatException(
                    "VarintOverflow",
                    start,
                    "A varint value exceeds Int32.MaxValue."
                );
            }

            return (int)value;
        }

        internal string ReadString()
        {
            var start = _position;
            var length = ReadVaruint();
            if (length > _maxStringLength)
            {
                throw new CodecFormatException(
                    "OverBudget",
                    start,
                    "A string exceeds the caller's string budget."
                );
            }

            if (length > Remaining)
            {
                throw new CodecFormatException(
                    "Truncated",
                    start,
                    "A string length exceeds the remaining payload."
                );
            }

            string text;
            try
            {
                text = _strictUtf8.GetString(_data, _position, length);
            }
            catch (DecoderFallbackException exception)
            {
                throw new CodecFormatException(
                    "InvalidUtf8",
                    _position,
                    "A string body is not strict UTF-8: " + exception.Message
                );
            }

            _position += length;
            return text;
        }

        internal bool ReadBool()
        {
            var start = _position;
            var value = ReadByte();
            if (value > 0x01)
            {
                throw new CodecFormatException(
                    "InvalidBoolean",
                    start,
                    "A boolean must be 0x00 or 0x01."
                );
            }

            return value == 0x01;
        }

        internal bool ReadOption()
        {
            var start = _position;
            var value = ReadByte();
            if (value > 0x01)
            {
                throw new CodecFormatException(
                    "InvalidOption",
                    start,
                    "An option discriminator must be 0x00 or 0x01."
                );
            }

            return value == 0x01;
        }

        internal long ReadInt64()
        {
            if (Remaining < 8)
            {
                throw new CodecFormatException(
                    "Truncated",
                    _position,
                    "Unexpected end of payload inside a 64-bit value."
                );
            }

            var value = 0L;
            for (var i = 0; i < 8; i++)
            {
                value = (value << 8) | _data[_position++];
            }

            return value;
        }

        internal double ReadFloatBits()
        {
            var start = _position;
            var value = BitConverter.Int64BitsToDouble(ReadInt64());
            if (double.IsNaN(value))
            {
                throw new CodecFormatException(
                    "NaNFloat",
                    start,
                    "NaN never appears in a canonical payload."
                );
            }

            return value;
        }

        internal int ReadCount(int minimumItemBytes)
        {
            var start = _position;
            var count = ReadVaruint();
            if (count > 0 && (long)count * minimumItemBytes > Remaining)
            {
                throw new CodecFormatException(
                    "Truncated",
                    start,
                    "A list count exceeds what the remaining payload can hold."
                );
            }

            return count;
        }

        internal void ExpectEnd()
        {
            if (Remaining != 0)
            {
                throw new CodecFormatException(
                    "TrailingBytes",
                    _position,
                    "The payload carries bytes past the canonical content."
                );
            }
        }
    }
}
