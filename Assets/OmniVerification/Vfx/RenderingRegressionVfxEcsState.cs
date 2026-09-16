using Unity.Entities;

namespace Omni.Verification.Vfx
{
    /// <summary>Hybrid VFX bridge が読む実 Entity の現在/前 Logical anchor と世代です。</summary>
    public struct RenderingRegressionVfxEcsState : IComponentData
    {
        public Omni.Logical.Position3 CurrentAnchor;
        public Omni.Logical.Position3 PreviousAnchor;
        public double TimeSeconds;
        public uint StepIndex;
        public uint Seed;
        public uint Generation;
        public byte HistoryValid;
    }

    public struct RenderingRegressionVfxEcsClock : IComponentData
    {
        public double TimeSeconds;
        public uint StepIndex;
        public uint Seed;
        public Omni.Logical.Position3 AnchorCenter;
        public Omni.Logical.Scalar TranslationAmplitude;
    }
}
