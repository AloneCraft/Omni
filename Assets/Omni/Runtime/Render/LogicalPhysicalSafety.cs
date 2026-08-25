using System;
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

        /// <summary>Float Originを差し引いた物理AABB最小値です。</summary>
        public readonly double3 Minimum;

        /// <summary>Float Originを差し引いた物理AABB最大値です。</summary>
        public readonly double3 Maximum;

        internal LogicalPhysicalSafetyResult(
            bool isSafe,string reason,in double3 minimum,in double3 maximum)
        {
            this.IsSafe=isSafe;
            this.Reason=reason;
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
            if(!pose.TryGetWorldPosition(out double3 logicalCenter)||
                !IsFinite(localBounds.center)||!IsFinite(localBounds.extents)||
                !LogicalRenderPose.IsFinite(pose.Basis))
            {
                return new LogicalPhysicalSafetyResult(
                    false,OmniL10n.Tr("The logical pose or Mesh Bounds is not finite"),double3.zero,double3.zero);
            }

            double3 physicalCenter;
            if(pose.PrecisionGuaranteed)
            {
                physicalCenter=logicalCenter-LogicalFloatOriginRebaseSystem.CurrentRenderOrigin.ToDouble3();
            }
            else
            {
                physicalCenter=logicalCenter-LogicalFloatOrigin.Origin.ToDouble3();
            }

            double3 localCenter=new double3(
                localBounds.center.x,localBounds.center.y,localBounds.center.z);
            double3 localExtents=new double3(
                localBounds.extents.x,localBounds.extents.y,localBounds.extents.z);
            double3 worldCenter=physicalCenter+math.mul(pose.Basis,localCenter);
            double3x3 absoluteBasis=new double3x3(
                math.abs(pose.Basis.c0),math.abs(pose.Basis.c1),math.abs(pose.Basis.c2));
            double3 worldExtents=math.mul(absoluteBasis,localExtents);
            double3 minimum=worldCenter-worldExtents;
            double3 maximum=worldCenter+worldExtents;
            if(!math.all(math.isfinite(minimum))||!math.all(math.isfinite(maximum)))
            {
                return new LogicalPhysicalSafetyResult(
                    false,OmniL10n.Tr("The transformed AABB is not finite"),minimum,maximum);
            }

            if(s_Mode==LogicalPhysicalSafetyMode.ForceProxy)
            {
                return new LogicalPhysicalSafetyResult(
                    false,OmniL10n.Tr("The proxy is forced by Omni Debug"),minimum,maximum);
            }

            double limit=s_Limit;
            bool safe=math.all(minimum>=new double3(-limit))&&
                math.all(maximum<=new double3(limit));
            string reason;
            if(safe)
            {
                reason=OmniL10n.Tr("The entire AABB is within the physical safety range");
            }
            else
            {
                reason=OmniL10n.Tr("The entire AABB exceeds ±{0:G9}m",s_Limit);
            }

            return new LogicalPhysicalSafetyResult(safe,reason,minimum,maximum);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
