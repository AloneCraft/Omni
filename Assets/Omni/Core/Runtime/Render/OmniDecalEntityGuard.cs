using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>
    /// URP がデカールの登録先を作り直した時に起きる、<see cref="DecalProjector"/> の登録漏れを公開 API だけで直します。
    /// <para>
    /// URP 17.6 / 17.7 は登録先を破棄しても、投影体が持つ番号（位置と世代）を消しません。新しい登録先で別の投影体が
    /// 同じ番号を得ると、URP は登録済みと誤認して飛ばし、デカールが消えます。登録先は描画器の作り直しでだけ変わるので、
    /// デカールを描く描画器の実体が変わったら、次のカメラの描画の直前に、投影体を全部切って全部入れる操作を 2 回行います。
    /// </para>
    /// <para>
    /// 2 回で必ず直る理由: 使用中の位置の世代は奇数、空いた位置は偶数で、切る・入れるたびに増えるだけです。切る時に古い番号が
    /// 別の投影体の登録を消しても、持ち主が切る時は何も起きません。1 回目で飛ばされた投影体の番号も、2 回目に切った時点で
    /// 必ず今の世代より古くなり、もう一致しません。
    /// </para>
    /// <para>
    /// 今の描き方の Pass が無い材質の投影体は、URP が警告の色で描きます。この処理は、投影体を取り除いた後の初期化して
    /// いない値を読み、例外で描画を止めることがあります。空になった登録を URP がカメラの描画の始めに片付けるまで待てば
    /// 起きないので、そのような投影体だけは、カメラを 1 つ描き終えてから入れ直します。
    /// </para>
    /// </summary>
    internal static class OmniDecalEntityGuard
    {
        private const double ProjectorRefreshSeconds = 0.25;

        private static readonly List<ScriptableRenderer> s_Renderers = new();
        // 登録先が変わった時に休止していた投影体。古い番号を持つおそれがあるので、有効になった時に直す。
        private static readonly List<DecalProjector> s_Sleeping = new();
        // カメラを 1 つ描き終えるまで切ってある投影体。
        private static readonly List<DecalProjector> s_Deferred = new();
        private static readonly List<DecalProjector> s_Projectors = new();
        private static bool s_ProjectorsReady;
        private static double s_ProjectorsExpireAt;
        private static bool s_RendererSeen;
        private static bool s_RendererChanged;
        private static bool s_RepairPending;

        /// <summary>描画の始めに、休止から戻った投影体を見つけ、古くなった投影体の一覧を捨てます。</summary>
        internal static void BeginContext()
        {
            if (s_ProjectorsReady &&
                IsProjectorListExpired(Application.isPlaying, Time.realtimeSinceStartupAsDouble, s_ProjectorsExpireAt))
                InvalidateProjectors();

            // 前の描画が例外で終わった時に、切ったまま残さない。
            EnableDeferred();

            for (int i = s_Sleeping.Count - 1; i >= 0; i--)
            {
                DecalProjector projector = s_Sleeping[i];
                if (projector != null && !projector.gameObject.activeInHierarchy) continue;
                s_RepairPending |= projector != null;
                s_Sleeping.RemoveAt(i);
            }

        }

        /// <summary>直す必要があれば、デカールを描くカメラの描画の直前に登録を直します。</summary>
        internal static void BeginCamera(Camera camera)
        {
            if (s_RepairPending && camera != null && camera.cameraType != CameraType.Preview && DrawsDecals(camera))
                Reregister();
        }

        /// <summary>URP が登録先を作り得る、デカールを描く新しい描画器を見つけます。</summary>
        internal static void EndCamera(Camera camera)
        {
            EnableDeferred();
            if (camera == null || camera.cameraType == CameraType.Preview ||
                !OmniCameraRenderingPath.TryGetUniversalRendererData(
                    camera, out ScriptableRenderer renderer, out UniversalRendererData data))
                return;

            for (int i = 0; i < s_Renderers.Count; i++)
                if (ReferenceEquals(s_Renderers[i], renderer)) return;

            if (!DrawsDecals(data)) return;

            ForgetDisposedRenderers();
            s_Renderers.Add(renderer);
            s_RendererChanged = true;
            s_RepairPending = true;
#if UNITY_EDITOR
            // 登録先を作り直した描画ではデカールが欠け得る。再生していない Editor は自分から描き直さない。
            if (s_RendererSeen && !Application.isPlaying)
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                UnityEditor.SceneView.RepaintAll();
            }
#endif
        }

        /// <summary>
        /// Scene の全投影体の一覧です。休止中の投影体も含むので、使う側で有効かどうかを確かめます。
        /// 検索は Scene の全 <see cref="MonoBehaviour"/> を調べるため、再生中は一定の間隔だけ空けて行います。
        /// </summary>
        internal static IReadOnlyList<DecalProjector> CollectProjectors()
        {
            if (!s_ProjectorsReady)
            {
                s_Projectors.AddRange(FindProjectors());
                s_ProjectorsReady = true;
                s_ProjectorsExpireAt = Time.realtimeSinceStartupAsDouble + ProjectorRefreshSeconds;
            }

            return s_Projectors;
        }

        /// <summary>一覧を捨てます。参照を残すと、消した投影体の材質が解放されません。</summary>
        internal static void InvalidateProjectors()
        {
            s_Projectors.Clear();
            s_ProjectorsReady = false;
        }

        /// <summary>再生していない Editor では編集がすぐ見えるよう、描画のたびに調べ直します。</summary>
        internal static bool IsProjectorListExpired(bool playing, double now, double expireAt) =>
            !playing || now >= expireAt;

        /// <summary>カメラの Renderer に有効な Decal の機能があり、URP がこのカメラへデカールを描くかを返します。</summary>
        internal static bool DrawsDecals(Camera camera) =>
            OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out _, out UniversalRendererData data) &&
            DrawsDecals(data);

        private static bool DrawsDecals(UniversalRendererData data)
        {
            List<ScriptableRendererFeature> features = data.rendererFeatures;
            for (int i = 0; i < features.Count; i++)
            {
                if (features[i] is DecalRendererFeature feature && feature != null && feature.isActive)
                    return true;
            }

            return false;
        }

        private static void ForgetDisposedRenderers()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return;
            for (int i = s_Renderers.Count - 1; i >= 0; i--)
            {
                bool alive = false;
                foreach (ScriptableRenderer renderer in pipeline.renderers)
                    alive |= ReferenceEquals(renderer, s_Renderers[i]);
                if (!alive) s_Renderers.RemoveAt(i);
            }
        }

        private static void Reregister()
        {
            bool collectSleeping = s_RendererChanged && s_RendererSeen;
            if (s_RendererChanged) s_Sleeping.Clear();
            s_RendererSeen |= s_RendererChanged;
            s_RendererChanged = false;
            s_RepairPending = false;

            DecalProjector[] projectors = FindProjectors();
            // URP が登録先を作る時と同じ順番で入れ、重なるデカールの描く順を保つ。
            Array.Sort(projectors, (left, right) => left.GetEntityId().CompareTo(right.GetEntityId()));

            var awake = new List<DecalProjector>(projectors.Length);
            var enabled = new List<DecalProjector>(projectors.Length);
            foreach (DecalProjector projector in projectors)
            {
                if (projector.gameObject.activeInHierarchy)
                {
                    awake.Add(projector);
                    if (projector.enabled) enabled.Add(projector);
                }
                else if (collectSleeping)
                {
                    s_Sleeping.Add(projector);
                }
            }

            SetEnabled(awake, false);
            SetEnabled(awake, true);
            SetEnabled(awake, false);
            foreach (DecalProjector projector in enabled)
            {
                if (HasEveryDecalPass(projector)) projector.enabled = true;
                else s_Deferred.Add(projector);
            }
        }

        /// <summary>
        /// 描き方は公開されていないので、Editor では全部の描き方の Pass があるかを調べます。
        /// Player では使わない描き方の Pass がビルドで除かれるため、どれか 1 つがあるかを調べます。
        /// </summary>
        private static bool HasEveryDecalPass(DecalProjector projector)
        {
            if (!projector.IsValid()) return false;
#if UNITY_EDITOR
            Material material = projector.material;
            return (material.FindPass("DBufferProjector") != -1 ||
                    material.FindPass("DecalProjectorForwardEmissive") != -1) &&
                material.FindPass("DecalScreenSpaceProjector") != -1 &&
                material.FindPass("DecalGBufferProjector") != -1;
#else
            return true;
#endif
        }

        private static void EnableDeferred()
        {
            if (s_Deferred.Count == 0) return;
            SetEnabled(s_Deferred, true);
            s_Deferred.Clear();
        }

        private static void SetEnabled(List<DecalProjector> projectors, bool enabled)
        {
            foreach (DecalProjector projector in projectors)
                if (projector != null) projector.enabled = enabled;
        }

        private static DecalProjector[] FindProjectors() =>
            UnityEngine.Object.FindObjectsByType<DecalProjector>(FindObjectsInactive.Include);
    }
}
