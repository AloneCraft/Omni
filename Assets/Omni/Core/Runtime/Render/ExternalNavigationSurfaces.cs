using System;
using System.Collections.Generic;

namespace Omni
{
    /// <summary>
    /// Omni の Renderer 収集の外で描く面（Earth2 の地表など）が、Scene View の操作（ホイールで近づく先）のために、
    /// 視線が自分に当たる距離を答える公開の入口です。カーソルの下に普通の Renderer が無いとき、ここで当たった面を近づく先にします。
    /// </summary>
    /// <remarks>
    /// 位置と向きは Logical の座標（倍精度へ変換した値）で渡します。答えはメインスレッドで、軽く、例外を出さないでください。
    /// </remarks>
    public static class ExternalNavigationSurfaces
    {
        /// <summary>
        /// 始点 (ox, oy, oz)（Logical の m）から単位方向 (dx, dy, dz) へ伸ばした線が、面に最初に当たる距離（m）を答えます。当たらなければ false。
        /// </summary>
        public delegate bool RayCast(double ox, double oy, double oz, double dx, double dy, double dz, out double distance);

        private static readonly List<RayCast> s_Casts = new List<RayCast>();

        /// <summary>面を登録します。戻り値を Dispose すると外れます（複数回の Dispose は無視）。</summary>
        public static IDisposable Register(RayCast cast)
        {
            if (cast == null)
            {
                throw new ArgumentNullException(nameof(cast));
            }

            s_Casts.Add(cast);
            return new Registration(cast);
        }

        /// <summary>登録された面のうち、最も近く当たる距離（m）を返します。どれにも当たらなければ false。</summary>
        public static bool TryCast(double ox, double oy, double oz, double dx, double dy, double dz, out double distance)
        {
            distance = double.PositiveInfinity;
            for (int i = s_Casts.Count - 1; i >= 0; i--)
            {
                bool hit;
                double d;
                try
                {
                    hit = s_Casts[i](ox, oy, oz, dx, dy, dz, out d);
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogException(exception);
                    s_Casts.RemoveAt(i);
                    continue;
                }

                if (hit && d > 0.0 && d < distance && !double.IsNaN(d))
                {
                    distance = d;
                }
            }

            return !double.IsPositiveInfinity(distance);
        }

        private sealed class Registration : IDisposable
        {
            private RayCast m_Cast;

            internal Registration(RayCast cast)
            {
                m_Cast = cast;
            }

            public void Dispose()
            {
                if (m_Cast == null)
                {
                    return;
                }

                s_Casts.Remove(m_Cast);
                m_Cast = null;
            }
        }
    }
}
