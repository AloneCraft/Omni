using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 保存済みSceneのLogicalTransformが、現行の固定小数点raw limb契約だけを
    /// 使っていることを検査するEditMode回帰テストです。
    /// </summary>
    public sealed class LogicalTransformSceneSerializationTests
    {
        private const string LogicalTransformAssetPath =
            "Assets/Omni/Runtime/LogicalTransform.cs";
        private const int HexCharactersPerLimb = 16;
        private const int ExpectedSceneCount = 7;
        // ScaleProbeから廃止済みの完全一致旧比較プローブ 5件を削除した後の固定契約です。
        private const int ExpectedComponentCount = 1357;
        private const int ExpectedRawLimbCount = 13570;
        private const string ExpectedRawLimbSnapshotSha256 =
            "0127d3e3f0bc8f16eec1b9857bea2b1ba1e7a43a888f0493a168b2882b46c5fe";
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
        /// </summary>
        [Test]
        public void AllScenes_LogicalTransformUsesCurrentRawLimbContract()
        {
            string scriptGuid = AssetDatabase.AssetPathToGUID(LogicalTransformAssetPath);
            Assert.That(scriptGuid, Is.Not.Empty, "LogicalTransformのGUIDを解決できません。");

            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty, "プロジェクトルートを解決できません。");

            string scenesRoot = Path.Combine(projectRoot, "Assets", "Scenes");
            string[] scenePaths = Directory.GetFiles(
                scenesRoot,
                "*.unity",
                SearchOption.AllDirectories);
            Assert.That(scenePaths.Length, Is.GreaterThan(0), "検査対象Sceneがありません。");
            Array.Sort(scenePaths, StringComparer.Ordinal);

            var failures = new List<string>();
            var rawSnapshot = new StringBuilder();
            int sceneCount = 0;
            int componentCount = 0;
            int rawLimbCount = 0;
            int rawLength = LogicalPrecision.LimbCount * HexCharactersPerLimb;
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

                    componentCount++;
                    sceneComponentCount++;
                    rawLimbCount += VerifyCurrentRawFields(
                        scenePath, relativeScenePath, component, rawLength, failures, rawSnapshot);
                    VerifyRetiredFieldsAreAbsent(scenePath, component, failures);
                }

                if (sceneComponentCount > 0)
                {
                    sceneCount++;
                }
            }

            Assert.That(sceneCount, Is.EqualTo(ExpectedSceneCount),
                "LogicalTransformを持つScene数が移行時点の7から変わっています。");
            Assert.That(componentCount, Is.EqualTo(ExpectedComponentCount),
                "LogicalTransformの総数が完全一致旧比較プローブ 5件削除後の1,357から変わっています。");
            Assert.That(rawLimbCount, Is.EqualTo(ExpectedRawLimbCount),
                "現行raw limbの総数が完全一致旧比較プローブ 5件削除後の13,570から変わっています。");
            Assert.That(
                ComputeSha256(rawSnapshot.ToString()),
                Is.EqualTo(ExpectedRawLimbSnapshotSha256),
                "LogicalTransformのraw limb値が移行後に変化しています。");
            Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
        }

        /// <summary>
        /// LogicalTransformのソースに、保存互換属性または廃止済み字段が戻っていないことを確認します。
        /// </summary>
        [Test]
        public void Source_HasNoRetiredSerializationCompatibility()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty, "プロジェクトルートを解決できません。");

            string sourcePath = Path.Combine(projectRoot, LogicalTransformAssetPath);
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
            string scenePath,
            string relativeScenePath,
            string component,
            int rawLength,
            List<string> failures,
            StringBuilder rawSnapshot)
        {
            Match componentId = Regex.Match(component, @"(?m)^--- !u!114 &(?<id>\d+)");
            rawSnapshot.Append(relativeScenePath).Append('|').Append(componentId.Groups["id"].Value);
            int rawLimbCount = 0;
            foreach (string field in CurrentRawFields)
            {
                Match rawMatch = Regex.Match(
                    component,
                    @"(?m)^  " + Regex.Escape(field) + @": (?<raw>[0-9a-fA-F]+)$");
                if (!rawMatch.Success)
                {
                    failures.Add($"{scenePath}: {field} が16進raw limbとして保存されていません。");
                    rawSnapshot.Append('|').Append(field).Append("=<missing>");
                    continue;
                }

                rawLimbCount++;
                rawSnapshot.Append('|').Append(field).Append('=')
                    .Append(rawMatch.Groups["raw"].Value.ToLowerInvariant());
                int actualLength = rawMatch.Groups["raw"].Value.Length;
                if (actualLength != rawLength)
                {
                    failures.Add(
                        $"{scenePath}: {field} のraw長が{actualLength}です。期待値は{rawLength}です。");
                }
            }

            rawSnapshot.Append('\n');
            return rawLimbCount;
        }

        private static string ComputeSha256(string value)
        {
            using SHA256 sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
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