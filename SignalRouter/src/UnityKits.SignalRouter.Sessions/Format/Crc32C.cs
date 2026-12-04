using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
{
    internal static class Crc32C
    {
        private const int SliceCount = 8;
        private static readonly uint[] _tables = BuildTables();

        internal static uint Compute(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            var offset = 0;
            var remaining = data.Length;
            while (remaining >= SliceCount)
            {
                var current = crc ^ ReadUInt32LittleEndian(data, offset);
                var next = ReadUInt32LittleEndian(data, offset + 4);
                crc = _tables[(7 * 256) + (int)(current & 0xFF)] ^ _tables[(6 * 256) + (int)((current >> 8) & 0xFF)] ^ _tables[(5 * 256) + (int)((current >> 16) & 0xFF)] ^ _tables[(4 * 256) + (int)(current >> 24)] ^ _tables[(3 * 256) + (int)(next & 0xFF)] ^ _tables[(2 * 256) + (int)((next >> 8) & 0xFF)] ^ _tables[(1 * 256) + (int)((next >> 16) & 0xFF)] ^ _tables[(int)(next >> 24)];
                offset += SliceCount;
                remaining -= SliceCount;
            }

            while (remaining > 0)
            {
                crc = (crc >> 8) ^ _tables[(int)((crc ^ data[offset]) & 0xFF)];
                offset++;
                remaining--;
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> data, int offset)
        {
            return (uint)data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
        }

        private static uint[] BuildTables()
        {
            var tables = new uint[SliceCount * 256];
            for (var i = 0u; i < 256; i++)
            {
                var crc = i;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78u : crc >> 1;
                }

                tables[i] = crc;
            }

            for (var slice = 1; slice < SliceCount; slice++)
            {
                var current = slice * 256;
                var previous = (slice - 1) * 256;
                for (var i = 0; i < 256; i++)
                {
                    var crc = tables[previous + i];
                    tables[current + i] = (crc >> 8) ^ tables[(int)(crc & 0xFF)];
                }
            }

            return tables;
        }
    }
}
