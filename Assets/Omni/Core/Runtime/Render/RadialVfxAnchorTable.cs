using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    /// <summary>
    /// 原点から遠い Logical の VFX を、カメラごとに Logical 精度の位置で描くための表です
    /// （<c>RadialVfxInject.hlsl</c> の <c>_OmniVfxAnchors</c>）。
    /// <para>
    /// VFX の出力シェーダーには Renderer の MaterialPropertyBlock が届かないので、メッシュのような Renderer ごとの値を渡せません。
    /// そこで、安全域外の Logical Transform を持つ VFX に表の番号（slot）を割り当て、その代理の Unity Transform の world 位置を
    /// 番号の印（<see cref="PlaceholderPosition"/>）にします。出力シェーダーは VFX の object-to-world 行列の平行移動から番号を読み、
    /// 表から (対象 − 写像の中心) と基底を引いて、メッシュの精密な経路と同じ写像で描きます。
    /// </para>
    /// <para>
    /// VFXRenderer のカリングには VFX 自身の Bounds（代理の Transform の周り）が使われます。
    /// 通常の印は Unity の原点付近に置きます。描画中に有限の物理原点へ移る Radial カメラでは、
    /// その位置から見えるように印も描画空間の視錐台内へ移し、描画後に原点付近へ戻します。
    /// </para>
    /// <para>
    /// 表はカメラの描画の直前（beginCameraRendering）に、共有のカメラの情報と同じ順序付きのコマンドで配ります。
    /// 印の付いた VFX は、表が無効なカメラ（Radial でないカメラ、影など）では描きません（Fail Closed）。
    /// 対応するのは、VFX と同じ GameObject に Logical Transform がある場合だけです。
    /// </para>
    /// </summary>
    internal static class RadialVfxAnchorTable
    {
        /// <summary>表の番号の数。RadialVfxInject.hlsl の OMNI_VFX_ANCHOR_CAPACITY と同じ値です。</summary>
        internal const int Capacity = 32;
        /// <summary>番号ごとの float4 の数。RadialVfxInject.hlsl の OMNI_VFX_ANCHOR_STRIDE と同じ値です。</summary>
        internal const int Stride = 13;
        /// <summary>印の x の間隔（m）。番号 n の x は (n + 1) × 間隔。RadialVfxInject.hlsl の OMNI_VFX_ANCHOR_TAG_SPACING と同じ値です。</summary>
        internal const float TagSpacing = 1.0f / 64.0f;
        /// <summary>印の y と z（m、2 進で割り切れる半端な値）。RadialVfxInject.hlsl の OMNI_VFX_ANCHOR_TAG_Y / _Z と同じ値です。</summary>
        internal const float TagY = -3.0f / 256.0f;
        internal const float TagZ = 7.0f / 1024.0f;
        /// <summary>シェーダーが印を読むときの許容差（m）。間隔の半分より十分小さくします。</summary>
        internal const float TagTolerance = 0.002f;

        // 表の配置（float4 の番号）。
        private const int CenterField = 0;          // xyz = (対象 − 写像の中心) の仮数、w = 指数
        private const int InfoField = 1;            // x = 基底の指数、y = 有効、z = 前の (対象 − 中心) の指数、w = 前の基底の指数
        private const int BasisField = 2;           // 2..4 = 基底の行（local → Logical）
        private const int NormalField = 5;          // 5..7 = 法線の行
        private const int PreviousCenterField = 8;  // xyz = 前の (対象 − 中心) の仮数
        private const int PreviousBasisField = 9;   // 9..11 = 前の基底の行
        private const int ViewPositionField = 12;   // xyz = VFX の局所空間でのカメラの位置

        private static readonly int s_AnchorsId = Shader.PropertyToID("_OmniVfxAnchors");
        private static readonly int s_TagFrameId = Shader.PropertyToID("_OmniVfxAnchorTagFrame");
        private static readonly Vector4[] s_Data = new Vector4[Capacity * Stride];
        private static readonly Renderer[] s_Renderers = new Renderer[Capacity];
        private static readonly Omni.Logical.Transform[] s_Logicals = new Omni.Logical.Transform[Capacity];
        // 破棄された Renderer は Unity の比較で null になるので、使用中かどうかは別に持ちます。
        private static readonly bool[] s_Used = new bool[Capacity];
        // 破棄された Renderer からは Entity ID を引けないことがあるので、履歴の掃除用に割り当て時の値を持ちます。
        private static readonly ulong[] s_RendererIds = new ulong[Capacity];
        private static readonly List<HistoryKey> s_HistoryRemoval = new();
        /// <summary>この Unity フレーム数より長く更新されない履歴は、入れ替わった Camera のものとして捨てます。</summary>
        internal const int HistoryStaleFrames = 3600;
        private static readonly Dictionary<Renderer, int> s_Slots = new();
        private static readonly HashSet<Renderer> s_Seen = new();
        private static readonly List<Renderer> s_Release = new();
        private static readonly Dictionary<HistoryKey, History> s_Histories = new();
        private static CommandBuffer s_CommandBuffer;
        private static Camera s_TagCamera;
        private static int s_AssignedCount;
        private static bool s_CapacityWarningShown;

        private readonly struct HistoryKey : IEquatable<HistoryKey>
        {
            private readonly ulong m_Renderer;
            private readonly ulong m_Camera;

            internal HistoryKey(ulong renderer, ulong camera)
            {
                m_Renderer = renderer;
                m_Camera = camera;
            }

            internal ulong Renderer => m_Renderer;

            public bool Equals(HistoryKey other) => m_Renderer == other.m_Renderer && m_Camera == other.m_Camera;
            public override bool Equals(object obj) => obj is HistoryKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(m_Renderer, m_Camera);
        }

        private struct History
        {
            internal int UnityFrame;
            internal Omni.Rendering.Radial.DrawTransform Current;
            internal Omni.Rendering.Radial.DrawTransform Previous;
        }

        /// <summary>割り当て中の VFX の数。</summary>
        internal static int AssignedCount => s_AssignedCount;

        /// <summary>番号 <paramref name="slot"/> の印（代理の Unity Transform の world 位置）。</summary>
        internal static Vector3 PlaceholderPosition(int slot) => new((slot + 1) * TagSpacing, TagY, TagZ);

        internal static Vector3 PlaceholderPosition(int slot, Vector4 frame)
            => frame.w > 0 ? (Vector3)frame + PlaceholderPosition(slot) * frame.w : PlaceholderPosition(slot);

        /// <summary>
        /// 代理の world 位置から番号を読みます（RadialVfxInject.hlsl の OmniVfxAnchorSlot と同じ規則）。印でなければ false。
        /// </summary>
        internal static bool TryDecodeSlot(Vector3 translation, out int slot)
        {
            slot = -1;
            if (Mathf.Abs(translation.y - TagY) > TagTolerance || Mathf.Abs(translation.z - TagZ) > TagTolerance)
            {
                return false;
            }
            float index = Mathf.Round(translation.x / TagSpacing) - 1.0f;
            if (index < 0.0f || index >= Capacity ||
                Mathf.Abs(translation.x - (index + 1.0f) * TagSpacing) > TagTolerance)
            {
                return false;
            }
            slot = (int)index;
            return true;
        }

        internal static bool TryDecodeSlot(Vector3 translation, Vector4 frame, out int slot)
            => TryDecodeSlot(frame.w > 0 ? (translation - (Vector3)frame) / frame.w : translation, out slot);

        private static Vector4 TagFrameForCamera(Camera camera)
        {
            if (!RadialCameraPhysicalOrigin.UsesOwnedOrigin(camera)) return Vector4.zero;

            // 精度を落とした Camera 原点は最大約 ±32768 m。印を4倍してから載せると、そこでの
            // float の粒度や親の変換の丸めが、番号の間隔より十分に小さくなります。
            const float scale = 4;
            float radius = (Capacity + 1) * TagSpacing * scale * 0.5f;
            float tangent = Mathf.Max(0.001f, Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * Mathf.Min(1, camera.aspect));
            float near = camera.nearClipPlane, far = camera.farClipPlane;
            float depth = Mathf.Min(Mathf.Max(near, radius / tangent) + radius, (near + far) * 0.5f);
            Vector3 center = camera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth)) - Vector3.right * radius;
            // 1/16 m に揃えると、格子点に足した印の差を GPU 側でも復元できます。
            float Snap(float value) => Mathf.Round(value * 16) / 16;
            return float.IsFinite(center.x) && float.IsFinite(center.y) && float.IsFinite(center.z)
                ? new Vector4(Snap(center.x), Snap(center.y), Snap(center.z), scale) : Vector4.zero;
        }

        internal static void RestoreCameraTags(Camera camera = null)
        {
            if (ReferenceEquals(s_TagCamera, null) || camera != null && s_TagCamera != camera) return;
            for (int slot = 0; slot < Capacity; slot++)
            {
                Omni.Logical.Transform logical = s_Logicals[slot];
                if (s_Used[slot] && logical != null) logical.SetPresentationPlaceholder(PlaceholderPosition(slot));
            }
            s_TagCamera = null;
        }

        /// <summary>割り当て済みなら番号を返します。</summary>
        internal static bool TryGetSlot(Renderer renderer, out int slot)
        {
            slot = -1;
            return renderer != null && s_Slots.TryGetValue(renderer, out slot);
        }

        /// <summary>(Renderer, Camera) ごとの履歴の数。増え続けないことの検証用です。</summary>
        internal static int HistoryCount => s_Histories.Count;

        /// <summary>Logical Transform を持たない Renderer へ番号を割り当てます（Release と履歴の検証用）。</summary>
        internal static bool AssignSlotForTesting(Renderer renderer)
        {
            if (renderer == null || s_Slots.ContainsKey(renderer))
            {
                return false;
            }
            int slot = FindFreeSlot();
            if (slot < 0)
            {
                return false;
            }
            s_Slots.Add(renderer, slot);
            s_Used[slot] = true;
            s_Renderers[slot] = renderer;
            s_RendererIds[slot] = EntityId.ToULong(renderer.GetEntityId());
            s_AssignedCount++;
            return true;
        }

        /// <summary>PublishForCamera が書く履歴を、描画系を介さずに 1 件書きます（検証用）。</summary>
        internal static void RecordHistoryForTesting(Renderer renderer, ulong cameraId, int unityFrame)
        {
            var current = default(Omni.Rendering.Radial.DrawTransform);
            s_Histories[new HistoryKey(EntityId.ToULong(renderer.GetEntityId()), cameraId)] =
                new History { UnityFrame = unityFrame, Current = current, Previous = current };
        }

        /// <summary>対象の収集（RefreshTargets）の開始。<see cref="EndRefresh"/> までに再登録されなかった割り当てを外します。</summary>
        internal static void BeginRefresh()
        {
            s_Seen.Clear();
        }

        /// <summary>
        /// VFX の Renderer が精密な経路の対象（同じ GameObject の Logical Transform が安全域外）なら番号を割り当て、
        /// 代理の Transform に印を書いて true を返します。対象でなければ false（共有の経路）。
        /// </summary>
        internal static bool TryAssign(Renderer renderer)
        {
            if (renderer == null ||
                !renderer.TryGetComponent(out Omni.Logical.Transform logical) ||
                !logical.isActiveAndEnabled ||
                !logical.IsPoseNeutralizedForFiniteProxy)
            {
                return false;
            }

            if (!s_Slots.TryGetValue(renderer, out int slot))
            {
                slot = FindFreeSlot();
                if (slot < 0)
                {
                    if (!s_CapacityWarningShown)
                    {
                        s_CapacityWarningShown = true;
                        Debug.LogWarning(OmniL10n.Tr(
                            "[Omni] More than {0} far Logical VFX are active. '{1}' is drawn with the shared path " +
                            "and may appear at a wrong position.", Capacity, renderer.name), renderer);
                    }
                    return false;
                }

                s_Slots.Add(renderer, slot);
                s_Used[slot] = true;
                s_Renderers[slot] = renderer;
                s_RendererIds[slot] = EntityId.ToULong(renderer.GetEntityId());
                s_AssignedCount++;
            }

            s_Logicals[slot] = logical;
            s_Seen.Add(renderer);
            logical.SetPresentationPlaceholder(PlaceholderPosition(slot));
            return true;
        }

        /// <summary>対象の収集の終わり。今回登録されなかった割り当てを外し、代理の値を通常へ戻します。</summary>
        internal static void EndRefresh()
        {
            s_Release.Clear();
            foreach (KeyValuePair<Renderer, int> pair in s_Slots)
            {
                if (pair.Key == null || !s_Seen.Contains(pair.Key))
                {
                    s_Release.Add(pair.Key);
                }
            }
            for (int i = 0; i < s_Release.Count; i++)
            {
                Release(s_Release[i]);
            }
            s_Release.Clear();
            s_Seen.Clear();
            PruneStaleHistories(Time.frameCount);
        }

        /// <summary>
        /// 長く更新されていない履歴を捨てます。Camera が入れ替わると、古い Camera の ID の履歴は二度と使われないためです。
        /// 描画間隔の長い Camera の履歴を捨てても、次の 1 フレームの「前の位置」が現在と同じになるだけです。
        /// </summary>
        internal static void PruneStaleHistories(int unityFrame)
        {
            if (s_Histories.Count == 0)
            {
                return;
            }
            s_HistoryRemoval.Clear();
            foreach (KeyValuePair<HistoryKey, History> pair in s_Histories)
            {
                if (unityFrame - pair.Value.UnityFrame > HistoryStaleFrames)
                {
                    s_HistoryRemoval.Add(pair.Key);
                }
            }
            for (int i = 0; i < s_HistoryRemoval.Count; i++)
            {
                s_Histories.Remove(s_HistoryRemoval[i]);
            }
            s_HistoryRemoval.Clear();
        }

        /// <summary>全ての割り当てを外します（描画系の停止、Scene の切替）。</summary>
        internal static void Clear()
        {
            s_TagCamera = null;
            s_Release.Clear();
            s_Release.AddRange(s_Slots.Keys);
            for (int i = 0; i < s_Release.Count; i++)
            {
                Release(s_Release[i]);
            }
            s_Release.Clear();
            s_Seen.Clear();
            s_Histories.Clear();
            Array.Clear(s_Data, 0, s_Data.Length);
            s_CapacityWarningShown = false;
            Shader.SetGlobalVector(s_TagFrameId, Vector4.zero);
        }

        /// <summary>
        /// カメラ 1 台分の表を作って配ります。<paramref name="enabled"/> が false（Radial の写像が無いカメラ）のときは、
        /// 全ての番号を無効にした表を配ります（前のカメラの値を残さない）。
        /// </summary>
        internal static void PublishForCamera(
            ScriptableRenderContext context,
            bool useOrderedCommandBuffer,
            Camera camera,
            bool enabled,
            in Omni.Logical.Position3 logicalCenter,
            bool hasEye,
            in Omni.Logical.Position3 logicalEye)
        {
            if (s_AssignedCount == 0 || camera == null)
            {
                return;
            }

            RestoreCameraTags();
            Vector4 tagFrame = enabled ? TagFrameForCamera(camera) : Vector4.zero;
            if (tagFrame.w > 0) s_TagCamera = camera;
            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            int unityFrame = Time.frameCount;
            for (int slot = 0; slot < Capacity; slot++)
            {
                int offset = slot * Stride;
                s_Data[offset + InfoField] = Vector4.zero;
                Renderer renderer = s_Renderers[slot];
                Omni.Logical.Transform logical = s_Logicals[slot];
                if (!enabled || !s_Used[slot] || renderer == null || logical == null ||
                    !RadialGlobalRenderSystem.IsRendererLayerVisibleToCamera(camera, renderer))
                {
                    continue;
                }

                if (!Omni.Logical.RenderPose.TryResolve(logical.transform, out Omni.Logical.RenderPose pose) ||
                    !RadialGlobalRenderSystem.TryGetRadialBasisResident(
                        renderer, in pose, out Omni.Rendering.Radial.BasisPacket basisPacket) ||
                    !Omni.Rendering.Radial.DrawTransform.TryCreate(
                        logicalCenter, in pose, in basisPacket, out Omni.Rendering.Radial.DrawTransform current))
                {
                    continue;
                }

                // 親が動いた場合も、この Camera の描画と同じ Transform に印を戻します。
                logical.SetPresentationPlaceholder(PlaceholderPosition(slot, tagFrame));
                if (!TryDecodeSlot(logical.transform.position, tagFrame, out int decoded) || decoded != slot)
                {
                    logical.SetPresentationPlaceholder(PlaceholderPosition(slot));
                    continue;
                }

                var key = new HistoryKey(EntityId.ToULong(renderer.GetEntityId()), cameraId);
                if (!s_Histories.TryGetValue(key, out History history))
                {
                    history = new History { UnityFrame = unityFrame, Current = current, Previous = current };
                }
                else if (history.UnityFrame != unityFrame)
                {
                    history.Previous = history.Current;
                    history.Current = current;
                    history.UnityFrame = unityFrame;
                }
                else
                {
                    history.Current = current;
                }
                s_Histories[key] = history;

                Vector3 viewPosition = Vector3.zero;
                if (hasEye)
                {
                    TryGetLocalEyePosition(in logicalEye, in pose, in basisPacket, out viewPosition);
                }

                Pack(offset, in current, in history.Previous, viewPosition);
            }

            if (useOrderedCommandBuffer)
            {
                s_CommandBuffer ??= new CommandBuffer { name = "Omni Radial VFX Anchors" };
                s_CommandBuffer.Clear();
                s_CommandBuffer.SetGlobalVector(s_TagFrameId, tagFrame);
                s_CommandBuffer.SetGlobalVectorArray(s_AnchorsId, s_Data);
                context.ExecuteCommandBuffer(s_CommandBuffer);
                s_CommandBuffer.Clear();
            }
            else
            {
                Shader.SetGlobalVector(s_TagFrameId, tagFrame);
                Shader.SetGlobalVectorArray(s_AnchorsId, s_Data);
            }
        }

        private static void Pack(
            int offset,
            in Omni.Rendering.Radial.DrawTransform current,
            in Omni.Rendering.Radial.DrawTransform previous,
            Vector3 viewPosition)
        {
            Vector3 center = current.RelativePositionMantissa;
            Vector3 previousCenter = previous.RelativePositionMantissa;
            s_Data[offset + CenterField] = new Vector4(center.x, center.y, center.z, current.RelativePositionExponent);
            s_Data[offset + InfoField] = new Vector4(
                current.BasisExponent, 1.0f, previous.RelativePositionExponent, previous.BasisExponent);
            s_Data[offset + BasisField] = current.BasisRow0;
            s_Data[offset + BasisField + 1] = current.BasisRow1;
            s_Data[offset + BasisField + 2] = current.BasisRow2;
            s_Data[offset + NormalField] = current.NormalRow0;
            s_Data[offset + NormalField + 1] = current.NormalRow1;
            s_Data[offset + NormalField + 2] = current.NormalRow2;
            s_Data[offset + PreviousCenterField] = new Vector4(previousCenter.x, previousCenter.y, previousCenter.z, 0.0f);
            s_Data[offset + PreviousBasisField] = previous.BasisRow0;
            s_Data[offset + PreviousBasisField + 1] = previous.BasisRow1;
            s_Data[offset + PreviousBasisField + 2] = previous.BasisRow2;
            s_Data[offset + ViewPositionField] = new Vector4(viewPosition.x, viewPosition.y, viewPosition.z, 1.0f);
        }

        /// <summary>
        /// VFX の局所空間（基底の逆で写した空間）でのカメラの位置。カメラ正対の向き（GetViewVFXPosition）に使います。
        /// </summary>
        private static bool TryGetLocalEyePosition(
            in Omni.Logical.Position3 logicalEye,
            in Omni.Logical.RenderPose pose,
            in Omni.Rendering.Radial.BasisPacket basisPacket,
            out Vector3 local)
        {
            local = Vector3.zero;
            if (!pose.TryGetPosition(out Omni.Logical.Position3 position) ||
                !Omni.Logical.Position3.TryDifference(logicalEye, position, out Omni.Logical.Vector3 relative) ||
                !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                    relative, out Vector3 mantissa, out float exponent))
            {
                return false;
            }

            // local = B⁻¹ (眼 − 対象)。B = 行の仮数 × 2^指数。
            double m00 = basisPacket.Row0.x, m01 = basisPacket.Row0.y, m02 = basisPacket.Row0.z;
            double m10 = basisPacket.Row1.x, m11 = basisPacket.Row1.y, m12 = basisPacket.Row1.z;
            double m20 = basisPacket.Row2.x, m21 = basisPacket.Row2.y, m22 = basisPacket.Row2.z;
            double c00 = m11 * m22 - m12 * m21, c01 = m02 * m21 - m01 * m22, c02 = m01 * m12 - m02 * m11;
            double c10 = m12 * m20 - m10 * m22, c11 = m00 * m22 - m02 * m20, c12 = m02 * m10 - m00 * m12;
            double c20 = m10 * m21 - m11 * m20, c21 = m01 * m20 - m00 * m21, c22 = m00 * m11 - m01 * m10;
            double determinant = m00 * c00 + m01 * c10 + m02 * c20;
            if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-300)
            {
                return false;
            }

            double scale = Math.Pow(2.0, exponent - basisPacket.Exponent) / determinant;
            double x = (c00 * mantissa.x + c01 * mantissa.y + c02 * mantissa.z) * scale;
            double y = (c10 * mantissa.x + c11 * mantissa.y + c12 * mantissa.z) * scale;
            double z = (c20 * mantissa.x + c21 * mantissa.y + c22 * mantissa.z) * scale;
            const double limit = 1e30;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) ||
                Math.Abs(x) > limit || Math.Abs(y) > limit || Math.Abs(z) > limit)
            {
                return false;
            }

            local = new Vector3((float)x, (float)y, (float)z);
            return true;
        }

        private static int FindFreeSlot()
        {
            for (int slot = 0; slot < Capacity; slot++)
            {
                if (!s_Used[slot])
                {
                    return slot;
                }
            }
            return -1;
        }

        /// <summary>その Renderer の (Renderer, Camera) 履歴を全て消します。</summary>
        private static void RemoveHistoriesOf(ulong rendererId)
        {
            if (s_Histories.Count == 0)
            {
                return;
            }
            s_HistoryRemoval.Clear();
            foreach (HistoryKey key in s_Histories.Keys)
            {
                if (key.Renderer == rendererId)
                {
                    s_HistoryRemoval.Add(key);
                }
            }
            for (int i = 0; i < s_HistoryRemoval.Count; i++)
            {
                s_Histories.Remove(s_HistoryRemoval[i]);
            }
            s_HistoryRemoval.Clear();
        }

        private static void Release(Renderer renderer)
        {
            if (!s_Slots.TryGetValue(renderer, out int slot))
            {
                return;
            }

            s_Slots.Remove(renderer);
            s_Used[slot] = false;
            RemoveHistoriesOf(s_RendererIds[slot]);
            s_RendererIds[slot] = 0;
            Omni.Logical.Transform logical = s_Logicals[slot];
            s_Renderers[slot] = null;
            s_Logicals[slot] = null;
            s_AssignedCount--;
            Array.Clear(s_Data, slot * Stride, Stride);
            if (logical != null)
            {
                logical.ClearPresentationPlaceholder();
            }
        }
    }
}
