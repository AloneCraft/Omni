using Omni.Logical;

namespace Omni.Units
{
    /// <summary>
    /// Q0.64 turn角を32反復CORDICで評価する固定小数点三角関数です。
    /// </summary>
    internal static class FixedAngleTrig
    {
        private const long QuarterTurn = 0x4000000000000000L;
        private const long CordicGainQ62 = 0x26dd3b6a10d79600L;

        private static readonly long[] AtanTurnsQ64 =
        {
            0x2000000000000000L,
            0x12e4051d9df30800L,
            0x09fb385b5ee39e80L,
            0x051111d41ddd9a40L,
            0x028b0d430e589b00L,
            0x0145d7e159046280L,
            0x00a2f61e5c282630L,
            0x00517c5511d442b0L,
            0x0028be5346d0c338L,
            0x00145f2ebb30ab38L,
            0x000a2f980091ba7cL,
            0x000517cc14a80cb7L,
            0x00028be60cdfec62L,
            0x000145f306c172f2L,
            0x0000a2f9836ae911L,
            0x0000517cc1b6ba7cL,
            0x000028be60db85fcL,
            0x0000145f306dc816L,
            0x00000a2f9836e4aeL,
            0x00000517cc1b726bL,
            0x0000028be60db938L,
            0x00000145f306dc9cL,
            0x000000a2f9836e4eL,
            0x000000517cc1b727L,
            0x00000028be60db94L,
            0x000000145f306dcaL,
            0x0000000a2f9836e5L,
            0x0000000517cc1b72L,
            0x000000028be60db9L,
            0x0000000145f306ddL,
            0x00000000a2f9836eL,
            0x00000000517cc1b7L
        };

        internal static bool TrySinCos(
            ulong angleTurnsRaw,
            out Scalar sine,
            out Scalar cosine)
        {
            long z = unchecked((long)angleTurnsRaw);
            bool flip = false;
            if (z > QuarterTurn)
            {
                z = unchecked(z + long.MinValue);
                flip = true;
            }
            else if (z < -QuarterTurn)
            {
                z = unchecked(z - long.MinValue);
                flip = true;
            }

            long x = CordicGainQ62;
            long y = 0L;
            for (int i = 0; i < AtanTurnsQ64.Length; i++)
            {
                long oldX = x;
                if (z >= 0L)
                {
                    x -= y >> i;
                    y += oldX >> i;
                    z -= AtanTurnsQ64[i];
                }
                else
                {
                    x += y >> i;
                    y -= oldX >> i;
                    z += AtanTurnsQ64[i];
                }
            }

            if (flip)
            {
                x = -x;
                y = -y;
            }

            sine = ToScalar(y);
            cosine = ToScalar(x);
            return true;
        }

        /// <summary>
        /// CORDICのQ62の値を<see cref="Scalar"/>（小数<see cref="Scalar.FractionalBits"/>ビット）へ移します。
        /// 小数部が62ビット以上なら左へ送るだけで丸めはなく、少ない場合は四捨五入（絶対値の半分を足して右へ送る）で丸めます。
        /// </summary>
        private static Scalar ToScalar(long valueQ62)
        {
            const int sourceFractionalBits = 62;
            if (Scalar.FractionalBits >= sourceFractionalBits)
            {
                var exact = new Scalar(new IntRaw(
                    unchecked((ulong)valueQ62),
                    valueQ62 < 0L ? ulong.MaxValue : 0UL));
                // Rawは値×2^-FractionalBitsとして読まれるので、2^(FractionalBits-62)倍して値×2^-62へ合わせます（|値|&lt;2で必ず収まる）。
                return Scalar.TryScaleByPowerOfTwo(exact, Scalar.FractionalBits - sourceFractionalBits, out Scalar scaled)
                    ? scaled
                    : Scalar.Zero;
            }

            int shift = sourceFractionalBits - Scalar.FractionalBits;
            long half = 1L << (shift - 1);
            long magnitude = valueQ62 < 0L ? -valueQ62 : valueQ62;
            long rounded = (magnitude + half) >> shift;
            if (valueQ62 < 0L)
            {
                rounded = -rounded;
            }

            return new Scalar(new IntRaw(
                unchecked((ulong)rounded),
                rounded < 0L ? ulong.MaxValue : 0UL));
        }
    }
}
