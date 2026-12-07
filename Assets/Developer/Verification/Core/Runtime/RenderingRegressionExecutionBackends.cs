using System;

namespace Omni.Verification
{
    /// <summary>
    /// Entities に依存する実行経路（ECS→Omni BRG、ECS→VFX Hybrid）の差し込み口です。
    /// com.unity.entities が無い環境では OmniVerification.Ecs がコンパイルされず登録も無いので、
    /// これらの経路は理由付きで Unsupported になります。VFX を描く経路（VFX、ECS→VFX Hybrid）は、
    /// com.unity.visualeffectgraph が無いと fixture の .vfx を import できないので、同じく Unsupported です。
    /// </summary>
    public static class RenderingRegressionExecutionBackends
    {
        public const string EntitiesMissingReason =
            "com.unity.entities is not installed, so the ECS execution paths are unavailable.";

        public const string VfxGraphMissingReason =
            "com.unity.visualeffectgraph is not installed, so the VFX execution paths are unavailable.";

        /// <summary>com.unity.visualeffectgraph が導入されていれば true です。</summary>
        public static bool IsVfxGraphInstalled
        {
            get
            {
#if OMNI_VERIFICATION_VFX_GRAPH
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>VFX Graph の fixture を描く経路なら true です。</summary>
        public static bool RequiresVfxGraph(RenderingRegressionExecutionPath path)
        {
            return path == RenderingRegressionExecutionPath.VfxMonoBehaviour ||
                path == RenderingRegressionExecutionPath.EcsVfxHybrid;
        }

        /// <summary>slot へ ECS→Omni BRG の driver を追加して設定します。</summary>
        public static Action<RenderingRegressionEcsBrgSlot> EcsBrgInstaller { get; private set; }

        /// <summary>ECS→VFX Hybrid の anchor 時計を作ります。</summary>
        public static Func<IRenderingRegressionVfxHybridAnchor> VfxHybridAnchorFactory { get; private set; }

        /// <summary>OmniVerification.Ecs が読み込み時に呼びます。null を渡すと登録を外します。</summary>
        public static void RegisterEcs(
            Action<RenderingRegressionEcsBrgSlot> ecsBrgInstaller,
            Func<IRenderingRegressionVfxHybridAnchor> vfxHybridAnchorFactory)
        {
            EcsBrgInstaller = ecsBrgInstaller;
            VfxHybridAnchorFactory = vfxHybridAnchorFactory;
        }

        public static bool IsAvailable(RenderingRegressionExecutionPath path)
        {
            switch (path)
            {
                case RenderingRegressionExecutionPath.EcsOmniBrg:
                    return EcsBrgInstaller != null;
                case RenderingRegressionExecutionPath.EcsVfxHybrid:
                    return VfxHybridAnchorFactory != null;
                default:
                    return true;
            }
        }
    }

    /// <summary>ECS→VFX Hybrid で、実 Entity/System が進める anchor 時計です。</summary>
    public interface IRenderingRegressionVfxHybridAnchor : IDisposable
    {
        int EntityCount { get; }

        void Reset();

        bool TryStep(
            in RenderingRegressionVfxHybridInput input,
            out RenderingRegressionVfxHybridState state);
    }

    public struct RenderingRegressionVfxHybridInput
    {
        public double TimeSeconds;
        public uint StepIndex;
        public uint Seed;
        public Omni.Logical.Position3 AnchorCenter;
        public Omni.Logical.Scalar TranslationAmplitude;
    }

    public struct RenderingRegressionVfxHybridState
    {
        public uint StepIndex;
        public uint Seed;
        public Omni.Logical.Position3 CurrentAnchor;
        public Omni.Logical.Position3 PreviousAnchor;
        public bool HistoryValid;
    }

    /// <summary>VFX fixture の Logical anchor の軌道です。MonoBehaviour 経路と ECS 経路が共有します。</summary>
    public static class RenderingRegressionVfxAnchor
    {
        public static bool TryEvaluate(
            double timeSeconds,
            in Omni.Logical.Position3 center,
            in Omni.Logical.Scalar amplitude,
            out Omni.Logical.Position3 anchor)
        {
            anchor = center;
            if (!Omni.Logical.Scalar.TryFromFloat(
                    (float)Math.Sin(timeSeconds), out Omni.Logical.Scalar sin) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    (float)Math.Cos(timeSeconds), out Omni.Logical.Scalar cos) ||
                !Omni.Logical.Scalar.TryMultiply(amplitude, sin, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryMultiply(amplitude, cos, out Omni.Logical.Scalar z) ||
                !Omni.Logical.Vector3.TryAdd(
                    center.Value,
                    new Omni.Logical.Vector3(x, Omni.Logical.Scalar.Zero, z),
                    out Omni.Logical.Vector3 position))
            {
                return false;
            }

            anchor = new Omni.Logical.Position3(position);
            return true;
        }
    }
}
