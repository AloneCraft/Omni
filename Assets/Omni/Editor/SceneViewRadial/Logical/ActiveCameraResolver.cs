using Omni.Editor.SceneViewRadial;
using System.Collections.Generic;
using Omni;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.SceneViewRadial", sourceAssembly: null, sourceClassName: "LogicalActiveCameraResolver")]
    /// <summary>
    /// 「ゲームビューが実際に使うカメラ」を解決します。
    /// <see cref="RadialCamera"/> が有効なカメラのみを候補とし、depth降順（＝Unityが実際に
    /// 描画で使う優先順位と同じ並び）で順位付けします。
    /// </summary>
    public static class ActiveCameraResolver
    {
        /// <summary>優先順位1番のカメラを返します。候補が無ければnull。</summary>
        public static Camera Resolve()
        {
            var candidates = new List<Camera>();
            GetRankedCandidates(candidates);
            return candidates.Count > 0 ? candidates[0] : null;
        }

        /// <summary>候補カメラかどうかを返します（有効なカメラかつ有効なRadialCameraを持つ）。</summary>
        public static bool IsCandidate(Camera camera)
        {
            return camera != null &&
                   camera.isActiveAndEnabled &&
                   camera.TryGetComponent(out RadialCamera driver) &&
                   driver.enabled;
        }

        /// <summary>
        /// 候補カメラをdepth降順で<paramref name="results"/>へ書き出します。
        /// </summary>
        public static void GetRankedCandidates(List<Camera> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();

            Camera[] all = Camera.allCameras;
            for (int i = 0; i < all.Length; i++)
            {
                if (IsCandidate(all[i]))
                {
                    results.Add(all[i]);
                }
            }

            results.Sort((a, b) => b.depth.CompareTo(a.depth));
        }
    }
}
