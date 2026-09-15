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
            foreach (RenderingRegressionRenderingMode mode in RendererModes())
            {
                Add(requests, "DEP-001", "P-STD", mode,
                    RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
                Add(requests, "SCL-001", "P-NANO", mode,
                    RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
                Add(requests, "SCL-001", "P-MAX", mode,
                    RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
                foreach (string id in new[] { "VFX-001", "VFX-002", "VFX-003", "VFX-004", "VFX-012" })
                {
                    Add(requests, id, "P-STD", mode,
                        RenderingRegressionExecutionPath.VfxMonoBehaviour);
                }
                Add(requests, "ECS-001", "P-STD", mode,
                    RenderingRegressionExecutionPath.EcsOmniBrg);
                Add(requests, "ECS-002", "P-STD", mode,
                    RenderingRegressionExecutionPath.EcsVfxHybrid);
            }
            return requests;
        }

        private static IReadOnlyList<RenderingRegressionRunRequest> CreateCaseSuite(
            RenderingRegressionSuite suite)
        {
            var requests = new List<RenderingRegressionRunRequest>();
            foreach (RenderingRegressionCase regressionCase in
                     RenderingRegressionDefaults.CreateCases().Where(item =>
                         (item.suites & suite) != 0))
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
            foreach (RenderingRegressionRenderingMode mode in RendererModes())
            {
                Add(requests, "ECS-001", "P-STD", mode,
                    RenderingRegressionExecutionPath.EcsOmniBrg, count);
                Add(requests, "VFX-011", "P-STD", mode,
                    RenderingRegressionExecutionPath.EcsVfxHybrid, count);
            }
            return requests;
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
