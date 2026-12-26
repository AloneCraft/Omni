using Omni.Editor.Manager.Tests;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalTransformSceneSerializationTests")]
    /// <summary>
    /// 保存済みSceneのLogicalTransformが、現行の固定小数点raw limb契約だけを
    /// 使っていることを検査するEditMode回帰テストです。
    /// </summary>
    public sealed class TransformSceneSerializationTests
    {
        private const string TransformAssetPath =
            "Assets/Omni/Core/Runtime/Logical/Transform.cs";
        private const int HexCharactersPerLimb = 16;
        private const string RetiredMarker = "E" + "xact";

        private static readonly string[] CurrentRawFields =
        {
            "m_PositionX",
            "m_PositionY",
            "m_PositionZ",
            "m_RotationX",
            "m_RotationY",
            "m_RotationZ",
            "m_RotationW",
            "m_ScaleX",
            "m_ScaleY",
            "m_ScaleZ",
        };

        private static readonly string[] RetiredSerializedFields =
        {
            "m_Has" + RetiredMarker + "Data",
            "m_" + RetiredMarker + "PositionX",
            "m_" + RetiredMarker + "PositionY",
            "m_" + RetiredMarker + "PositionZ",
            "m_" + RetiredMarker + "RotationX",
            "m_" + RetiredMarker + "RotationY",
            "m_" + RetiredMarker + "RotationZ",
            "m_" + RetiredMarker + "RotationW",
            "m_" + RetiredMarker + "UniformScale",
            "m_" + RetiredMarker + "ScaleX",
            "m_" + RetiredMarker + "ScaleY",
            "m_" + RetiredMarker + "ScaleZ",
            "m_Logical" + "LocalPositionX",
            "m_Logical" + "LocalPositionY",
            "m_Logical" + "LocalPositionZ",
            "m_Logical" + "LocalRotationX",
            "m_Logical" + "LocalRotationY",
            "m_Logical" + "LocalRotationZ",
            "m_Logical" + "LocalRotationW",
            "m_UniformScale",
            "m_FixedPositionX",
            "m_FixedPositionY",
            "m_FixedPositionZ",
            "m_FixedRotationX",
            "m_FixedRotationY",
            "m_FixedRotationZ",
            "m_FixedRotationW",
            "m_FixedScale",
            "m_LargePositionX",
            "m_LargePositionY",
            "m_LargePositionZ",
            "m_LargeRotationX",
            "m_LargeRotationY",
            "m_LargeRotationZ",
            "m_LargeRotationW",
            "m_LargeScale",
            "m_HasFixed256Data",
            "m_HasLargeData",
            "m_SerializedSchemaVersion",
            "m_SerializedTotalBits",
            "m_SerializedFractionalBits",
        };

        /// <summary>
        /// 全SceneのLogicalTransformが、10本の現行raw limbだけを所定長で保存し、
        /// 廃止済みの移行字段を残さないことを確認します。
        /// 位置と拡大率は<see cref="Omni.Logical.Precision.LimbCount"/>本（Q95.96の3 limb）、回転は
        /// <see cref="Omni.Logical.IntRaw128.LimbCount"/>本（Q1.126の2 limb）です。Unity 6.6はulong配列の16進の末尾に
        /// 要素の型の印<c>q</c>を付けて保存するので、それを受け付けます（受け付けなかったため、Q95.96化の前から失敗していた）。
        /// </summary>
        [Test]
        public void AllScenes_TransformUsesCurrentRawLimbContract()
        {
            string scriptGuid = AssetDatabase.AssetPathToGUID(TransformAssetPath);
            Assert.That(scriptGuid, Is.Not.Empty, "LogicalTransformのGUIDを解決できません。");

            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty, "プロジェクトルートを解決できません。");

            string[] sceneRoots =
            {
                Path.Combine(projectRoot, "Assets", "Omni", "Demos"),
                Path.Combine(projectRoot, "Assets", "Developer", "Verification"),
                Path.Combine(projectRoot, "Assets", "Omni", "Development", "Scenes"),
            };
            string[] scenePaths = sceneRoots
                .Where(Directory.Exists)
                .SelectMany(root => Directory.GetFiles(
                    root,
                    "*.unity",
                    SearchOption.AllDirectories))
                .ToArray();
            Assert.That(scenePaths.Length, Is.GreaterThan(0), "検査対象Sceneがありません。");
            Array.Sort(scenePaths, StringComparer.Ordinal);

            var failures = new List<string>();
            int sceneCount = 0;
            int componentCount = 0;
            int rawLimbCount = 0;
            int scalarRawLength = Omni.Logical.Precision.LimbCount * HexCharactersPerLimb;
            int rotationRawLength = Omni.Logical.IntRaw128.LimbCount * HexCharactersPerLimb;
            string scriptMarker = "guid: " + scriptGuid + ", type: 3";

            foreach (string scenePath in scenePaths)
            {
                string yaml = File.ReadAllText(scenePath);
                int sceneComponentCount = 0;
                string relativeScenePath = Path.GetRelativePath(projectRoot, scenePath)
                    .Replace('\\', '/');
                foreach (Match componentMatch in Regex.Matches(
                             yaml,
                             @"(?ms)^--- !u!114 &.*?(?=^--- |\z)"))
                {
                    string component = componentMatch.Value;
                    if (!component.Contains(scriptMarker, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // Prefab の部品への参照だけの項目（stripped）です。値は Prefab の側にあります。
                    if (Regex.IsMatch(component, @"\A--- !u!114 &\d+ stripped"))
                    {
                        continue;
                    }

                    componentCount++;
                    sceneComponentCount++;
                    rawLimbCount += VerifyCurrentRawFields(
                        relativeScenePath, component, scalarRawLength, rotationRawLength, failures);
                    VerifyRetiredFieldsAreAbsent(scenePath, component, failures);
                }

                if (sceneComponentCount > 0)
                {
                    sceneCount++;
                }
            }

            Assert.That(sceneCount, Is.GreaterThan(0),
                "LogicalTransformを持つSceneが見つかりません。");
            Assert.That(componentCount, Is.GreaterThan(0),
                "LogicalTransformがSceneからすべて失われています。");
            Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
            Assert.That(
                rawLimbCount,
                Is.EqualTo(componentCount * CurrentRawFields.Length),
                "各LogicalTransformは現行raw limbをちょうど10本ずつ保存する必要があります。");
        }

        /// <summary>
        /// LogicalTransformのソースに、保存互換属性または廃止済み字段が戻っていないことを確認します。
        /// </summary>
        [Test]
        public void Source_HasNoRetiredSerializationCompatibility()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty, "プロジェクトルートを解決できません。");

            string sourcePath = Path.Combine(projectRoot, TransformAssetPath);
            string source = File.ReadAllText(sourcePath);
            string compatibilityAttribute = "Formerly" + "SerializedAs";

            Assert.That(source.Contains(compatibilityAttribute, StringComparison.Ordinal), Is.False,
                "LogicalTransformに保存互換属性を残してはいけません。");
            foreach (string field in RetiredSerializedFields)
            {
                Assert.That(source.Contains(field, StringComparison.Ordinal), Is.False,
                    $"LogicalTransformに廃止済み字段が残っています: {field}");
            }
        }

        private static int VerifyCurrentRawFields(
            string relativeScenePath,
            string component,
            int scalarRawLength,
            int rotationRawLength,
            List<string> failures)
        {
            Match componentId = Regex.Match(component, @"(?m)^--- !u!114 &(?<id>\d+)");
            string componentLabel = relativeScenePath + "#" + componentId.Groups["id"].Value;
            int rawLimbCount = 0;
            foreach (string field in CurrentRawFields)
            {
                MatchCollection rawMatches = Regex.Matches(
                    component,
                    @"(?m)^  " + Regex.Escape(field) + @": (?<raw>[0-9a-fA-F]+)q?$");
                if (rawMatches.Count != 1)
                {
                    failures.Add(
                        $"{componentLabel}: {field} の保存数が{rawMatches.Count}です。期待値は1です。");
                    continue;
                }

                rawLimbCount++;
                Match rawMatch = rawMatches[0];
                int actualLength = rawMatch.Groups["raw"].Value.Length;
                int rawLength = field.StartsWith("m_Rotation", StringComparison.Ordinal)
                    ? rotationRawLength
                    : scalarRawLength;
                if (actualLength != rawLength)
                {
                    failures.Add(
                        $"{componentLabel}: {field} のraw長が{actualLength}です。期待値は{rawLength}です。");
                }
            }

            return rawLimbCount;
        }

        private static void VerifyRetiredFieldsAreAbsent(
            string scenePath,
            string component,
            List<string> failures)
        {
            foreach (string field in RetiredSerializedFields)
            {
                if (Regex.IsMatch(component, @"(?m)^  " + Regex.Escape(field) + @":"))
                {
                    failures.Add($"{scenePath}: 廃止済み字段が残っています: {field}");
                }
            }
        }
    }
}
