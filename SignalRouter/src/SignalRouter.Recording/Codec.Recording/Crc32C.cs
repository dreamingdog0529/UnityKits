using System;

namespace UnityKits.SignalRouter.Codec.Recording
{
    internal static class Crc32C
    {
        private static readonly uint[] _table = BuildTable();

        internal static uint Compute(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in data)
            {
                crc = (crc >> 8) ^ _table[(crc ^ value) & 0xFF];
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (var i = 0u; i < 256; i++)
            {
                var crc = i;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78u : crc >> 1;
                }

                table[i] = crc;
            }

            return table;
        }
    }
}
