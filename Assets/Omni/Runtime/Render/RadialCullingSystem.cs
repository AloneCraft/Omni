using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// ベイク済みのLogical AABB（<see cref="RadialBakeEntry"/>）を使い、near/far方向の
    /// 放射距離をLogical正本で判定してカリングする「第2層」です。
    /// <para>
    /// <see cref="RadialGlobalRenderSystem"/> のUnity cullingMatrix 補正（第1層）は保守的broad phaseに限定し、
    /// こちらがベイク済みLogical AABBと現在のLogicalカメラ位置から真の放射距離レンジを求める権威値です。
    /// 錐台の側面4平面の判定はワープ不変（レイ上の移動は角度を変えない）なので Unity標準の
    /// カリング（第1層で補正済みの cullingMatrix を使う）にそのまま任せ、
    /// このシステムは near/far のみを <see cref="Renderer.forceRenderingOff"/> で追加カリングします。
    /// </para>
    /// <para>
    /// 対象は「静的（<see cref="RadialBakeEntry.IsStatic"/>）」なベイク済みEntryのみです。
    /// 動的オブジェクトはベイク時のLogical AABBが現在の実位置と一致する保証が無いため対象外とし、
    /// Unityの保守的broad phaseにのみ委ねます。
    /// </para>
    /// <para>
    /// <see cref="Renderer.forceRenderingOff"/> はカメラ非依存のグローバルなフラグです。
    /// 本システムは <see cref="RadialGlobalRenderSystem"/> と同じ前提（1フレーム内でカメラは順次描画され、
    /// 同時にアクティブなのは1台）の上で、カメラごとの beginCameraRendering 直前に毎回評価し直すことで
    /// 正しく機能します。この前提が崩れる状況（Play モード中に Game カメラと Scene View が同一フレーム内で
    /// 両方描画されるなど）では、<see cref="RadialWarpSource.ApplyShellCulling"/> が false のカメラに
    /// <see cref="ApplyShellCulling"/> を呼ばせず、代わりに <see cref="ClearAll"/> を呼ばせます。
    /// </para>
    /// <para>
    /// <see cref="ApplyShellCulling"/> と <see cref="ClearAll"/> は非対称です。前者は
    /// <c>forceRenderingOff = true</c> を含むため、権限の無いカメラが呼ぶと他カメラで見えるべき物が
    /// 消えます（fail-closed、危険）。後者は <c>false</c> しか書かないため、権限の無いカメラが呼んでも
    /// 実害はありません（fail-open、安全）。呼び出し側（RadialGlobalRenderSystem）はこの非対称性に
    /// 従い、権限の無いカメラには常に <see cref="ClearAll"/> 側を呼ばせます
    /// （前フレームの通常カメラの判定がそのまま残ることを防ぎます）。
    /// </para>
    /// </summary>
    public static class RadialCullingSystem
    {
        private static readonly HashSet<Renderer> s_ManagedRenderers = new();

        /// <summary>
        /// 指定カメラについて、ベイク済み静的Entryの near/far 厳密シェル判定を適用します。
        /// <see cref="RadialGlobalRenderSystem"/> が cullingMatrix 補正（第1層）と同じタイミングで呼びます。
        /// 呼んでよいのは <see cref="RadialWarpSource.ApplyShellCulling"/> が true のカメラだけです。
        /// </summary>
        public static void ApplyShellCulling(Camera camera, RadialCamera driver)
        {
            if (camera == null || driver == null)
                return;

            // 前フレームのBinding消滅、Entry数縮小、静的フラグ変更で残ったtrueを、
            // 当フレームの判定前に必ず解除する。以降で確定できたEntryだけを再登録するため、
            // 不明状態は常に可視となるfail-openを保てる。
            ClearAll();

            if (camera.orthographic)
                return;

            // 全表示モードは fail-open 側へ倒す。呼び出し側でも同じ判定をしているが、
            // この API は権限を持つ他の経路からも呼ばれ得るのでここでも閉じる。
            if (OmniCullingDebug.DisableCulling)
            {
                return;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            if (!LogicalRenderPose.TryResolve(camera.transform, out LogicalRenderPose cameraPose) ||
                !cameraPose.TryGetLogicalPosition(out LogicalPosition3 cameraPosition))
            {
                // Logicalカメラ位置を解決できないフレームは、旧判定を残さず全表示へ戻す。
                ClearAll();
                return;
            }

            float far = camera.farClipPlane;

            // near側は論理 Near Clip そのものが正本です。AABBの最遠点までの放射距離 dMax が
            // N を下回るなら、AABB内の任意の点 p について dot(p-C,F) <= |p-C| <= dMax < N なので、
            // 論理 Near 平面でも必ず全部クリップされます（＝厳密かつ保守的）。
            // 以前は描画空間の camera.nearClipPlane と map(dMax) を比べていましたが、これは
            // 「論理 Near がいくつか」ではなく「ハードウェア near がどこか」を見ており、
            // 非恒等領域で論理 Near と一致しませんでした。
            LogicalScalar logicalNear =
                LogicalNearClipMath.ConservativeCullingNear(driver.EffectiveNearClip);

            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!RadialBakeLookup.TryFindBinding(scene, out RadialBakeBinding binding))
                    continue;

                RadialBakeEntry[] entries = binding.Data.Entries;
                int count = Mathf.Min(entries.Length, binding.RendererCount);

                for (int i = 0; i < count; i++)
                {
                    if (!entries[i].IsStatic)
                        continue;

                    Renderer renderer = binding.GetRenderer(i);
                    if (renderer == null)
                        continue;

                    // ベイク後にUnityレンダリングへ戻された（＝もうRadialマテリアルを使っていない）
                    // レンダラーには、ベイク時点の古い判定を適用してはいけない。以前Radialだった間に
                    // forceRenderingOff=trueが書き込まれたまま残っている可能性があるので明示的に解除する
                    // （RadialRenderingSwitch.SwitchToUnityはベイクデータに触れないため、再ベイクするまで
                    // このEntryは古い参照のまま残り続ける）。
                    if (!RadialGlobalRenderSystem.UsesRadialShader(renderer))
                    {
                        renderer.forceRenderingOff = false;
                        continue;
                    }

                    if (!entries[i].TryGetLogicalBounds(out LogicalAabb logicalBounds) ||
                        !RadialDistanceBounds.TryGetRange(
                            cameraPosition, logicalBounds,
                            out LogicalScalar minimumDistance,
                            out LogicalScalar maximumDistance))
                    {
                        // overflow、欠落、または距離算出失敗は可視へ倒す。古いtrueを残さないことが重要。
                        renderer.forceRenderingOff = false;
                        s_ManagedRenderers.Add(renderer);
                        continue;
                    }

                    // farClipPlaneだけは投影行列/GPU境界のfloatです。Logical→floatの狭小化は
                    // 曲線の写像結果に限り、逆写像や距離比較はLogicalへ戻しません。
                    bool farCulled =
                        float.IsFinite(far) && far >= 0f &&
                        settings.TryMapDistance(minimumDistance, out float mappedMinimum) &&
                        mappedMinimum > far;
                    bool nearCulled = maximumDistance < logicalNear;
                    bool culled = farCulled || nearCulled;

                    renderer.forceRenderingOff = culled;
                    if (culled)
                        OmniCullingDebug.NoteHidden(renderer, OmniHideLayer.ShellCulling);
                    s_ManagedRenderers.Add(renderer);
                }
            }
        }

        /// <summary>
        /// このシステムが操作した全 Renderer の forceRenderingOff を解除します。
        /// シェルカリング権限を持たないカメラの描画直前、シーン変更時、テストの後始末で呼びます。
        /// </summary>
        public static void ClearAll()
        {
            foreach (Renderer r in s_ManagedRenderers)
            {
                if (r != null)
                    r.forceRenderingOff = false;
            }
            s_ManagedRenderers.Clear();
        }
    }
}
