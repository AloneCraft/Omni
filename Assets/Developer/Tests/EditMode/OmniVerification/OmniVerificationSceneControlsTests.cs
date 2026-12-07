using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Functions検証Scene共通の操作（Radial／標準の切替、往復）と、全Sceneへの配置を固定します。
    /// Play中のUI操作そのものは実入力の受入で確認し、ここではEdit Modeで観測できる契約だけを見ます。
    /// </summary>
    public sealed class OmniVerificationSceneControlsTests
    {
        [Test]
        public void Install_WiresSameCameraRadialAndIsIdempotent()
        {
            var owner = new GameObject("Verification controls camera");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                RadialCamera radial = owner.AddComponent<RadialCamera>();
                OmniVerificationSceneControls first = OmniVerificationSceneControlsEditorUtility.Install(camera);
                OmniVerificationSceneControls second = OmniVerificationSceneControlsEditorUtility.Install(camera);

                Assert.That(second, Is.SameAs(first));
                Assert.That(owner.GetComponents<OmniVerificationSceneControls>(), Has.Length.EqualTo(1));
                Assert.That(owner.GetComponents<OmniVerificationFlyCamera>(), Has.Length.EqualTo(1));
                Assert.That(first.RadialCamera, Is.SameAs(radial));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        /// <summary>見出しと説明は、表示言語に合わせて日本語・英語を出し、英語が空なら日本語を出す。</summary>
        /// <summary>
        /// 上端に置く見出しは列の上端の中央に出て、長い説明は既定では出さない(説明の文字が検証の絵を隠さない)。
        /// 「説明を出す」にしたときだけ、説明を列の下端に出す。
        /// </summary>
        [Test]
        public void TopPlacedLabelsStayAtTheTopEdgeAndDetailsAreHiddenByDefault()
        {
            var owner = new GameObject("Label Placement Test Camera");
            var anchor = new GameObject("Label Placement Test Anchor");
            bool shown = OmniVerificationUiVisibility.DetailsShown;
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.enabled = false;
                camera.rect = new Rect(0.5f, 0f, 0.5f, 1f);
                var label = new OmniVerificationSceneControls.ColumnLabel("見出し", "Title", anchor.transform, "説明", "Detail")
                    { camera = camera, placement = OmniVerificationSceneControls.PlacementColumnTop };
                OmniVerificationUiVisibility.SetDetailsShown(false);

                Assert.That(OmniVerificationSceneControls.TryColumnLabelGuiPoint(camera, label, out Vector2 point, out bool topAligned), Is.True);
                Assert.That(topAligned, Is.True);
                Assert.That(point.x, Is.EqualTo(camera.pixelRect.center.x).Within(0.01f));
                Assert.That(point.y, Is.EqualTo(Screen.height - camera.pixelRect.yMax + 4f).Within(0.01f), "the title sits at the top edge of the column");
                Assert.That(OmniVerificationSceneControls.ColumnLabelDisplayText(label), Is.EqualTo(OmniVerificationSceneControls.ColumnLabelTitle(label)));
                Assert.That(OmniVerificationSceneControls.TryColumnDetailGuiPoint(camera, label, out _), Is.False, "details are hidden by default");

                OmniVerificationUiVisibility.SetDetailsShown(true);
                Assert.That(OmniVerificationSceneControls.TryColumnDetailGuiPoint(camera, label, out Vector2 detail), Is.True);
                Assert.That(detail.y, Is.EqualTo(Screen.height - camera.pixelRect.yMin - 4f).Within(0.01f), "details go to the bottom edge");
            }
            finally
            {
                OmniVerificationUiVisibility.SetDetailsShown(shown);
                UnityEngine.Object.DestroyImmediate(owner);
                UnityEngine.Object.DestroyImmediate(anchor);
            }
        }

        [Test]
        public void ColumnLabelTextFollowsLanguage()
        {
            var label = new OmniVerificationSceneControls.ColumnLabel("現方式 1 km", "Current 1 km", null, "板が手前", "Plate in front");
            var japaneseOnly = new OmniVerificationSceneControls.ColumnLabel("近い群", null);
            try
            {
                OmniVerificationUiText.SetJapaneseForTests(true);
                Assert.That(OmniVerificationSceneControls.ColumnLabelText(label), Is.EqualTo("現方式 1 km\n板が手前"));
                Assert.That(OmniVerificationSceneControls.ColumnLabelText(japaneseOnly), Is.EqualTo("近い群"));
                OmniVerificationUiText.SetJapaneseForTests(false);
                Assert.That(OmniVerificationSceneControls.ColumnLabelText(label), Is.EqualTo("Current 1 km\nPlate in front"));
                Assert.That(OmniVerificationSceneControls.ColumnLabelText(japaneseOnly), Is.EqualTo("近い群"));
            }
            finally
            {
                OmniVerificationUiText.SetJapaneseForTests(null);
            }
        }

        [Test]
        public void ConfigureLabels()
        {
            var cameraObject = new GameObject("Labels Camera", typeof(Camera));
            var anchorObject = new GameObject("Labels Anchor");
            try
            {
                anchorObject.transform.position = new Vector3(1f, 2f, 3f);
                OmniVerificationSceneControls controls =
                    OmniVerificationSceneControls.Install(cameraObject.GetComponent<Camera>(), null, null);
                {
                    // 既定では説明文も列見出しも無い
                    Assert.That(controls.Description, Is.Empty);
                    Assert.That(controls.ColumnLabels, Is.Empty);
                }
                {
                    // 説明文と列見出しを保持し、見出しは基準の物体の上に置く
                    controls.ConfigureLabels("Lit", new[]
                    {
                        new OmniVerificationSceneControls.ColumnLabel("URP", anchorObject.transform),
                    });
                    Assert.That(controls.Description, Is.EqualTo("Lit"));
                    Assert.That(controls.ColumnLabels.Count, Is.EqualTo(1));
                    Assert.That(OmniVerificationSceneControls.ColumnLabelPosition(controls.ColumnLabels[0]),
                        Is.EqualTo(new Vector3(1f, 2f + OmniVerificationSceneControls.ColumnLabelHeight, 3f)));
                }
                {
                    // nullは空として扱う
                    controls.ConfigureLabels(null, null);
                    Assert.That(controls.Description, Is.Empty);
                    Assert.That(controls.ColumnLabels, Is.Empty);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(anchorObject);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void SetRadialEnabled()
        {
            {
                //RadialCameraがあれば、そのenabledだけを切り替えます
                var owner = new GameObject("Verification controls radial");
                try
                {
                    owner.AddComponent<Camera>();
                    RadialCamera radial = owner.AddComponent<RadialCamera>();
                    OmniVerificationSceneControls controls = owner.AddComponent<OmniVerificationSceneControls>();

                    Assert.That(controls.SetRadialEnabled(false), Is.True);
                    Assert.That(radial.enabled, Is.False);
                    Assert.That(controls.RadialEnabled, Is.False);
                    Assert.That(controls.SetRadialEnabled(true), Is.True);
                    Assert.That(radial.enabled, Is.True);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(owner);
                }
            }
            {
                //RadialCameraが無いSceneは標準描画だけで、切替は失敗として返します
                var owner = new GameObject("Verification controls standard only");
                try
                {
                    owner.AddComponent<Camera>();
                    OmniVerificationSceneControls controls = owner.AddComponent<OmniVerificationSceneControls>();

                    Assert.That(controls.SetRadialEnabled(true), Is.False);
                    Assert.That(controls.RadialEnabled, Is.False);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(owner);
                }
            }
        }

        [Test]
        public void SetMotionPlaying_EditModeNeverMovesTargets()
        {
            var owner = new GameObject("Verification controls motion camera");
            var target = new GameObject("Verification motion target");
            try
            {
                target.transform.position = new Vector3(1f, 2f, 3f);
                owner.AddComponent<Camera>();
                OmniVerificationMotion motion = owner.AddComponent<OmniVerificationMotion>();
                motion.Configure(new[] { target.transform }, 2f);
                OmniVerificationSceneControls controls = owner.AddComponent<OmniVerificationSceneControls>();
                controls.Configure(null, motion, null);

                Assert.That(motion.HasTargets, Is.True);
                Assert.That(controls.SetMotionPlaying(true), Is.False, "Edit ModeではSceneを動かしません。");
                Assert.That(motion.Playing, Is.False);
                Assert.That(target.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        /// <summary>
        /// 入口以外のFunctions検証Sceneはすべて、主Camera（自由飛行つき）にちょうど1つの共通操作を持ちます。
        /// Sceneを開かずにYAMLで数えるため、重いSceneも読み込みません。
        /// </summary>
        [Test]
        public void EveryFunctionsScene_HasExactlyOneMainCameraWithSceneControls()
        {
            string controlsGuid = FindScriptGuid(typeof(OmniVerificationSceneControls));
            string flyGuid = FindScriptGuid(typeof(OmniVerificationFlyCamera));
            var failures = new List<string>();
            foreach (FunctionsVerificationLauncher.Entry entry in FunctionsVerificationLauncherBuilder.CollectEntries())
            {
                SceneComponents scene = SceneComponents.Read(entry.ScenePath);
                string[] owners = scene.OwnersOfScript(controlsGuid).ToArray();
                if (owners.Length != 1)
                {
                    failures.Add($"{entry.ScenePath}: controls={owners.Length}");
                    continue;
                }

                if (!scene.HasCamera(owners[0]) || !scene.OwnersOfScript(flyGuid).Contains(owners[0]))
                {
                    failures.Add($"{entry.ScenePath}: controls are not on the fly camera");
                }
            }

            Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
        }

        private static string FindScriptGuid(Type type)
        {
            string[] guids = AssetDatabase.FindAssets(type.Name + " t:MonoScript")
                .Where(guid => AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid))?.GetClass() == type)
                .ToArray();
            Assert.That(guids, Has.Length.EqualTo(1), type.FullName);
            return guids[0];
        }

        private sealed class SceneComponents
        {
            private static readonly Regex s_Header = new Regex(@"^--- !u!(\d+) &(-?\d+)", RegexOptions.Multiline);
            private static readonly Regex s_GameObject = new Regex(@"m_GameObject: \{fileID: (-?\d+)\}");
            private static readonly Regex s_Script = new Regex(@"m_Script: \{fileID: -?\d+, guid: ([0-9a-f]{32})");
            private readonly List<(int ClassId, string GameObject, string ScriptGuid)> m_Components =
                new List<(int ClassId, string GameObject, string ScriptGuid)>();

            internal static SceneComponents Read(string scenePath)
            {
                var result = new SceneComponents();
                string text = File.ReadAllText(Path.GetFullPath(scenePath));
                MatchCollection headers = s_Header.Matches(text);
                for (int index = 0; index < headers.Count; index++)
                {
                    int start = headers[index].Index;
                    int end = index + 1 < headers.Count ? headers[index + 1].Index : text.Length;
                    string document = text.Substring(start, end - start);
                    Match owner = s_GameObject.Match(document);
                    if (!owner.Success)
                    {
                        continue;
                    }

                    Match script = s_Script.Match(document);
                    result.m_Components.Add((
                        int.Parse(headers[index].Groups[1].Value),
                        owner.Groups[1].Value,
                        script.Success ? script.Groups[1].Value : null));
                }

                return result;
            }

            internal IEnumerable<string> OwnersOfScript(string guid)
            {
                return this.m_Components.Where(item => item.ScriptGuid == guid).Select(item => item.GameObject);
            }

            internal bool HasCamera(string gameObject)
            {
                // Class ID 20 = Camera
                return this.m_Components.Any(item => item.ClassId == 20 && item.GameObject == gameObject);
            }
        }
    }
}
