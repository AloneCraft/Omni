using System;
using System.Collections.Generic;

namespace Omni.Verification
{
    /// <summary>統合描画回帰の結果状態です。未実行と非対応を成功から分離します。</summary>
    public enum RenderingRegressionStatus
    {
        NotRun = 0,
        Passed = 1,
        Failed = 2,
        Unsupported = 3,
        NotApplicable = 4,
        ExpectedDiagnosticMismatch = 5,
    }

    /// <summary>TestCaseへデータを供給する実行経路です。</summary>
    public enum RenderingRegressionExecutionPath
    {
        GameObjectMonoBehaviour = 0,
        EcsOmniBrg = 1,
        VfxMonoBehaviour = 2,
        EcsVfxHybrid = 3,
        EntitiesGraphics = 4,
    }

    /// <summary>VFX implementation assemblyがRuntime resultへ公開する最小診断契約です。</summary>
    public interface IRenderingRegressionVfxStateProvider
    {
        int ActiveEffectCount { get; }
        int AliveParticleCount { get; }
        uint SimulationGeneration { get; }
        uint LastSimulatedStep { get; }
    }

    /// <summary>実際に描画を発行する経路です。</summary>
    public enum RenderingRegressionRenderingPath
    {
        MeshRenderer = 0,
        OmniBrg = 1,
        VisualEffectGraph = 2,
        EntitiesGraphics = 3,
    }

    [Flags]
    public enum RenderingRegressionSuite
    {
        None = 0,
        Smoke = 1 << 0,
        Regression = 1 << 1,
        Extended = 1 << 2,
        Performance = 1 << 3,
    }

    public enum RenderingRegressionComparison
    {
        Depth,
        Screen,
        Shadow,
        Color,
        Normal,
        Position,
        Motion,
        Sorting,
        Equivalence,
        Interaction,
        Performance,
    }

    /// <summary>診断で個別に切り替える Omni の役割です。</summary>
    [Flags]
    public enum RenderingRegressionFeature
    {
        None = 0,
        Geometry = 1 << 0,
        DepthWrite = 1 << 1,
        DepthReconstruction = 1 << 2,
        Normals = 1 << 3,
        LightingPosition = 1 << 4,
        LightingDistance = 1 << 5,
        ShadowCaster = 1 << 6,
        ShadowReceiver = 1 << 7,
        DecalProjector = 1 << 8,
        DecalReceiver = 1 << 9,
        MotionVectors = 1 << 10,
        VfxQuad = 1 << 11,
        VfxMesh = 1 << 12,
        VfxStrip = 1 << 13,
        VfxShadow = 1 << 14,
        VfxSoftParticle = 1 << 15,
        VfxMotionVectors = 1 << 16,
        VfxDecal = 1 << 17,
        All = (1 << 18) - 1,
    }

    /// <summary>要求 Mask を作る UI 操作です。</summary>
    public enum RenderingRegressionMaskPreset
    {
        AllEnabled = 0,
        AllDisabled = 1,
        DisableOnlySelected = 2,
        EnableOnlySelected = 3,
        Custom = 4,
    }

    /// <summary>一つの代表 Logical scale を、曖昧さのない直径文字列で保持します。</summary>
    [Serializable]
    public sealed class RenderingRegressionScale
    {
        public string id;
        public string displayName;
        public string diameterMeters;
        public string definition;

        /// <summary>直径を高精度 Logical Scalar として取得します。</summary>
        public bool TryGetDiameter(out Omni.Logical.Scalar diameter) =>
            Omni.Logical.Scalar.TryParse(diameterMeters, out diameter) &&
            diameter > Omni.Logical.Scalar.Zero;
    }

    /// <summary>圧縮・Camera・時計を再現する共通 Preset です。</summary>
    [Serializable]
    public sealed class RenderingRegressionPreset
    {
        public string id;
        public string scaleId;
        public string logicalNearMeters;
        public string logicalFarMeters;
        public float linearRadius;
        public float radialScale;
        public float log2ViewScale;
        public int seed;
        public float fixedDeltaSeconds;
        public bool jitter;
        public int msaaSamples;
        public int warmupSteps;
        public int captureStep;
        public float colorAbsoluteTolerance;
    }

    /// <summary>実行可能な一つの統合描画回帰 Case です。</summary>
    [Serializable]
    public sealed class RenderingRegressionCase
    {
        public string id;
        public string title;
        public string family;
        public string defaultPresetId;
        public string fixtureId;
        public string trajectoryId;
        public RenderingRegressionComparison comparison;
        public string[] applicablePasses;
        public string[] applicableOutputs;
        public RenderingRegressionSuite suites;
        public RenderingRegressionFeature requiredFeatures;
        public float screenPositionTolerancePixels;
        public float motionVectorTolerancePixels;
        public float normalToleranceDegrees;
        public float relativePositionTolerance;
    }

    /// <summary>要求値と実効値を分離した Mask 解決結果です。</summary>
    public readonly struct RenderingRegressionMaskResolution
    {
        public RenderingRegressionMaskResolution(
            RenderingRegressionFeature requested,
            RenderingRegressionFeature effective,
            string reason)
        {
            Requested = requested;
            Effective = effective;
            Reason = reason ?? string.Empty;
        }

        public RenderingRegressionFeature Requested { get; }
        public RenderingRegressionFeature Effective { get; }
        public string Reason { get; }
        public bool FullyApplied => Requested == Effective;
    }

    /// <summary>Mask preset と機能依存から実際に適用可能な役割を求めます。</summary>
    public static class RenderingRegressionMaskResolver
    {
        /// <summary>要求 Mask と実装・実在機能の積を求め、依存不足を理由へ残します。</summary>
        public static RenderingRegressionMaskResolution Resolve(
            RenderingRegressionMaskPreset preset,
            RenderingRegressionFeature selected,
            RenderingRegressionFeature custom,
            RenderingRegressionFeature supported,
            RenderingRegressionFeature available)
        {
            RenderingRegressionFeature requested = preset switch
            {
                RenderingRegressionMaskPreset.AllEnabled => RenderingRegressionFeature.All,
                RenderingRegressionMaskPreset.AllDisabled => RenderingRegressionFeature.None,
                RenderingRegressionMaskPreset.DisableOnlySelected =>
                    RenderingRegressionFeature.All & ~selected,
                RenderingRegressionMaskPreset.EnableOnlySelected => selected,
                RenderingRegressionMaskPreset.Custom => custom,
                _ => RenderingRegressionFeature.None,
            };

            RenderingRegressionFeature effective = requested & supported & available;
            var reasons = new List<string>();
            AppendMissing("unsupported", requested & ~supported, reasons);
            AppendMissing("not present", requested & supported & ~available, reasons);

            Require(
                RenderingRegressionFeature.VfxSoftParticle,
                RenderingRegressionFeature.DepthWrite |
                RenderingRegressionFeature.DepthReconstruction,
                ref effective,
                reasons);
            Require(
                RenderingRegressionFeature.DecalReceiver,
                RenderingRegressionFeature.DepthReconstruction,
                ref effective,
                reasons);
            Require(
                RenderingRegressionFeature.VfxDecal,
                RenderingRegressionFeature.DepthReconstruction,
                ref effective,
                reasons);
            Require(
                RenderingRegressionFeature.VfxMotionVectors,
                RenderingRegressionFeature.MotionVectors,
                ref effective,
                reasons);

            return new RenderingRegressionMaskResolution(
                requested,
                effective,
                string.Join("; ", reasons));
        }

        private static void Require(
            RenderingRegressionFeature dependent,
            RenderingRegressionFeature prerequisites,
            ref RenderingRegressionFeature effective,
            List<string> reasons)
        {
            if ((effective & dependent) == 0 ||
                (effective & prerequisites) == prerequisites)
            {
                return;
            }

            effective &= ~dependent;
            reasons.Add(dependent + " requires " + prerequisites);
        }

        private static void AppendMissing(
            string label,
            RenderingRegressionFeature missing,
            List<string> reasons)
        {
            if (missing != RenderingRegressionFeature.None)
            {
                reasons.Add(label + ": " + missing);
            }
        }
    }

    /// <summary>Forward/Forward+ 不変条件と明示的な非対応を一箇所で判定します。</summary>
    public static class RenderingRegressionSupportPolicy
    {
        /// <summary>
        /// 現在 HLSL の動的診断分岐まで接続済みの機能です。
        /// 定数を宣言しただけのビットを UI で実効値として表示しません。
        /// </summary>
        public const RenderingRegressionFeature DynamicDiagnosticFeatures =
            RenderingRegressionFeature.Geometry |
            RenderingRegressionFeature.DepthWrite |
            RenderingRegressionFeature.DecalProjector |
            RenderingRegressionFeature.DecalReceiver |
            RenderingRegressionFeature.MotionVectors |
            RenderingRegressionFeature.VfxMotionVectors;

        public static bool TryParseRendererMode(
            string value, out RenderingRegressionRenderingMode mode, out string reason)
        {
            reason = string.Empty;
            if (string.Equals(value, "Forward", StringComparison.OrdinalIgnoreCase))
            {
                mode = RenderingRegressionRenderingMode.Forward;
                return true;
            }

            if (string.Equals(value, "Forward+", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "ForwardPlus", StringComparison.OrdinalIgnoreCase))
            {
                mode = RenderingRegressionRenderingMode.ForwardPlus;
                return true;
            }

            mode = RenderingRegressionRenderingMode.Forward;
            reason = string.IsNullOrWhiteSpace(value)
                ? "Renderer mode is not specified."
                : value + " is unsupported; Omni requires Forward or Forward+.";
            return false;
        }

        public static RenderingRegressionStatus GetExecutionPathStatus(
            RenderingRegressionExecutionPath path, out string reason)
        {
            if (path == RenderingRegressionExecutionPath.EntitiesGraphics)
            {
                reason = "Entities Graphics is not implemented (RENDER-EG-001).";
                return RenderingRegressionStatus.Unsupported;
            }
            if (!RenderingRegressionExecutionBackends.IsAvailable(path))
            {
                reason = RenderingRegressionExecutionBackends.EntitiesMissingReason;
                return RenderingRegressionStatus.Unsupported;
            }
            if (RenderingRegressionExecutionBackends.RequiresVfxGraph(path) &&
                !RenderingRegressionExecutionBackends.IsVfxGraphInstalled)
            {
                reason = RenderingRegressionExecutionBackends.VfxGraphMissingReason;
                return RenderingRegressionStatus.Unsupported;
            }

            reason = string.Empty;
            return RenderingRegressionStatus.NotRun;
        }
    }

    public enum RenderingRegressionRenderingMode
    {
        Forward = 0,
        ForwardPlus = 1,
    }

    /// <summary>Performance行列のinstance/emitter数を実Adapterへ渡す契約です。</summary>
    public interface IRenderingRegressionInstanceCountReceiver
    {
        int ConfiguredInstanceCount { get; }
        bool ConfigureInstanceCount(int instanceCount, out string reason);
    }

    /// <summary>複数 Camera が同一 frame を描画しても一度だけ進む固定時計です。</summary>
    [Serializable]
    public sealed class RenderingRegressionClock
    {
        private ulong m_LastFrameId = ulong.MaxValue;

        public double TimeSeconds { get; private set; }
        public uint StepIndex { get; private set; }
        public bool IsPlaying { get; private set; }

        public void Play() => IsPlaying = true;
        public void Pause() => IsPlaying = false;

        public void Reset()
        {
            TimeSeconds = 0d;
            StepIndex = 0;
            m_LastFrameId = ulong.MaxValue;
        }

        public bool AdvanceFrame(ulong frameId, double fixedDeltaSeconds)
        {
            if (!IsPlaying || m_LastFrameId == frameId ||
                !double.IsFinite(fixedDeltaSeconds) || fixedDeltaSeconds <= 0d)
            {
                return false;
            }

            m_LastFrameId = frameId;
            TimeSeconds += fixedDeltaSeconds;
            StepIndex++;
            return true;
        }

        public bool Step(double fixedDeltaSeconds)
        {
            if (!double.IsFinite(fixedDeltaSeconds) || fixedDeltaSeconds <= 0d)
            {
                return false;
            }

            TimeSeconds += fixedDeltaSeconds;
            StepIndex++;
            return true;
        }
    }

    /// <summary>Builder と自動テストが共有する既定 Case/Scale/Preset の正本です。</summary>
    public static class RenderingRegressionDefaults
    {
        public static IReadOnlyList<RenderingRegressionScale> CreateScales() =>
            new[]
            {
                Scale("S0", "Nano", "0.0000001", "基準球の直径/基準Boxの最大辺長"),
                Scale("S1", "Human", "1", "基準球の直径/基準Boxの最大辺長"),
                Scale("S2", "City", "1000", "基準球の直径/基準Boxの最大辺長"),
                Scale("S3", "Earth", "12742000", "地球直径級"),
                Scale("S4", "Interstellar", "9460730472580800", "1光年"),
                Scale("S5", "ObservableUniverse", "879847933949034400000000000", "930億光年の直径"),
            };

        public static IReadOnlyList<RenderingRegressionPreset> CreatePresets() =>
            new[]
            {
                Preset("P-STD", "S1", "0.01", "879847933949034400000000000", 10f),
                Preset("P-NANO", "S0", "0.000000001", "1", 0.001f),
                Preset("P-MAX", "S5", "1", "879847933949034400000000000", 200f),
                Preset("P-R200", "S1", "0.000000001", "1000000", 200f),
                Preset("P-R002", "S1", "0.000000001", "1000000", 0.02f),
                Preset("P-R0002", "S0", "0.000000001", "1", 0.002f),
                Preset("P-R0001", "S0", "0.000000001", "1", 0.001f),
            };

        public static IReadOnlyList<RenderingRegressionCase> CreateCases()
        {
            var cases = new List<RenderingRegressionCase>();
            Add(cases, "DEP", 5, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.DepthWrite |
                RenderingRegressionFeature.DepthReconstruction);
            Add(cases, "SHD", 3, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.ShadowCaster |
                RenderingRegressionFeature.ShadowReceiver);
            Add(cases, "DEC", 3, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.DepthReconstruction |
                RenderingRegressionFeature.DecalProjector |
                RenderingRegressionFeature.DecalReceiver);
            Add(cases, "BUF", 2, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.DepthWrite |
                RenderingRegressionFeature.Normals);
            Add(cases, "MOT", 4, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.MotionVectors);
            Add(cases, "ALP", 2, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.DepthWrite);
            Add(cases, "LIT", 2, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.Normals |
                RenderingRegressionFeature.LightingPosition |
                RenderingRegressionFeature.LightingDistance);
            Add(cases, "SCL", 3, RenderingRegressionFeature.Geometry |
                RenderingRegressionFeature.DepthWrite);
            Add(cases, "VFX", 12, RenderingRegressionFeature.Geometry);
            Add(cases, "ECS", 2, RenderingRegressionFeature.Geometry);
            Add(cases, "CAM", 3, RenderingRegressionFeature.Geometry);
            Add(cases, "ED", 4, RenderingRegressionFeature.Geometry);
            return cases;
        }

        private static RenderingRegressionScale Scale(
            string id, string displayName, string diameter, string definition) =>
            new()
            {
                id = id,
                displayName = displayName,
                diameterMeters = diameter,
                definition = definition,
            };

        private static RenderingRegressionPreset Preset(
            string id, string scaleId, string near, string far, float linearRadius) =>
            new()
            {
                id = id,
                scaleId = scaleId,
                logicalNearMeters = near,
                logicalFarMeters = far,
                linearRadius = linearRadius,
                radialScale = RadialSettings.SeamlessRadialScale(linearRadius),
                log2ViewScale = 0f,
                seed = 0x4f4d4e49,
                fixedDeltaSeconds = 1f / 60f,
                jitter = false,
                msaaSamples = 1,
                warmupSteps = 8,
                captureStep = 16,
                colorAbsoluteTolerance = 0.01f,
            };

        private static void Add(
            List<RenderingRegressionCase> cases,
            string family,
            int count,
            RenderingRegressionFeature features)
        {
            for (int index = 1; index <= count; index++)
            {
                cases.Add(new RenderingRegressionCase
                {
                    id = family + "-" + index.ToString("000"),
                    title = GetTitle(family, index),
                    family = family,
                    defaultPresetId = family == "SCL" && index == 1 ? "P-NANO" : "P-STD",
                    fixtureId = GetFixture(family, index),
                    trajectoryId = GetTrajectory(family, index),
                    comparison = GetComparison(family, index),
                    applicablePasses = GetPasses(family, index),
                    applicableOutputs = GetOutputs(family, index),
                    suites = GetSuites(family, index),
                    requiredFeatures = GetFeatures(family, index, features),
                    screenPositionTolerancePixels = 1f,
                    motionVectorTolerancePixels = 1f,
                    normalToleranceDegrees = 1f,
                    relativePositionTolerance = 1.0e-4f,
                });
            }
        }

        private static string GetTitle(string family, int index) => family switch
        {
            "DEP" => Pick(index, "Intersecting surfaces", "Huge triangle",
                "Subdivision comparison", "Long primitive", "Eye/Near/Far/Linear-Log boundaries"),
            "SHD" => Pick(index, "Ceiling/beam shadow stability",
                "Directional/Point/Spot shadows", "Cascade receiver boundary"),
            "DEC" => Pick(index, "Decal BaseColor", "Decal Normal", "Decal material properties"),
            "BUF" => Pick(index, "DepthOnly/DepthNormals consistency", "SSAO depth and normals"),
            "MOT" => Pick(index, "Rotate/stop/rotate", "Translate/stop",
                "Camera and object motion", "Runtime setting transition"),
            "ALP" => Pick(index, "Alpha clip pass consistency", "Transparent sorting"),
            _ => GetTitlePart2(family, index),
        };

        private static string GetTitlePart2(string family, int index) => family switch
        {
            "LIT" => Pick(index, "Light range and attenuation",
                "Normal/tangent/non-uniform scale"),
            "SCL" => Pick(index, "Six representative scales", "Logical near limit",
                "Hierarchy/rotation/non-uniform scale"),
            "VFX" => Pick(index, "Quad/Billboard", "Mesh particle", "Particle strip",
                "Shader Graph output", "Lit particle shadow", "Soft particle/depth fade",
                "Particle motion vectors", "Spawn/death/slot reuse", "Local/world simulation",
                "Logical anchor change", "Off-screen recovery/culling/sorting",
                "URP Lit Decal Particle"),
            _ => GetTitlePart3(family, index),
        };

        private static string GetTitlePart3(string family, int index) => family switch
        {
            "ECS" => Pick(index, "MonoBehaviour vs ECS to Omni BRG",
                "MonoBehaviour vs ECS VFX Hybrid"),
            "CAM" => Pick(index, "Standard and Omni camera coexistence",
                "RenderTexture camera", "Camera order and state leakage"),
            "ED" => Pick(index, "Scene View exploration on/off", "External observer",
                "Selection/Picking/Gizmo", "Multiple Scene Views"),
            _ => family + " rendering regression " + index,
        };

        private static string Pick(int index, params string[] values) =>
            index > 0 && index <= values.Length ? values[index - 1] : "Unknown case";

        private static string GetFixture(string family, int index) => family switch
        {
            "DEP" => Pick(index, "DepthCrossing", "HugeTriangle", "SubdivisionGrid",
                "LongPrimitive", "BoundaryPlanes"),
            "SHD" => Pick(index, "CeilingBeam", "ThreeLights", "CascadeReceiver"),
            "DEC" => "DecalProjector",
            "BUF" => Pick(index, "BufferWitness", "SsaoWitness"),
            "MOT" => "RigidMotion",
            "ALP" => Pick(index, "AlphaClipSurface", "TransparentLayers"),
            "LIT" => Pick(index, "ThreeLights", "AnisotropicSurface"),
            "SCL" => Pick(index, "ReferenceDiameter", "NearBoundary", "Hierarchy"),
            _ => GetFixturePart2(family, index),
        };

        private static string GetFixturePart2(string family, int index) => family switch
        {
            "VFX" => Pick(index, "VFX_Quad", "VFX_Mesh", "VFX_Strip", "VFX_ShaderGraph",
                "VFX_Mesh", RenderingRegressionSoftParticleFixture.FixtureName, "VFX_Quad", "VFX_Quad",
                "VFX_Mesh", "VFX_Mesh", "VFX_Quad", "VFX_LitDecal"),
            "ECS" => index == 1 ? "ReferenceDiameter" : "VFX_Quad",
            _ => "ReferenceDiameter",
        };

        private static string GetTrajectory(string family, int index) => family switch
        {
            "DEP" => Pick(index, "CrossingSweep", "CameraDolly", "Static",
                "LateralSweep", "BoundaryCrossing"),
            "SHD" => Pick(index, "CameraAndCasterSweep", "LightRangeSweep", "CameraDolly"),
            "DEC" => "ProjectorSweep",
            "BUF" => index == 1 ? "Static" : "CameraOrbit",
            "MOT" => Pick(index, "RotateStopRotate", "TranslateStop",
                "CameraObjectMotion", "CompressionModeSwitch"),
            "ALP" => index == 1 ? "CutoffSweep" : "DepthOrderCrossing",
            "LIT" => index == 1 ? "LightRangeSweep" : "RotateAndScale",
            "SCL" => Pick(index, "ScaleSequence", "NearCrossing", "ParentChildMotion"),
            _ => GetTrajectoryPart2(family, index),
        };

        private static string GetTrajectoryPart2(string family, int index) => family switch
        {
            "VFX" => Pick(index, "CameraOrbit", "CameraOrbit", "EmitterSweep", "CameraOrbit",
                "LightOrbit", "DepthIntersection", "MoveStopMove", "GenerationReuse",
                "AnchorTranslation", "OriginRebase", "LeaveAndReturn", "ProjectorSweep"),
            "ECS" => "PathReplay",
            "CAM" => Pick(index, "CameraAlternation", "RenderTextureCapture", "CameraOrderABA"),
            "ED" => Pick(index, "ExploreToggle", "ObserverSwitch", "OsInputSelection",
                "MultiViewAlternation"),
            _ => "Static",
        };

        private static RenderingRegressionComparison GetComparison(string family, int index)
        {
            if (family == "DEP") return index == 5
                ? RenderingRegressionComparison.Position : RenderingRegressionComparison.Depth;
            if (family == "SHD") return RenderingRegressionComparison.Shadow;
            if (family == "DEC") return index == 2
                ? RenderingRegressionComparison.Normal : RenderingRegressionComparison.Color;
            if (family == "BUF") return index == 1
                ? RenderingRegressionComparison.Position : RenderingRegressionComparison.Color;
            if (family == "MOT") return RenderingRegressionComparison.Motion;
            if (family == "ALP") return RenderingRegressionComparison.Sorting;
            if (family == "LIT") return index == 2
                ? RenderingRegressionComparison.Normal : RenderingRegressionComparison.Color;
            if (family == "SCL") return index == 2
                ? RenderingRegressionComparison.Position : RenderingRegressionComparison.Screen;
            if (family == "ED") return index == 2
                ? RenderingRegressionComparison.Screen : RenderingRegressionComparison.Interaction;
            // VFX-006はsoft particleの不透明度を、受け面との既知の深度差から求めた期待値と比べます。
            if (family == "VFX" && index == 6) return RenderingRegressionComparison.Color;
            return RenderingRegressionComparison.Equivalence;
        }

        private static string[] GetPasses(string family, int index) => family switch
        {
            "DEP" or "SCL" => new[] { "UniversalForward", "DepthOnly" },
            "SHD" => new[] { "ShadowCaster", "UniversalForward" },
            "DEC" => index == 2
                ? new[] { "DBufferProjector", "DepthNormals", "UniversalForward" }
                : new[] { "DBufferProjector", "ScreenSpace", "UniversalForward" },
            "BUF" => new[] { "DepthOnly", "DepthNormals", "UniversalForward" },
            "MOT" => new[] { "MotionVectors" },
            "ALP" => new[] { "UniversalForward", "DepthOnly", "DepthNormals", "ShadowCaster", "MotionVectors" },
            "LIT" => new[] { "DepthNormals", "UniversalForward" },
            "VFX" => new[] { "VFX Output" },
            "ECS" => new[] { "UniversalForward", "DepthOnly", "MotionVectors" },
            "ED" => new[] { "SceneView", "Picking" },
            _ => new[] { "UniversalForward" },
        };

        private static string[] GetOutputs(string family, int index)
        {
            if (family == "VFX")
            {
                return new[] { Pick(index, "Quad", "Mesh", "Strip", "ShaderGraph",
                    "Lit+Shadow", "Quad+Depth", "Quad+MotionVectors", "Quad+Generation",
                    "Mesh Local/World", "Mesh+Anchor", "Quad+Culling", "URP Lit Decal") };
            }
            if (family == "ECS") return index == 1
                ? new[] { "GameObject", "ECS Omni BRG" }
                : new[] { "VFX MonoBehaviour", "ECS VFX Hybrid" };
            if (family == "CAM") return index == 2
                ? new[] { "RenderTexture" } : new[] { "Camera A", "Camera B" };
            return Array.Empty<string>();
        }

        private static RenderingRegressionSuite GetSuites(string family, int index)
        {
            RenderingRegressionSuite suites = RenderingRegressionSuite.Regression;
            string id = family + "-" + index.ToString("000");
            if (id is "DEP-001" or "DEP-005" or "SHD-002" or "BUF-001" or
                "MOT-001" or "LIT-001" or "SCL-001" or "SCL-002" or
                "VFX-001" or "VFX-002" or "VFX-003" or "VFX-004" or
                "VFX-007" or "ECS-001" or "ECS-002" or "CAM-001")
            {
                suites |= RenderingRegressionSuite.Smoke;
            }
            if (id is "DEP-003" or "SHD-003" or "DEC-002" or "DEC-003" or
                "BUF-002" or "MOT-004" or "ALP-002" or "VFX-011" or "ED-004")
            {
                suites |= RenderingRegressionSuite.Extended;
            }
            if (family == "ECS" || id is "SCL-001" or "SCL-003" or "VFX-011")
            {
                suites |= RenderingRegressionSuite.Performance;
            }
            return suites;
        }

        private static RenderingRegressionFeature GetFeatures(
            string family, int index, RenderingRegressionFeature defaults)
        {
            if (family != "VFX") return defaults;
            RenderingRegressionFeature output = index switch
            {
                1 or 4 or 6 or 7 or 8 or 11 => RenderingRegressionFeature.VfxQuad,
                2 or 5 or 9 or 10 => RenderingRegressionFeature.VfxMesh,
                3 => RenderingRegressionFeature.VfxStrip,
                12 => RenderingRegressionFeature.VfxDecal,
                _ => RenderingRegressionFeature.None,
            };
            if (index == 5) output |= RenderingRegressionFeature.VfxShadow;
            if (index == 6) output |= RenderingRegressionFeature.VfxSoftParticle |
                RenderingRegressionFeature.DepthWrite |
                RenderingRegressionFeature.DepthReconstruction;
            if (index is 7 or 8 or 10) output |= RenderingRegressionFeature.VfxMotionVectors |
                RenderingRegressionFeature.MotionVectors;
            if (index == 12) output |= RenderingRegressionFeature.DepthReconstruction;
            return defaults | output;
        }
    }
}
