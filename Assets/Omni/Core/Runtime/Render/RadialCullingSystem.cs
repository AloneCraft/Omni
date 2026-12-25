using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Core;
using Omni.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// ベイク済みのLogical AABB（<see cref="Omni.Rendering.Radial.BakeEntry"/>）を使い、near/far方向の
    /// 放射距離をLogical正本で判定してカリングする「第2層」です。
    /// <para>
    /// <see cref="RadialGlobalRenderSystem"/> のUnity cullingMatrix 補正（第1層）は保守的broad phaseに限定し、
    /// こちらがベイク済みLogical AABBと現在のLogicalカメラ位置から真の放射距離レンジを求める権威値です。
    /// 錐台の側面4平面の判定はワープ不変（レイ上の移動は角度を変えない）なので Unity標準の
    /// カリング（第1層で補正済みの cullingMatrix を使う）にそのまま任せ、
    /// このシステムは near/far のみを <see cref="Renderer.forceRenderingOff"/> で追加カリングします。
    /// </para>
    /// <para>
    /// 対象は「静的（<see cref="Omni.Rendering.Radial.BakeEntry.IsStatic"/>）」なベイク済みEntryのみです。
    /// 動的オブジェクトはベイク時のLogical AABBが現在の実位置と一致する保証が無いため対象外とし、
    /// Unityの保守的broad phaseにのみ委ねます。
    /// </para>
    /// <para>
    /// ベイクは再実行するまで更新されません。隠すと判定した対象は、書き込む前に現在のLogical AABBが
    /// ベイク時と一致することを確かめ、違えば隠しません。Entryと対応表の件数が違うベイクは使いません。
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
        private static readonly HashSet<Renderer> s_EvaluatedRenderers = new();
        private static readonly List<Renderer> s_StaleRenderers = new();

        private readonly struct SquaredShellThresholds
        {
            public readonly Omni.Logical.WideInt NearSquared;
            public readonly bool HasFar;
            public readonly Omni.Logical.WideInt FarVisibleSquared;
            public readonly Omni.Logical.WideInt FarCulledSquared;

            public SquaredShellThresholds(
                in Omni.Logical.WideInt nearSquared,
                bool hasFar,
                in Omni.Logical.WideInt farVisibleSquared,
                in Omni.Logical.WideInt farCulledSquared)
            {
                NearSquared = nearSquared;
                HasFar = hasFar;
                FarVisibleSquared = farVisibleSquared;
                FarCulledSquared = farCulledSquared;
            }
        }

        // 1カメラにつき一度だけ行う閾値の絞り込み回数です。Rendererごとの平方根より十分安価です。
        private const int FarThresholdRefinementIterations = 40;

        /// <summary>
        /// 指定カメラについて、ベイク済み静的Entryの near/far 厳密シェル判定を適用します。
        /// <see cref="RadialGlobalRenderSystem"/> が cullingMatrix 補正（第1層）と同じタイミングで呼びます。
        /// 呼んでよいのは <see cref="RadialWarpSource.ApplyShellCulling"/> が true のカメラだけです。
        /// </summary>
        public static void ApplyShellCulling(Camera camera, RadialCamera driver)
        {
            using (OmniPerformanceMarkers.RadialCulling.Auto())
            {
                ApplyShellCullingCore(camera, driver);
            }
        }

        private static void ApplyShellCullingCore(Camera camera, RadialCamera driver)
        {
            if (camera == null || driver == null)
                return;

            // 最後に未評価の旧Rendererだけを解除する。先頭で全解除すると、同じカリング結果でも
            // false→trueのネイティブ書き込みを毎カメラ繰り返してしまう。
            s_EvaluatedRenderers.Clear();

            if (camera.orthographic)
            {
                ClearAll();
                return;
            }

            // 全表示モードは fail-open 側へ倒す。呼び出し側でも同じ判定をしているが、
            // この API は権限を持つ他の経路からも呼ばれ得るのでここでも閉じる。
            if (Omni.Logical.OmniCullingDebug.DisableCulling)
            {
                ClearAll();
                return;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            if (!Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose cameraPose) ||
                !cameraPose.TryGetPosition(out Omni.Logical.Position3 cameraPosition))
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
            Omni.Logical.Scalar logicalNear =
                Omni.Logical.NearClipMath.ConservativeCullingNear(driver.EffectiveNearClip);
            bool canUseSquaredShellThresholds =
                TryCreateSquaredShellThresholds(
                    in settings, far, in logicalNear, out SquaredShellThresholds thresholds);

            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!RadialBakeLookup.TryFindBinding(scene, out RadialBakeBinding binding))
                    continue;

                if (binding.Data == null)
                {
                    continue;
                }

                Omni.Rendering.Radial.BakeEntry[] entries = binding.Data.Entries;
                if (entries.Length != binding.RendererCount)
                {
                    // 並び順だけで対応しているので、件数が違えばどのEntryも信頼できない。
                    // 評価しなかったRendererは、最後のClearStaleManagedRenderersが表示へ戻す。
                    continue;
                }

                for (int i = 0; i < entries.Length; i++)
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
                        SetForceRenderingOff(renderer, false);
                        continue;
                    }

                    if (!entries[i].TryGetBounds(out Omni.Logical.Aabb logicalBounds))
                    {
                        RegisterFailOpen(renderer);
                        continue;
                    }

                    bool culled = false;
                    bool classified =
                        canUseSquaredShellThresholds &&
                        RadialDistanceBounds.TryGetSquaredRange(
                            cameraPosition, logicalBounds,
                            out Omni.Logical.WideInt minimumDistanceSquared,
                            out Omni.Logical.WideInt maximumDistanceSquared) &&
                        TryClassifySquaredShell(
                            in thresholds,
                            in minimumDistanceSquared,
                            in maximumDistanceSquared,
                            out culled);
                    if (!classified &&
                        !TryClassifyMappedShell(
                            in settings, far, in logicalNear,
                            in cameraPosition, in logicalBounds, out culled))
                    {
                        // 境界、overflow、または逆写像失敗は可視へ倒す。
                        RegisterFailOpen(renderer);
                        continue;
                    }

                    // 姿勢の解決は重いので、隠すと判定した対象だけを現在の位置と照合する。
                    if (culled &&
                        (!RadialBakeBounds.TryResolve(renderer, out Omni.Logical.Aabb liveBounds) ||
                         !liveBounds.Equals(logicalBounds)))
                    {
                        RegisterFailOpen(renderer);
                        continue;
                    }

                    SetForceRenderingOff(renderer, culled);
                    if (culled)
                        Omni.Logical.OmniCullingDebug.NoteHidden(renderer, Omni.Logical.OmniHideLayer.ShellCulling);
                    s_EvaluatedRenderers.Add(renderer);
                    s_ManagedRenderers.Add(renderer);
                }
            }

            ClearStaleManagedRenderers();
        }

        private static bool TryCreateSquaredShellThresholds(
            in RadialSettings settings,
            float far,
            in Omni.Logical.Scalar logicalNear,
            out SquaredShellThresholds thresholds)
        {
            thresholds = default;
            if (logicalNear.IsNegative ||
                !RadialDistanceBounds.TryGetSquaredLength(
                    logicalNear, out Omni.Logical.WideInt nearSquared))
            {
                return false;
            }

            if (!float.IsFinite(far) || far < 0f)
            {
                thresholds = new SquaredShellThresholds(
                    in nearSquared, false,
                    Omni.Logical.WideInt.Zero, Omni.Logical.WideInt.Zero);
                return true;
            }

            if (!TryBuildFarThresholds(
                    in settings, far,
                    out Omni.Logical.Scalar farVisible,
                    out Omni.Logical.Scalar farCulled) ||
                !RadialDistanceBounds.TryGetSquaredLength(
                    farVisible, out Omni.Logical.WideInt farVisibleSquared) ||
                !RadialDistanceBounds.TryGetSquaredLength(
                    farCulled, out Omni.Logical.WideInt farCulledSquared))
            {
                return false;
            }

            thresholds = new SquaredShellThresholds(
                in nearSquared, true,
                in farVisibleSquared, in farCulledSquared);
            return true;
        }

        private static bool TryBuildFarThresholds(
            in RadialSettings settings,
            float far,
            out Omni.Logical.Scalar visibleThreshold,
            out Omni.Logical.Scalar culledThreshold)
        {
            visibleThreshold = Omni.Logical.Scalar.Zero;
            culledThreshold = Omni.Logical.Scalar.Zero;
            if (!settings.TryUnmapDistance(far, out Omni.Logical.Scalar seed) ||
                !settings.TryMapDistance(seed, out float mappedSeed))
            {
                return false;
            }

            if (mappedSeed <= far)
            {
                visibleThreshold = seed;
                if (!TryFindMappedGreaterThan(
                        in settings, far, in visibleThreshold, out culledThreshold))
                {
                    return false;
                }
            }
            else
            {
                culledThreshold = seed;
                if (!TryFindMappedAtMost(
                        in settings, far, in culledThreshold, out visibleThreshold))
                {
                    return false;
                }
            }

            for (int iteration = 0;
                 iteration < FarThresholdRefinementIterations;
                 iteration++)
            {
                if (!TryGetMidpoint(
                        in visibleThreshold, in culledThreshold,
                        out Omni.Logical.Scalar midpoint))
                {
                    break;
                }

                if (!settings.TryMapDistance(midpoint, out float mappedMidpoint))
                {
                    return false;
                }

                if (mappedMidpoint <= far)
                {
                    visibleThreshold = midpoint;
                }
                else
                {
                    culledThreshold = midpoint;
                }
            }

            return true;
        }

        private static bool TryFindMappedGreaterThan(
            in RadialSettings settings,
            float far,
            in Omni.Logical.Scalar start,
            out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar candidate = start.IsZero ? Omni.Logical.Scalar.One : start;
            for (int iteration = 0; iteration < Omni.Logical.Precision.TotalBits; iteration++)
            {
                if (!settings.TryMapDistance(candidate, out float mappedDistance))
                {
                    result = Omni.Logical.Scalar.Zero;
                    return false;
                }

                if (mappedDistance > far)
                {
                    result = candidate;
                    return true;
                }

                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(candidate, 1, out candidate))
                {
                    result = Omni.Logical.Scalar.Zero;
                    return false;
                }
            }

            result = Omni.Logical.Scalar.Zero;
            return false;
        }

        private static bool TryFindMappedAtMost(
            in RadialSettings settings,
            float far,
            in Omni.Logical.Scalar start,
            out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar candidate = start;
            for (int iteration = 0; iteration < Omni.Logical.Precision.TotalBits; iteration++)
            {
                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(candidate, -1, out candidate) ||
                    !settings.TryMapDistance(candidate, out float mappedDistance))
                {
                    result = Omni.Logical.Scalar.Zero;
                    return false;
                }

                if (mappedDistance <= far)
                {
                    result = candidate;
                    return true;
                }
            }

            result = Omni.Logical.Scalar.Zero;
            return false;
        }

        private static bool TryGetMidpoint(
            in Omni.Logical.Scalar lower,
            in Omni.Logical.Scalar upper,
            out Omni.Logical.Scalar midpoint)
        {
            midpoint = Omni.Logical.Scalar.Zero;
            if (lower >= upper ||
                !Omni.Logical.Scalar.TrySubtract(upper, lower, out Omni.Logical.Scalar span) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(span, -1, out Omni.Logical.Scalar halfSpan) ||
                halfSpan.IsZero ||
                !Omni.Logical.Scalar.TryAdd(lower, halfSpan, out midpoint) ||
                midpoint <= lower || midpoint >= upper)
            {
                midpoint = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        private static bool TryClassifySquaredShell(
            in SquaredShellThresholds thresholds,
            in Omni.Logical.WideInt minimumDistanceSquared,
            in Omni.Logical.WideInt maximumDistanceSquared,
            out bool culled)
        {
            culled = false;
            if (!RadialDistanceBounds.TryCompareNonNegativeSquared(
                    maximumDistanceSquared, thresholds.NearSquared,
                    out int nearComparison))
            {
                return false;
            }

            if (nearComparison < 0)
            {
                culled = true;
                return true;
            }

            if (!thresholds.HasFar)
            {
                return true;
            }

            if (!RadialDistanceBounds.TryCompareNonNegativeSquared(
                    minimumDistanceSquared, thresholds.FarVisibleSquared,
                    out int visibleComparison))
            {
                return false;
            }

            if (visibleComparison <= 0)
            {
                return true;
            }

            if (!RadialDistanceBounds.TryCompareNonNegativeSquared(
                    minimumDistanceSquared, thresholds.FarCulledSquared,
                    out int culledComparison))
            {
                return false;
            }

            if (culledComparison > 0)
            {
                culled = true;
                return true;
            }

            // 浮動小数点の逆写像境界を跨ぐ帯域だけ、従来の正確経路で確定する。
            return false;
        }

        private static bool TryClassifyMappedShell(
            in RadialSettings settings,
            float far,
            in Omni.Logical.Scalar logicalNear,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Aabb logicalBounds,
            out bool culled)
        {
            culled = false;
            if (!RadialDistanceBounds.TryGetRange(
                    cameraPosition, logicalBounds,
                    out Omni.Logical.Scalar minimumDistance,
                    out Omni.Logical.Scalar maximumDistance))
            {
                return false;
            }

            bool hasFar = float.IsFinite(far) && far >= 0f;
            bool farCulled = false;
            if (hasFar)
            {
                if (!settings.TryMapDistance(minimumDistance, out float mappedMinimum))
                {
                    return false;
                }

                farCulled = mappedMinimum > far;
            }

            culled = farCulled || maximumDistance < logicalNear;
            return true;
        }

        private static void RegisterFailOpen(Renderer renderer)
        {
            SetForceRenderingOff(renderer, false);
            s_EvaluatedRenderers.Add(renderer);
            s_ManagedRenderers.Add(renderer);
        }

        private static void ClearStaleManagedRenderers()
        {
            s_StaleRenderers.Clear();
            foreach (Renderer renderer in s_ManagedRenderers)
            {
                if (renderer == null || !s_EvaluatedRenderers.Contains(renderer))
                {
                    s_StaleRenderers.Add(renderer);
                }
            }

            for (int i = 0; i < s_StaleRenderers.Count; i++)
            {
                Renderer renderer = s_StaleRenderers[i];
                SetForceRenderingOff(renderer, false);
                s_ManagedRenderers.Remove(renderer);
            }

            s_StaleRenderers.Clear();
            s_EvaluatedRenderers.Clear();
        }

        private static void SetForceRenderingOff(Renderer renderer, bool forceRenderingOff)
        {
            if (renderer == null)
            {
                return;
            }

            if (renderer.forceRenderingOff != forceRenderingOff ||
                RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer))
            {
                RadialRendererSuppressionRegistry.RestoreTransient(
                    renderer,
                    forceRenderingOff);
            }
        }

        internal static void TrackManagedRendererForTests(Renderer renderer)
        {
            if (renderer != null) s_ManagedRenderers.Add(renderer);
        }

        /// <summary>
        /// このシステムが操作した全 Renderer の forceRenderingOff を解除します。
        /// シェルカリング権限を持たないカメラの描画直前、シーン変更時、テストの後始末で呼びます。
        /// </summary>
        public static void ClearAll()
        {
            foreach (Renderer r in s_ManagedRenderers)
            {
                SetForceRenderingOff(r, false);
            }
            s_ManagedRenderers.Clear();
            s_EvaluatedRenderers.Clear();
            s_StaleRenderers.Clear();
        }
    }
}
