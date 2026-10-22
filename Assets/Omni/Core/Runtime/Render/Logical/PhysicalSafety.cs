using Omni;
using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>有限描画プロキシを強制するかどうかです。設定UIには出さず、既定はAutoです（ForceProxyはテストが使います）。</summary>
    public enum PhysicalSafetyMode
    {
        /// <summary>論理AABBが安全域内ならUnity標準Transformを使います。</summary>
        Auto,

        /// <summary>安全域内でも有限描画プロキシを使います。</summary>
        ForceProxy,
    }

    /// <summary>論理AABBをUnity標準空間へ置けるか判定した結果です。</summary>
    public readonly struct PhysicalSafetyResult
    {
        /// <summary>元RendererとColliderをUnity標準経路で使用できる場合はtrueです。</summary>
        public readonly bool IsSafe;

        /// <summary>診断表示用の判定理由です。</summary>
        public readonly string Reason;

        /// <summary>LogicalワールドAABBです。安全域外でも失われない正本です。</summary>
        public readonly Omni.Logical.Aabb Bounds;

        /// <summary>安全域内AABBのfloat描画空間最小値です。</summary>
        public readonly float3 Minimum;

        /// <summary>安全域内AABBのfloat描画空間最大値です。</summary>
        public readonly float3 Maximum;

        internal PhysicalSafetyResult(
            bool isSafe,
            string reason,
            in Omni.Logical.Aabb logicalBounds,
            in float3 minimum,
            in float3 maximum)
        {
            this.IsSafe=isSafe;
            this.Reason=reason;
            this.Bounds=logicalBounds;
            this.Minimum=minimum;
            this.Maximum=maximum;
        }
    }
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "LogicalPhysicalSafety")]

    /// <summary>
    /// LogicalTransformの全Mesh AABBがUnity標準編集空間へ収まるかを判定します。
    /// Renderer.boundsには触れず、MeshアセットのローカルBoundsだけを使用します。
    /// </summary>
    public static class PhysicalSafety
    {
        /// <summary>
        /// 既定のUnity標準Transform安全域です。単位はメートルです。
        /// float の刻み（ulp）は 1e4 m で約 1 mm、1e5 m で約 7.8 mm、1e6 m で約 6.3 cm です。既定は、標準の描画経路で 1 mm の刻みを保てる上限です。
        /// Unity にこの値を問い合わせる API は無いので、固定値としてここで定めます。利用者が変える設定欄はありません（<see cref="Limit"/>の setter はテストが使います）。
        /// </summary>
        public const float DefaultLimit=10000.0f;

        private static float s_Limit=DefaultLimit;
        private static Omni.Logical.PhysicalSafetyMode s_Mode=Omni.Logical.PhysicalSafetyMode.Auto;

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
        public static Omni.Logical.PhysicalSafetyMode Mode
        {
            get=>s_Mode;
            set=>s_Mode=value;
        }

        /// <summary>デバッグ上書きを既定値へ戻します。</summary>
        public static void ResetDefaults()
        {
            s_Limit=DefaultLimit;
            s_Mode=Omni.Logical.PhysicalSafetyMode.Auto;
        }

        /// <summary>
        /// 論理姿勢で変換したローカルBounds全体が、現在の物理安全域へ収まるか判定します。
        /// </summary>
        public static Omni.Logical.PhysicalSafetyResult Evaluate(
            in Omni.Logical.RenderPose pose,in Bounds localBounds)
        {
            if(!IsFinite(localBounds.center)||!IsFinite(localBounds.extents)||
                !pose.TryGetWorldAabb(localBounds,out Omni.Logical.Aabb logicalBounds)||
                !logicalBounds.TryGetMinimum(out Omni.Logical.Position3 logicalMinimum)||
                !logicalBounds.TryGetMaximum(out Omni.Logical.Position3 logicalMaximum))
            {
                return new Omni.Logical.PhysicalSafetyResult(
                    false,
                    OmniL10n.Tr("The logical pose or Mesh Bounds cannot be represented"),
                    default,
                    float3.zero,
                    float3.zero);
            }

            if(!Omni.Logical.Scalar.TryFromFloat(s_Limit,out Omni.Logical.Scalar logicalLimit)||
                !Omni.Logical.Scalar.TryNegate(logicalLimit,out Omni.Logical.Scalar negativeLimit))
            {
                return new Omni.Logical.PhysicalSafetyResult(
                    false,
                    OmniL10n.Tr("The physical safety range cannot be represented"),
                    logicalBounds,
                    float3.zero,
                    float3.zero);
            }

            if(s_Mode==Omni.Logical.PhysicalSafetyMode.ForceProxy)
            {
                return new Omni.Logical.PhysicalSafetyResult(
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

            return new Omni.Logical.PhysicalSafetyResult(
                safe,reason,logicalBounds,minimum,maximum);
        }

        private static bool IsFinite(global::UnityEngine.Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
