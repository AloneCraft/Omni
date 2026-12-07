using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Asteria.Editor {
    /// <summary>Asteria の Street actor 永続設定のみを1回保存し、Scene の差分を監査します。</summary>
    internal static class AsteriaActorPersistence {
        private const string ScenePath = "Assets/Developer/Prototypes/Asteria/Asteria.unity";
        private const string ActorPath = "Assets/Developer/Prototypes/Asteria/Generated/StreetActors/AsteriaStreetActorAssets.asset";
        private const string SceneHash = "0C07DAF1287C6FBB9480988A8A1CCAD94EEFC201C88B94E41903D9D34A49981D";
        private const string AssetHash = "C1FF1A1FBFD7EBBEED99854548877618F712D8E40D17DC9B3AA4851C825C9410";
        private const string SceneGuid = "2e51748757e5697469575f4e7f37280e";
        private const string AssetsGuid = "2ca4dc551748de94482204a3fc99e9a2";
        private const string ScriptGuid = "d3f36ba2ba21e744d92de803ebb48e46";
        private static readonly string[] Keys = { "m_ActorAssets", "m_AndroidFacingCorrection", "m_MechFacingCorrection", "m_FacingValidated", "m_ActorsEnabled" };
        [Serializable] private sealed class Receipt {
            public string status = "Failed", reason, scenePath, beforeSha256, afterSha256, actorAssetSha256, sceneGuid, assetGuid, streetFileId, oldClassIdentifier, newClassIdentifier;
            public bool exactFiveFieldsOnly, sceneSaved, facingOnlyValidated, coreRgbAccepted;
            public string message = "Facing validation is visual direction only; Core/RGB acceptance remains open.";
        }
        [Serializable] private sealed class LogicalSnapshot { public string entityId, name, serialized; }
        private static string[] CaptureLogical(Scene scene) {
            var lines = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects()) foreach (Omni.Logical.Transform logical in root.GetComponentsInChildren<Omni.Logical.Transform>(true))
                lines.Add(JsonUtility.ToJson(new LogicalSnapshot { entityId = logical.GetEntityId().ToString(), name = logical.name, serialized = EditorJsonUtility.ToJson(logical) }));
            return lines.ToArray();
        }
        private static string Hash(byte[] bytes) { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }
        private static void Need(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        private static string GuidOf(UnityEngine.Object value) => value == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value));
        private static string RemoveOwnedFields(string text, long fileId, bool requireFields) {
            string marker = "--- !u!114 &" + fileId;
            int start = text.IndexOf(marker, StringComparison.Ordinal);
            Need(start >= 0 && text.IndexOf(marker, start + marker.Length, StringComparison.Ordinal) < 0, "Street YAML document ambiguous");
            int end = text.IndexOf("\n--- !u!", start, StringComparison.Ordinal);
            if (end < 0) end = text.Length; else end++;
            string doc = text.Substring(start, end - start);
            Need(doc.Contains("guid: " + ScriptGuid), "Street script GUID changed");
            var identifier = Regex.Match(doc, @"(?m)^  m_EditorClassIdentifier: ([^\r\n]*)");
            Need(identifier.Success, "Missing class identifier");
            string classId = identifier.Groups[1].Value;
            Need(classId == "Omni.Asteria.Runtime::Omni.Asteria.AsteriaStreetStrip" ||
                classId == "Omni.Asteria.Runtime::Omni.Asteria.AsteriaStreet", "Unexpected Street class identifier: " + classId);
            doc = doc.Remove(identifier.Index, identifier.Length).Insert(identifier.Index, "  m_EditorClassIdentifier: <verified-street-class>");
            foreach (string key in Keys) {
                string pattern = @"(?m)^  " + Regex.Escape(key) + @": [^\r\n]*(?:\r?\n|$)";
                int count = Regex.Matches(doc, pattern).Count;
                Need(requireFields ? count == 1 : count <= 1, "Unexpected field count: " + key);
                doc = Regex.Replace(doc, pattern, "");
            }
            return text.Substring(0, start) + doc + text.Substring(end);
        }
        /// <summary>EditMode の唯一の Asteria Scene へ、確認済み正面補正だけを保存します。</summary>
        internal static string Run() {
            Need(!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && !EditorApplication.isUpdating, "EditMode idle required");
            Need(string.Equals(Path.GetFullPath(Path.Combine(Application.dataPath, ".." )).TrimEnd('\\','/'), @"G:\Unity\6.6\Omni", StringComparison.OrdinalIgnoreCase), "G project required");
            Need(SceneManager.sceneCount == 1, "Exactly one loaded scene required");
            Scene scene = SceneManager.GetActiveScene();
            Need(scene.IsValid() && scene.isLoaded && scene.path == ScenePath && !scene.isDirty, "Asteria scene must be loaded and clean");
            Need(AssetDatabase.AssetPathToGUID(ScenePath) == SceneGuid && AssetDatabase.AssetPathToGUID(ActorPath) == AssetsGuid, "Asset GUID mismatch");
            byte[] original = File.ReadAllBytes(ScenePath);
            Need(Hash(original) == SceneHash, "Scene baseline SHA256 mismatch");
            Need(Hash(File.ReadAllBytes(ActorPath)) == AssetHash, "Actor asset baseline SHA256 mismatch");
            var assets = AssetDatabase.LoadAssetAtPath<AsteriaStreetActorAssets>(ActorPath);
            Need(assets != null && assets.android != null && assets.mech != null, "Actor SO invalid");
            Need(GuidOf(assets.android.preparedPrefab) == "3dfd336e35e6cdb4c981d6375d91808f" && GuidOf(assets.mech.preparedPrefab) == "2e9a476597902cf4d8901154ef90dcaf" &&
                GuidOf(assets.android.idle) == "bce831b0c4eec5f4b9a4a5a367aac75e" && GuidOf(assets.mech.walkInPlace) == "a10782f97dde1b64bb9c824b94b87d0b", "Prefab/clip GUID mismatch");
            var shaderSources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string path in AssetDatabase.GetDependencies(ActorPath, true))
                foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(path)) {
                    // Shader native compile state is not an authoring asset saved by SaveScene.
                    // Pin its source bytes; retain dirty rejection for all editable dependencies.
                    if (obj is Shader) {
                        if (File.Exists(path)) shaderSources[path] = Hash(File.ReadAllBytes(path));
                        continue;
                    }
                    Need(obj == null || !EditorUtility.IsDirty(obj), "Dirty dependency: " + path);
                }
            var streets = UnityEngine.Object.FindObjectsByType<AsteriaStreet>(FindObjectsInactive.Include);
            Need(streets.Length == 1 && streets[0].gameObject.scene == scene, "Exactly one scene Street required");
            AsteriaStreet street = streets[0];
            var shown = typeof(AsteriaStreet).GetField("shown", BindingFlags.Instance | BindingFlags.NonPublic);
            var collection = typeof(AsteriaStreet).GetField("actorCollection", BindingFlags.Instance | BindingFlags.NonPublic);
            Need(shown != null && collection != null && shown.GetValue(street) is bool visible && !visible, "Street must be hidden");
            var actors = collection.GetValue(street) as AsteriaStreetActorCollection;
            Need(actors != null && actors.Count == 0, "Actor collection must be empty");
            foreach (string name in new[] { "actorCollectionConfigured", "diagnosticFacingConfigured", "diagnosticActorsEnabled" }) {
                FieldInfo flag = typeof(AsteriaStreet).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                Need(flag != null && flag.GetValue(street) is bool value && !value, "Transient actor state must be clear: " + name);
            }
            MonoScript script = MonoScript.FromMonoBehaviour(street);
            Need(street.GetType() == typeof(AsteriaStreet) && script != null && script.GetClass() == typeof(AsteriaStreet) && GuidOf(script) == ScriptGuid, "Street live type or script GUID mismatch");
            GlobalObjectId globalId = GlobalObjectId.GetGlobalObjectIdSlow(street);
            Need(globalId.assetGUID.ToString() == SceneGuid && globalId.targetObjectId != 0 && globalId.targetObjectId <= long.MaxValue, "Street global ID unavailable");
            long fileId = (long)globalId.targetObjectId;
            string before = new UTF8Encoding(false, true).GetString(original);
            string beforeNormalized = RemoveOwnedFields(before, fileId, false);
            string output = Path.Combine("TestResults", "AsteriaActorPersistence", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            var receipt = new Receipt { scenePath = ScenePath, beforeSha256 = Hash(original), actorAssetSha256 = AssetHash, sceneGuid = SceneGuid, assetGuid = AssetsGuid, streetFileId = fileId.ToString(), oldClassIdentifier = "Omni.Asteria.Runtime::Omni.Asteria.AsteriaStreetStrip", newClassIdentifier = "Unverified", facingOnlyValidated = true, coreRgbAccepted = false };
            File.WriteAllBytes(Path.Combine(output, "scene-before.unity"), original);
            string[] raw = CaptureLogical(scene);
            File.WriteAllLines(Path.Combine(output, "logical-before.jsonl"), raw);
            File.WriteAllLines(Path.Combine(output, "shader-source-pins.txt"), shaderSources.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Key + " " + v.Value));
            try {
                var gameObjectIds = new HashSet<EntityId>(scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnityEngine.Transform>(true)).Select(v => v.gameObject.GetEntityId()));
                street.ConfigureValidatedActors(assets, Quaternion.identity, Quaternion.identity, true);
                Need(gameObjectIds.SetEquals(scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnityEngine.Transform>(true)).Select(v => v.gameObject.GetEntityId())) && actors.Count == 0, "Actor configuration changed scene GameObjects");
                var serialized = new SerializedObject(street); serialized.Update();
                Need(serialized.FindProperty("m_ActorAssets").objectReferenceValue == assets &&
                    serialized.FindProperty("m_AndroidFacingCorrection").quaternionValue.Equals(Quaternion.identity) &&
                    serialized.FindProperty("m_MechFacingCorrection").quaternionValue.Equals(Quaternion.identity) &&
                    serialized.FindProperty("m_FacingValidated").boolValue && serialized.FindProperty("m_ActorsEnabled").boolValue, "Actor configuration mismatch");
                EditorUtility.SetDirty(street); EditorSceneManager.MarkSceneDirty(scene);
                Need(EditorSceneManager.SaveScene(scene), "SaveScene failed"); receipt.sceneSaved = true;
                byte[] afterBytes = File.ReadAllBytes(ScenePath); File.WriteAllBytes(Path.Combine(output, "scene-after.unity"), afterBytes);
                receipt.afterSha256 = Hash(afterBytes);
                string after = new UTF8Encoding(false, true).GetString(afterBytes);
                string marker = "--- !u!114 &" + fileId;
                int begin = after.IndexOf(marker, StringComparison.Ordinal), end = after.IndexOf("\n--- !u!", begin, StringComparison.Ordinal);
                if (end < 0) end = after.Length;
                Match classMatch = Regex.Match(after.Substring(begin, end - begin), @"(?m)^  m_EditorClassIdentifier: ([^\r\n]*)");
                receipt.newClassIdentifier = classMatch.Success ? classMatch.Groups[1].Value : "Missing";
                string targetDoc = after.Substring(begin, end - begin);
                Need(Regex.IsMatch(targetDoc, @"(?m)^  m_ActorAssets: \{fileID: 11400000, guid: " + AssetsGuid + @", type: 2\}\r?$"), "Saved SO reference mismatch");
                foreach (string name in new[] { "m_AndroidFacingCorrection", "m_MechFacingCorrection" })
                    Need(Regex.IsMatch(targetDoc, @"(?m)^  " + name + @": \{x: 0, y: 0, z: 0, w: 1\}\r?$"), "Saved identity quaternion mismatch: " + name);
                foreach (string name in new[] { "m_FacingValidated", "m_ActorsEnabled" })
                    Need(Regex.IsMatch(targetDoc, @"(?m)^  " + name + @": 1\r?$"), "Saved enabled flag mismatch: " + name);
                receipt.exactFiveFieldsOnly = beforeNormalized == RemoveOwnedFields(after, fileId, true);
                Need(receipt.exactFiveFieldsOnly, "Unexpected YAML changes: compare scene-before.unity and scene-after.unity; no automatic restore");
                Need(raw.SequenceEqual(CaptureLogical(scene)), "Logical serialized state changed");
                Need(shaderSources.All(v => File.Exists(v.Key) && Hash(File.ReadAllBytes(v.Key)) == v.Value), "Shader source changed during Scene save");
                Need(!scene.isDirty && !EditorUtility.IsDirty(assets), "Scene or actor SO still dirty");
                receipt.status = "Passed"; receipt.reason = "Exact target actor field changes and verified Street class identifier only";
            } catch (Exception e) { receipt.reason = e.ToString(); throw; }
            finally {
                // SaveScene が例外や false を返しても、ディスク上の現状をbeforeと別に保持します。
                try {
                    if (File.Exists(ScenePath)) {
                        byte[] observed = File.ReadAllBytes(ScenePath);
                        File.WriteAllBytes(Path.Combine(output, "scene-after.unity"), observed);
                        receipt.afterSha256 = Hash(observed);
                    }
                } catch (Exception captureError) { receipt.status = "Failed"; receipt.reason += "\nAfterSnapshotFailed: " + captureError; }
                try { File.WriteAllLines(Path.Combine(output, "logical-after.jsonl"), CaptureLogical(scene)); }
                catch (Exception captureError) { receipt.status = "Failed"; receipt.reason += "\nLogicalSnapshotFailed: " + captureError; }
                File.WriteAllText(Path.Combine(output, "receipt.json"), JsonUtility.ToJson(receipt, true));
            }
            Need(receipt.status == "Passed", "Actor persistence failed; receipt=" + Path.GetFullPath(output));
            return "Actor persistence " + receipt.status + "; receipt=" + Path.GetFullPath(output);
        }
    }
}
