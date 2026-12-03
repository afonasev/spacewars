using System;

namespace Spacewars.Runtime
{
    internal static class ReplayNumbers
    {
        internal static ulong ToBits(double value) => unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
        internal static double ToDouble(ulong bits) => BitConverter.Int64BitsToDouble(unchecked((long)bits));

        internal static int LowZeroBytes(ulong value)
        {
            if (value == 0) return 8;
            int count = 0;
            while ((value & 255) == 0)
            {
                value >>= 8;
                count++;
            }
            return count;
        }

        internal static int HighZeroBytes(ulong value)
        {
            if (value == 0) return 8;
            int count = 0;
            while ((value >> 56) == 0)
            {
                value <<= 8;
                count++;
            }
            return count;
        }

        internal static int PopCount(byte value)
        {
            int bits = value;
            bits -= (bits >> 1) & 0x55;
            bits = (bits & 0x33) + ((bits >> 2) & 0x33);
            return (bits + (bits >> 4)) & 0x0f;
        }
    }
}
