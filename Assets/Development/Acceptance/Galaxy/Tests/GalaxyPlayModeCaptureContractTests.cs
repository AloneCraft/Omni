using System;
using System.IO;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Galaxy.Editor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Galaxy.Tests
{
    /// <summary>
    /// GalaxyのPlay撮影がAuthoring Sceneを保存せず、Show適用をPlay Sceneだけへ
    /// 限定する回帰契約を検証します。
    /// </summary>
    public sealed class GalaxyPlayModeCaptureContractTests
    {
        /// <summary>Edit ModeのガードではShow変更処理を一度も実行しません。</summary>
        [Test]
        public void ApplyShowForCaptureIfPlaying_EditMode_DoesNotInvokeMutation()
        {
            int invocationCount = 0;

            bool applied = GalaxyPlayModeCapture.ApplyShowForCaptureIfPlaying(
                false,
                () => invocationCount++);

            Assert.That(applied, Is.False);
            Assert.That(invocationCount, Is.Zero);
        }

        /// <summary>Play ModeのガードではShow変更処理をちょうど一度実行します。</summary>
        [Test]
        public void ApplyShowForCaptureIfPlaying_PlayMode_InvokesExactlyOnce()
        {
            int invocationCount = 0;

            bool applied = GalaxyPlayModeCapture.ApplyShowForCaptureIfPlaying(
                true,
                () => invocationCount++);

            Assert.That(applied, Is.True);
            Assert.That(invocationCount, Is.EqualTo(1));
        }

        /// <summary>Play Modeで空のShow変更処理を受理しません。</summary>
        [Test]
        public void ApplyShowForCaptureIfPlaying_PlayModeNullAction_Throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => GalaxyPlayModeCapture.ApplyShowForCaptureIfPlaying(true, null));
        }

        /// <summary>Domain Reloadを跨ぐScene構成JSONが全要素を失わず往復します。</summary>
        [Test]
        public void SceneSetupSerialization_MultipleScenes_RoundTrips()
        {
            var expected = new[]
            {
                new SceneSetup
                {
                    path = "Assets/Development/Acceptance/Galaxy/Galaxy.unity",
                    isLoaded = true,
                    isActive = true,
                },
                new SceneSetup
                {
                    path = "Assets/Development/ReferenceScenes/Garden/GardenScene.unity",
                    isLoaded = false,
                    isActive = false,
                },
            };

            string json = GalaxyPlayModeCapture.SerializeSceneSetup(expected);
            SceneSetup[] actual = GalaxyPlayModeCapture.DeserializeSceneSetup(json);

            Assert.That(actual, Has.Length.EqualTo(expected.Length));
            for (int index = 0; index < expected.Length; index++)
            {
                Assert.That(actual[index].path, Is.EqualTo(expected[index].path));
                Assert.That(actual[index].isLoaded, Is.EqualTo(expected[index].isLoaded));
                Assert.That(actual[index].isActive, Is.EqualTo(expected[index].isActive));
            }
        }

        /// <summary>
        /// 撮影基盤へAuthoring Sceneの保存処理が再導入されないことをソース契約でも固定します。
        /// </summary>
        [Test]
        public void CaptureSource_DoesNotPersistAuthoringScene()
        {
            string path = Path.Combine(
                Application.dataPath,
                "Scenes",
                "Galaxy",
                "Editor",
                "GalaxyPlayModeCapture.cs");
            string source = File.ReadAllText(path);

            StringAssert.DoesNotContain("EditorSceneManager.SaveScene", source);
            StringAssert.DoesNotContain("EditorSceneManager.MarkSceneDirty", source);
        }

        /// <summary>
        /// 3 Shotなら各開始・中央・終了直前に加え、Shot間の遷移境界2点を明示的に
        /// 保持します。境界と次Shot開始は同時刻でも別の契約証拠なので重複を残します。
        /// </summary>
        [Test]
        public void DefaultSamplePlan_ThreeShots_IncludesEveryRequiredBoundary()
        {
            var show = ScriptableObject.CreateInstance<Omni.Galaxy.GalaxyShowDefinition>();
            try
            {
                show.Configure("Capture plan", new[]
                {
                    new GalaxyShot { DurationSeconds = 4.0 },
                    new GalaxyShot { DurationSeconds = 2.0 },
                    new GalaxyShot { DurationSeconds = 1.0 },
                });

                List<double> times = GalaxyCaptureSamplePlan.BuildDefaultTimes(show);

                Assert.That(times, Has.Count.EqualTo(11));
                Assert.That(times[0], Is.EqualTo(0.0).Within(1.0e-9));
                Assert.That(times[1], Is.EqualTo(2.0).Within(1.0e-9));
                Assert.That(times[2], Is.LessThan(4.0).And.GreaterThan(3.9));
                Assert.That(times[3], Is.EqualTo(4.0).Within(1.0e-9));
                Assert.That(times[4], Is.EqualTo(4.0).Within(1.0e-9));
                Assert.That(times[5], Is.EqualTo(5.0).Within(1.0e-9));
                Assert.That(times[6], Is.LessThan(6.0).And.GreaterThan(5.9));
                Assert.That(times[7], Is.EqualTo(6.0).Within(1.0e-9));
                Assert.That(times[8], Is.EqualTo(6.0).Within(1.0e-9));
                Assert.That(times[9], Is.EqualTo(6.5).Within(1.0e-9));
                Assert.That(times[10], Is.LessThan(7.0).And.GreaterThan(6.9));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(show);
            }
        }

        /// <summary>Edit/Playが同じ時刻計画を使い、同時刻サンプルも連番で上書きしません。</summary>
        [Test]
        public void CaptureSources_UseSharedPlanAndIndexQualifiedFileNames()
        {
            string editorFolder = Path.Combine(
                Application.dataPath,
                "Scenes",
                "Galaxy",
                "Editor");
            string still = File.ReadAllText(Path.Combine(
                editorFolder,
                "GalaxyStillCapture.cs"));
            string play = File.ReadAllText(Path.Combine(
                editorFolder,
                "GalaxyPlayModeCapture.cs"));

            StringAssert.Contains("GalaxyCaptureSamplePlan.BuildDefaultTimes(show)", still);
            StringAssert.Contains("GalaxyCaptureSamplePlan.BuildDefaultTimes(show)", play);
            StringAssert.Contains("{i:000}", still);
            StringAssert.Contains("{index:000}", play);
        }

        /// <summary>
        /// 星空や背景だけの画像を合格させず、各Edit/Play sampleで対象GPU ID maskと
        /// 実Caption状態を必須証拠にします。
        /// </summary>
        [Test]
        public void CaptureSources_RequireTargetIdMaskAndActualCaptionEvidence()
        {
            string editorFolder = Path.Combine(
                Application.dataPath,
                "Scenes",
                "Galaxy",
                "Editor");
            string still = File.ReadAllText(Path.Combine(
                editorFolder,
                "GalaxyStillCapture.cs"));
            string play = File.ReadAllText(Path.Combine(
                editorFolder,
                "GalaxyPlayModeCapture.cs"));
            string evidence = File.ReadAllText(Path.Combine(
                editorFolder,
                "GalaxyCaptureGpuEvidence.cs"));

            foreach (string source in new[] { still, play })
            {
                StringAssert.Contains("GalaxyCaptureGpuEvidence.TryCaptureTargetMask", source);
                StringAssert.Contains("targetPixels=", source);
                StringAssert.Contains("targetMask=", source);
                StringAssert.Contains("captionMain=", source);
                StringAssert.Contains("captionSub=", source);
            }
            StringAssert.Contains("TryGetPresentationForDiagnostics", evidence);
        }

        /// <summary>
        /// Play中はDirector.Updateが時刻を進めるため、settle待ちの直後に指定時刻を
        /// 再評価してからGPU/Caption証拠を取らなければShot境界を跨いでしまいます。
        /// </summary>
        [Test]
        public void PlayCapture_ReevaluatesExactSampleAfterSettleBeforeEvidence()
        {
            string play = File.ReadAllText(Path.Combine(
                Application.dataPath,
                "Scenes",
                "Galaxy",
                "Editor",
                "GalaxyPlayModeCapture.cs"));

            int settleGate = play.IndexOf(
                "if(settle<SettleFrames)",
                StringComparison.Ordinal);
            int exactReevaluation = play.IndexOf(
                "director.SeekAndEvaluateForCapture(times[index]);",
                settleGate + 1,
                StringComparison.Ordinal);
            int evidenceCapture = play.IndexOf(
                "GalaxyCaptureGpuEvidence.TryCaptureTargetMask",
                exactReevaluation + 1,
                StringComparison.Ordinal);
            int gpuSynchronization = play.IndexOf(
                "SynchronizeCameraForEvidence(camera);",
                exactReevaluation + 1,
                StringComparison.Ordinal);

            Assert.That(settleGate, Is.GreaterThanOrEqualTo(0));
            Assert.That(exactReevaluation, Is.GreaterThan(settleGate),
                "settle中に進んだPlay時刻を撮影時刻へ戻していません。");
            Assert.That(gpuSynchronization, Is.GreaterThan(exactReevaluation),
                "時刻再固定後にGame CameraのGPU状態を同期していません。");
            Assert.That(evidenceCapture, Is.GreaterThan(exactReevaluation),
                "時刻再固定より前のGPU状態を証拠にしてはいけません。");
            Assert.That(evidenceCapture, Is.GreaterThan(gpuSynchronization),
                "Radial/BRGのGPU同期より前のID maskを証拠にしてはいけません。");
            Assert.That(
                Regex.Matches(
                    play,
                    "GalaxyStillCapture\\.RenderThroughPipeline\\(camera,syncTarget\\);").Count,
                Is.EqualTo(2),
                "Camera基準更新と確定描画の2回を維持してください。");
        }
    }
}
