using Unity.Entities;

namespace Omni.Verification.Ecs
{
    /// <summary>Entity が正本として保持する現在／前フレームの Logical world pose です。</summary>
    public struct RenderingRegressionLogicalPose : IComponentData
    {
        public Omni.Logical.Position3 CurrentPosition;
        public Omni.Logical.Matrix3x3 CurrentBasis;
        public Omni.Logical.Position3 PreviousPosition;
        public Omni.Logical.Matrix3x3 PreviousBasis;
        public byte HistoryValid;
    }

    /// <summary>resident slot と再利用世代を混同しない安定描画 ID です。</summary>
    public struct RenderingRegressionRenderIdentity : IComponentData
    {
        public uint StableId;
        public uint Generation;
        public int MeshId;
        public int MaterialId;
        public Entity Parent;
    }

    /// <summary>共通時計から決定的 pose を得るための Case 軌道です。</summary>
    public struct RenderingRegressionTrajectory : IComponentData
    {
        public Omni.Logical.Position3 BasePosition;
        public Omni.Logical.Scalar TranslationAmplitudeMeters;
        public float AngularSpeedRadians;
        public float PhaseRadians;
        public Unity.Mathematics.float3 Scale;
    }

    /// <summary>MonoBehaviour と ECS System が共有する固定時刻 singleton です。</summary>
    public struct RenderingRegressionEcsClock : IComponentData
    {
        public double TimeSeconds;
        public uint StepIndex;
    }
}
