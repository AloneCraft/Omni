using System.Collections.Generic;
using System;

namespace Omni.Galaxy.Editor
{
    /// <summary>Galaxy Show撮影でEdit/Playが共有する時刻列です。</summary>
    internal static class GalaxyCaptureSamplePlan
    {
        internal static List<double> BuildDefaultTimes(GalaxyShowDefinition show)
        {
            if (show == null)
            {
                throw new ArgumentNullException(nameof(show));
            }

            var times = new List<double>();
            double cursor = 0.0;
            GalaxyShot[] shots = show.Shots ?? Array.Empty<GalaxyShot>();
            for (int index = 0; index < shots.Length; index++)
            {
                double duration = Math.Max(0.0, shots[index].DurationSeconds);
                double end = cursor + duration;
                double endBeforeOffset = Math.Min(
                    1.0 / 60.0,
                    duration * 0.01);

                // Shot開始、中央、終了直前はそれぞれ独立した受入点です。
                times.Add(cursor);
                times.Add(cursor + duration * 0.5);
                times.Add(Math.Max(cursor, end - endBeforeOffset));

                // 遷移境界と次Shot開始は同時刻ですが、別の仕様点として両方を残します。
                if (index < shots.Length - 1)
                {
                    times.Add(end);
                }

                cursor = end;
            }

            return times;
        }
    }
}
