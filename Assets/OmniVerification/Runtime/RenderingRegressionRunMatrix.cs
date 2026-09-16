using System;
using System.Collections.Generic;
using System.Linq;

namespace Omni.Verification
{
    [Serializable]
    public sealed class RenderingRegressionRunRequest
    {
        public string caseId;
        public string presetId;
        public RenderingRegressionRenderingMode rendererMode;
        public RenderingRegressionExecutionPath executionPath;
        public int instanceCount = 1;
    }

    /// <summary>同じ Case/Preset を Forward/Forward+ と各 execution path へ展開します。</summary>
    public static class RenderingRegressionRunMatrix
    {
        public static readonly int[] PerformanceInstanceCounts =
            { 1, 100, 1_000, 10_000, 100_000 };

        public static IReadOnlyList<RenderingRegressionRunRequest> Create(
            RenderingRegressionSuite suite)
        {
            return suite switch
            {
                RenderingRegressionSuite.Smoke => CreateSmoke(),
                RenderingRegressionSuite.Regression => CreateCaseSuite(suite),
                RenderingRegressionSuite.Extended => CreateCaseSuite(suite),
                RenderingRegressionSuite.Performance => CreatePerformance(),
                _ => Array.Empty<RenderingRegressionRunRequest>(),
            };
        }

        private static IReadOnlyList<RenderingRegressionRunRequest> CreateSmoke()
        {
            var requests = new List<RenderingRegressionRunRequest>();
            AddRendererPair(requests, "DEP-001", "P-STD",
                RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            AddRendererPair(requests, "SCL-001", "P-NANO",
                RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            AddRendererPair(requests, "SCL-001", "P-MAX",
                RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            foreach (string id in new[] { "VFX-001", "VFX-002", "VFX-003", "VFX-004", "VFX-012" })
            {
                AddRendererPair(requests, id, "P-STD",
                    RenderingRegressionExecutionPath.VfxMonoBehaviour);
            }
            AddRendererPair(requests, "ECS-001", "P-STD",
                RenderingRegressionExecutionPath.EcsOmniBrg);
            AddRendererPair(requests, "ECS-002", "P-STD",
                RenderingRegressionExecutionPath.EcsVfxHybrid);
            return requests;
        }

        private static IReadOnlyList<RenderingRegressionRunRequest> CreateCaseSuite(
            RenderingRegressionSuite suite)
        {
            var requests = new List<RenderingRegressionRunRequest>();
            foreach (RenderingRegressionCase regressionCase in
                     RenderingRegressionDefaults.CreateCases().Where(item =>
                         (item.suites & suite) != 0 &&
                         item.family != "ED"))
            foreach (RenderingRegressionRenderingMode mode in RendererModes())
            {
                Add(requests, regressionCase.id, regressionCase.defaultPresetId, mode,
                    ExecutionPathFor(regressionCase));
            }
            return requests;
        }

        private static IReadOnlyList<RenderingRegressionRunRequest> CreatePerformance()
        {
            var requests = new List<RenderingRegressionRunRequest>();
            foreach (int count in PerformanceInstanceCounts)
            {
                AddRendererPair(requests, "ECS-001", "P-STD",
                    RenderingRegressionExecutionPath.EcsOmniBrg, count);
                AddRendererPair(requests, "VFX-011", "P-STD",
                    RenderingRegressionExecutionPath.EcsVfxHybrid, count);
            }
            return requests;
        }

        private static void AddRendererPair(
            List<RenderingRegressionRunRequest> requests,
            string caseId,
            string presetId,
            RenderingRegressionExecutionPath executionPath,
            int instanceCount = 1)
        {
            foreach (RenderingRegressionRenderingMode mode in RendererModes())
            {
                Add(requests, caseId, presetId, mode, executionPath, instanceCount);
            }
        }

        private static RenderingRegressionExecutionPath ExecutionPathFor(
            RenderingRegressionCase regressionCase)
        {
            if (regressionCase.family == "VFX")
                return RenderingRegressionExecutionPath.VfxMonoBehaviour;
            if (regressionCase.id == "ECS-001")
                return RenderingRegressionExecutionPath.EcsOmniBrg;
            if (regressionCase.id == "ECS-002")
                return RenderingRegressionExecutionPath.EcsVfxHybrid;
            return RenderingRegressionExecutionPath.GameObjectMonoBehaviour;
        }

        private static IEnumerable<RenderingRegressionRenderingMode> RendererModes()
        {
            yield return RenderingRegressionRenderingMode.Forward;
            yield return RenderingRegressionRenderingMode.ForwardPlus;
        }

        private static void Add(
            List<RenderingRegressionRunRequest> requests,
            string caseId,
            string presetId,
            RenderingRegressionRenderingMode rendererMode,
            RenderingRegressionExecutionPath executionPath,
            int instanceCount = 1)
        {
            requests.Add(new RenderingRegressionRunRequest
            {
                caseId = caseId,
                presetId = presetId,
                rendererMode = rendererMode,
                executionPath = executionPath,
                instanceCount = instanceCount,
            });
        }
    }
}
