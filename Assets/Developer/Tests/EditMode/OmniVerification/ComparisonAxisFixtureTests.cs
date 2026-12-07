using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Verification.Editor;
using Omni.Verification.Editor.AxisTests;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Verification.Tests
{
    public sealed class ComparisonAxisFixtureTests
    {
        [UnityTest]
        public IEnumerator ApvComparisonMatchesColorsAndPreservesDirtyScene()
        {
            Scene original = SceneManager.GetActiveScene();
            const string witnessPath = "Assets/Developer/Verification/Core/Examples/Distance_FarSurfaceSeparation.unity";
            Assert.That(SceneManager.GetSceneByPath(witnessPath).isLoaded, Is.False,
                "The test requires a comparison scene it can close without affecting the user's edits.");
            Scene dirty = EditorSceneManager.OpenScene(witnessPath, OpenSceneMode.Additive);
            try
            {
                Assert.That(SceneManager.SetActiveScene(dirty), Is.True);
                var witness = new GameObject("Unsaved APV comparison witness");
                SceneManager.MoveGameObjectToScene(witness, dirty);
                witness.transform.position = new Vector3(7, 8, 9);
                EditorSceneManager.MarkSceneDirty(dirty);
                string report = null;
                Exception error = null;
                ComparisonAxisAuthoring.RunApv(path => report = path, failure => error = failure);
                double deadline = UnityEditor.EditorApplication.timeSinceStartup + 60;
                while (report == null && error == null && UnityEditor.EditorApplication.timeSinceStartup < deadline)
                    yield return null;
                Assert.That(error, Is.Null);
                Assert.That(report, Is.Not.Null);
                TestContext.WriteLine(report);
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(dirty));
                Assert.That(dirty.isDirty, Is.True);
                Assert.That(witness.scene, Is.EqualTo(dirty));
                Assert.That(witness.transform.position, Is.EqualTo(new Vector3(7, 8, 9)));
                Assert.That(ComparisonAxisAuthoring.ReadOutcome(report), Is.EqualTo(OmniObservationOutcome.Passed));
            }
            finally
            {
                if (original.IsValid() && original.isLoaded) SceneManager.SetActiveScene(original);
                if (dirty.IsValid() && dirty.isLoaded) EditorSceneManager.CloseScene(dirty, true);
            }
        }

        [TestCase("Completed", "Passed,Passed", OmniObservationOutcome.Passed)]
        [TestCase("Completed", "Passed,Failed", OmniObservationOutcome.Failed)]
        [TestCase("Interrupted", "Error,NotRun", OmniObservationOutcome.Failed)]
        [TestCase("Completed", "Passed,Unavailable", OmniObservationOutcome.Unavailable)]
        [TestCase("Cancelled", "Passed,NotRun", OmniObservationOutcome.Unavailable)]
        [TestCase("Completed", "", OmniObservationOutcome.Unavailable)]
        public void SavedRunOutcomeReflectsEveryCase(string status, string outcomes, OmniObservationOutcome expected)
        {
            string path = Path.Combine("Temp", "OmniComparisonOutcome-" + Guid.NewGuid().ToString("N") + ".json");
            string cases = string.Join(",", outcomes.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(outcome => "{\"Outcome\":\"" + outcome + "\"}"));
            File.WriteAllText(path, "{\"SchemaVersion\":1,\"Status\":\"" + status + "\",\"Results\":[" + cases + "]}");
            try
            {
                Assert.That(ComparisonAxisAuthoring.ReadOutcome(path), Is.EqualTo(expected));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void CreateLogicalWithMissingParentReturnsAnErrorBeforeAttaching()
        {
            var parent = new GameObject("Missing Logical parent");
            try
            {
                var error = Assert.Throws<InvalidOperationException>(() =>
                    LongTriangleDepthVerificationSceneBuilder.CreateLogical(parent.transform, "Test Viewpoint"));
                StringAssert.Contains(parent.name, error.Message);
                Assert.That(parent.transform.childCount, Is.Zero);
                Assert.That(parent.TryGetComponent<Omni.Logical.Transform>(out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }
    }
}
