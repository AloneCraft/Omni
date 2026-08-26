using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>有限描画プロキシを強制するかどうかです。</summary>
    public enum LogicalPhysicalSafetyMode
    {
        /// <summary>論理AABBが安全域内ならUnity標準Transformを使います。</summary>
        Auto,

        /// <summary>安全域内でも有限描画プロキシを使います。</summary>
        ForceProxy,
    }

    /// <summary>論理AABBをUnity標準空間へ置けるか判定した結果です。</summary>
    public readonly struct LogicalPhysicalSafetyResult
    {
        /// <summary>元RendererとColliderをUnity標準経路で使用できる場合はtrueです。</summary>
        public readonly bool IsSafe;

        /// <summary>診断表示用の判定理由です。</summary>
        public readonly string Reason;

        /// <summary>LogicalワールドAABBです。安全域外でも失われない正本です。</summary>
        public readonly LogicalAabb LogicalBounds;

        /// <summary>安全域内AABBのfloat描画空間最小値です。</summary>
        public readonly float3 Minimum;

        /// <summary>安全域内AABBのfloat描画空間最大値です。</summary>
        public readonly float3 Maximum;

        internal LogicalPhysicalSafetyResult(
            bool isSafe,
            string reason,
            in LogicalAabb logicalBounds,
            in float3 minimum,
            in float3 maximum)
        {
            this.IsSafe=isSafe;
            this.Reason=reason;
            this.LogicalBounds=logicalBounds;
            this.Minimum=minimum;
            this.Maximum=maximum;
        }
    }

    /// <summary>
    /// LogicalTransformの全Mesh AABBがUnity標準編集空間へ収まるかを判定します。
    /// Renderer.boundsには触れず、MeshアセットのローカルBoundsだけを使用します。
    /// </summary>
    public static class LogicalPhysicalSafety
    {
        /// <summary>既定のUnity標準Transform安全域です。単位はメートルです。</summary>
        public const float DefaultLimit=10000.0f;

        private static float s_Limit=DefaultLimit;
        private static LogicalPhysicalSafetyMode s_Mode=LogicalPhysicalSafetyMode.Auto;

        /// <summary>現在のEditorセッションまたは実行環境で使う安全域です。</summary>
        public static float Limit
        {
            get=>s_Limit;
            set
            {
                if(!float.IsFinite(value)||value<=0.0f)
                {
                    s_Limit=DefaultLimit;
                    return;
                }

                s_Limit=value;
            }
        }

        /// <summary>現在の有限プロキシ強制モードです。</summary>
        public static LogicalPhysicalSafetyMode Mode
        {
            get=>s_Mode;
            set=>s_Mode=value;
        }

        /// <summary>デバッグ上書きを既定値へ戻します。</summary>
        public static void ResetDefaults()
        {
            s_Limit=DefaultLimit;
            s_Mode=LogicalPhysicalSafetyMode.Auto;
        }

        /// <summary>
        /// 論理姿勢で変換したローカルBounds全体が、現在の物理安全域へ収まるか判定します。
        /// </summary>
        public static LogicalPhysicalSafetyResult Evaluate(
            in LogicalRenderPose pose,in Bounds localBounds)
        {
            if(!IsFinite(localBounds.center)||!IsFinite(localBounds.extents)||
                !pose.TryGetWorldAabb(localBounds,out LogicalAabb logicalBounds)||
                !logicalBounds.TryGetMinimum(out LogicalPosition3 logicalMinimum)||
                !logicalBounds.TryGetMaximum(out LogicalPosition3 logicalMaximum))
            {
                return new LogicalPhysicalSafetyResult(
                    false,
                    OmniL10n.Tr("The logical pose or Mesh Bounds cannot be represented"),
                    default,
                    float3.zero,
                    float3.zero);
            }

            if(!LogicalScalar.TryFromFloat(s_Limit,out LogicalScalar logicalLimit)||
                !LogicalScalar.TryNegate(logicalLimit,out LogicalScalar negativeLimit))
            {
                return new LogicalPhysicalSafetyResult(
                    false,
                    OmniL10n.Tr("The physical safety range cannot be represented"),
                    logicalBounds,
                    float3.zero,
                    float3.zero);
            }

            if(s_Mode==LogicalPhysicalSafetyMode.ForceProxy)
            {
                return new LogicalPhysicalSafetyResult(
                    false,
                    OmniL10n.Tr("The proxy is forced by Omni Debug"),
                    logicalBounds,
                    float3.zero,
                    float3.zero);
            }

            bool safe=
                logicalMinimum.Value.X>=negativeLimit&&
                logicalMinimum.Value.Y>=negativeLimit&&
                logicalMinimum.Value.Z>=negativeLimit&&
                logicalMaximum.Value.X<=logicalLimit&&
                logicalMaximum.Value.Y<=logicalLimit&&
                logicalMaximum.Value.Z<=logicalLimit;
            float3 minimum=float3.zero;
            float3 maximum=float3.zero;
            if(safe&&
                (!logicalMinimum.TryToFloat3(out minimum)||
                 !logicalMaximum.TryToFloat3(out maximum)))
            {
                safe=false;
            }

            string reason;
            if(safe)
            {
                reason=OmniL10n.Tr("The entire AABB is within the physical safety range");
            }
            else
            {
                reason=OmniL10n.Tr("The entire AABB exceeds ±{0:G9}m",s_Limit);
            }

            return new LogicalPhysicalSafetyResult(
                safe,reason,logicalBounds,minimum,maximum);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
