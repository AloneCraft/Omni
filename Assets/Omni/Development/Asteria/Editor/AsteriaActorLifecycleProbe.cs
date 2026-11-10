using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using L = Omni.Logical;

namespace Omni.Asteria.Editor
{
    /// <summary>Asteria Play中のStreet所有Actorだけを有限段階で検査する診断候補です。</summary>
    [InitializeOnLoad]
    internal static class AsteriaActorLifecycleProbe
    {
        private const string ActiveKey = "Omni.Asteria.ActorLifecycleProbe.Active";
        private const string Folder = "TestResults/ChatConsolidation/20261026-163640/Execution02/ActorActivationOrderFix";
        private static readonly string Generation = Guid.NewGuid().ToString("N");
        private static readonly object ErrorLock = new object();
        private static readonly List<string> Errors = new List<string>();
        private static readonly StringBuilder Evidence = new StringBuilder();
        private static AsteriaStreet street;
        private static object collection;
        private static UnityEngine.Transform site;
        private static L.RenderPose initialSite;
        private static Dictionary<string, Snapshot> first, second;
        private static string runId, result = "Idle", phase = "Idle";
        private static ulong sceneHandle;
        private static int phaseFrame;
        private static double deadline;
        private static bool running, disabledByProbe, hiddenByProbe;

        private sealed class Snapshot
        {
            public GameObject Root;
            public ulong RootId;
            public PlayableGraph Graph;
            public double Time, Elapsed;
            public L.Position3 Position;
            public L.Quaternion Rotation;
            public L.Vector3 Scale;
        }

        static AsteriaActorLifecycleProbe()
        {
            if (SessionState.GetBool(ActiveKey, false))
            {
                SessionState.SetBool(ActiveKey, false);
                result = "Unavailable: editor generation changed during probe";
                try { File.WriteAllText(Path.Combine(Folder, "actor-lifecycle-interrupted.txt"), result); } catch { }
            }
        }

        /// <summary>固定command actor-lifecycle:start/status/cancelから呼びます。</summary>
        internal static string Command(string command)
        {
            if (command == "status") return Status();
            if (command == "cancel")
            {
                if (running) Finish("Unavailable", "cancelled");
                return Status();
            }
            if (command != "start") return "Unavailable: use start, status, or cancel";
            if (running) return "Unavailable: already running";
            Start();
            return Status();
        }

        private static void Start()
        {
            runId = Guid.NewGuid().ToString("N");
            Evidence.Clear();
            lock (ErrorLock) Errors.Clear();
            result = "Running"; phase = "precondition"; disabledByProbe = false; hiddenByProbe = false;
            Evidence.AppendLine("run=" + runId + " generation=" + Generation + " pid=" + Process.GetCurrentProcess().Id);
            if (!EnvironmentReady(out string why)) { Finish("Unavailable", why); return; }
            AsteriaStreet[] all = UnityEngine.Object.FindObjectsByType<AsteriaStreet>(FindObjectsInactive.Include);
            if (all.Length != 1 || all[0].gameObject.scene.handle != SceneManager.GetActiveScene().handle)
            { Finish("Unavailable", "exactly one Asteria scene Street required"); return; }
            street = all[0]; sceneHandle = street.gameObject.scene.handle.GetRawData();
            Evidence.AppendLine("sceneHandle=0x" + sceneHandle.ToString("X16", CultureInfo.InvariantCulture));
            if (!street.isActiveAndEnabled || !street.Shown) { Finish("Unavailable", "Street must already be enabled and shown"); return; }
            try
            {
                collection = Field(street, "actorCollection");
                site = (UnityEngine.Transform)Field(collection, "site");
                if (site == null || !L.RenderPose.TryResolve(site, out initialSite) || !initialSite.PrecisionGuaranteed)
                { Finish("Unavailable", "precision-guaranteed actor Site is unavailable"); return; }
                if (Owners().Count != 14) { Finish("Unavailable", "initial owned Actor count is not 14"); return; }
                first = Capture("initial", true);
                running = true; SessionState.SetBool(ActiveKey, true);
                Application.logMessageReceivedThreaded += OnLog;
                EditorApplication.update += Step;
                hiddenByProbe = true; street.Hide();
                CheckHidden(first, "short-hide");
                SetPhase("short-hide", 10);
            }
            catch (Exception e) { Finish("Failed", "start: " + e); }
        }

        private static void Step()
        {
            try
            {
                lock (ErrorLock) if (Errors.Count != 0) { Finish("Failed", "Unity error or exception during probe"); return; }
                if (!EnvironmentReady(out string why)) { Finish("Unavailable", why); return; }
                if (street == null || street.gameObject.scene.handle.GetRawData() != sceneHandle || !ReferenceEquals(collection, Field(street, "actorCollection")))
                { Finish("Unavailable", "Street, scene generation, or collection changed"); return; }
                if (phase != "disabled" && !SiteUnchanged())
                { Finish("Unavailable", "actor Site identity or raw world pose changed"); return; }
                if (EditorApplication.timeSinceStartup > deadline) { Finish("Unavailable", "phase deadline: " + phase); return; }
                int delta = Time.frameCount - phaseFrame;
                if (phase == "short-hide")
                {
                    if (street.Shown || !street.enabled) { Finish("Unavailable", "Street state changed during short hide"); return; }
                    CheckHidden(first, "short-hidden-before-show");
                    if (delta < 1) return;
                    if (delta > 2) { Finish("Unavailable", "short hide exceeded two Play frames"); return; }
                    street.Show(); hiddenByProbe = false;
                    var again = Capture("short-reshow", true);
                    CheckSame(first, again, true);
                    hiddenByProbe = true; street.Hide();
                    CheckHidden(first, "long-hide");
                    SetPhase("long-hide", 20);
                }
                else if (phase == "long-hide")
                {
                    if (street.Shown || !street.enabled) { Finish("Unavailable", "Street state changed during long hide"); return; }
                    if (delta < AsteriaStreet.DiscardDelayFrames) { CheckHidden(first, "long-wait", false); return; }
                    if (Owners().Count != 0) { if (delta <= AsteriaStreet.DiscardDelayFrames + 2) return; throw new InvalidOperationException("actors not released after deadline"); }
                    foreach (Snapshot s in first.Values) if (s.Graph.IsValid() || (s.Root != null && s.Root.activeSelf)) throw new InvalidOperationException("old graph/root survived release");
                    Evidence.AppendLine("long-hide released at frameDelta=" + delta);
                    street.Show(); hiddenByProbe = false;
                    second = Capture("after-discard-show", true);
                    if (second.Count != 14) throw new InvalidOperationException("new actor count != 14");
                    CheckRawSame(first, second);
                    foreach (var item in second)
                        if (!first.TryGetValue(item.Key, out Snapshot old) || old.RootId == item.Value.RootId || ReferenceEquals(old.Root, item.Value.Root) || old.Graph.Equals(item.Value.Graph))
                            throw new InvalidOperationException("new actor reused old root or graph: " + item.Key);
                    disabledByProbe = true; street.enabled = false;
                    if (street.Shown || Owners().Count != 0) throw new InvalidOperationException("disable did not synchronously clear actors");
                    foreach (Snapshot s in second.Values) if (s.Graph.IsValid() || (s.Root != null && s.Root.activeSelf)) throw new InvalidOperationException("disable left graph valid or root active");
                    Evidence.AppendLine("disable immediate: collection=0 graphs invalid roots inactive");
                    SetPhase("disabled", 10);
                }
                else if (phase == "disabled")
                {
                    if (street.enabled || street.Shown || Owners().Count != 0) { disabledByProbe = false; Finish("Unavailable", "Street changed while disabled"); return; }
                    if (delta < 1) return;
                    street.enabled = true; disabledByProbe = false;
                    if (!SiteUnchanged()) { Finish("Unavailable", "actor Site changed across disable/enable"); return; }
                    var resumed = Capture("after-enable", true);
                    if (!street.Shown || resumed.Count != 14) throw new InvalidOperationException("enable did not restore shown 14 actors");
                    CheckRawSame(first, resumed);
                    Finish("Passed", "lifecycle observations passed; raw limbs recorded; independent initial placement, rendering, input, shadow and site exchange not evaluated");
                }
            }
            catch (Exception e) { Finish("Failed", phase + ": " + e); }
        }

        private static bool EnvironmentReady(out string reason)
        {
            reason = null;
            if (!EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying)
                reason = "Play is unavailable or changing";
            else if (EditorApplication.isPaused) reason = "Play paused";
            else if (EditorApplication.isCompiling || EditorApplication.isUpdating) reason = "Editor compiling or updating";
            else if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != AsteriaSceneBuilder.ScenePath)
                reason = "sole active Asteria scene required";
            return reason == null;
        }

        private static IDictionary Owners() => (IDictionary)Field(collection, "owners");
        private static bool SiteUnchanged() => site != null && ReferenceEquals(site, Field(collection, "site")) &&
            L.RenderPose.TryResolve(site, out L.RenderPose now) && now.PrecisionGuaranteed &&
            initialSite.Position.Equals(now.Position) && initialSite.Basis.Equals(now.Basis);
        private static object Field(object target, string name)
        {
            var f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null) throw new MissingFieldException(target.GetType().FullName, name);
            return f.GetValue(target);
        }

        private static Dictionary<string, Snapshot> Capture(string label, bool requireReady)
        {
            var snapshots = new Dictionary<string, Snapshot>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in Owners())
            {
                var root = (GameObject)Field(entry.Value, "root");
                var graph = (PlayableGraph)Field(entry.Value, "graph");
                var playable = (AnimationClipPlayable)Field(entry.Value, "playable");
                var finite = root != null ? root.GetComponent<L.FiniteSkinnedPresentation>() : null;
                var logical = root != null ? root.GetComponent<L.Transform>() : null;
                if (root == null || !root.activeInHierarchy || !graph.IsValid() || !playable.IsValid() ||
                    logical == null || !logical.TryGetWorldTrs(out L.Position3 p, out L.Quaternion q, out L.Vector3 s) ||
                    (requireReady && (finite == null || !finite.IsReady)))
                    throw new InvalidOperationException("invalid Actor root/graph/raw/finite: " + entry.Key);
                var snap = new Snapshot { Root = root, RootId = EntityId.ToULong(root.GetEntityId()), Graph = graph, Time = playable.GetTime(), Elapsed = (double)Field(entry.Value, "elapsed"), Position = p, Rotation = q, Scale = s };
                snapshots.Add((string)entry.Key, snap);
                Evidence.AppendLine(label + " id=" + entry.Key + " rootEntityId=0x" + snap.RootId.ToString("X16", CultureInfo.InvariantCulture) + " graphHash=" + graph.GetHashCode() +
                    " graphRootHash=" + graph.GetRootPlayable(0).GetHashCode() + " time=" + snap.Time.ToString("R", CultureInfo.InvariantCulture) +
                    " elapsed=" + snap.Elapsed.ToString("R", CultureInfo.InvariantCulture) + " finite=" + finite.IsReady + " raw=" + Raw(p, q, s));
            }
            return snapshots;
        }

        private static void CheckHidden(Dictionary<string, Snapshot> expected, string label, bool record = true)
        {
            IDictionary owners = Owners();
            if (owners.Count != expected.Count) throw new InvalidOperationException(label + " actor count changed");
            foreach (DictionaryEntry item in owners)
            {
                Snapshot prior = expected[(string)item.Key];
                var root = (GameObject)Field(item.Value, "root");
                var graph = (PlayableGraph)Field(item.Value, "graph");
                var playable = (AnimationClipPlayable)Field(item.Value, "playable");
                if (!ReferenceEquals(root, prior.Root) || EntityId.ToULong(root.GetEntityId()) != prior.RootId || root.activeSelf || !graph.IsValid() || !graph.Equals(prior.Graph) ||
                    playable.GetTime() != prior.Time || (double)Field(item.Value, "elapsed") != prior.Elapsed)
                    throw new InvalidOperationException(label + " root/graph/time changed: " + item.Key);
            }
            if (record) Evidence.AppendLine(label + " frame=" + Time.frameCount + " count=" + owners.Count);
        }

        private static void CheckSame(Dictionary<string, Snapshot> a, Dictionary<string, Snapshot> b, bool raw)
        {
            if (a.Count != b.Count) throw new InvalidOperationException("reshow count changed");
            foreach (var item in a)
            {
                if (!b.TryGetValue(item.Key, out Snapshot after) || item.Value.RootId != after.RootId || !ReferenceEquals(item.Value.Root, after.Root) ||
                    !item.Value.Graph.Equals(after.Graph) || item.Value.Time != after.Time || item.Value.Elapsed != after.Elapsed ||
                    (raw && (!item.Value.Position.Equals(after.Position) || !item.Value.Rotation.Equals(after.Rotation) || !item.Value.Scale.Equals(after.Scale))))
                    throw new InvalidOperationException("reshow identity/time/raw changed: " + item.Key);
            }
        }

        private static void CheckRawSame(Dictionary<string, Snapshot> a, Dictionary<string, Snapshot> b)
        {
            if (a.Count != b.Count) throw new InvalidOperationException("raw comparison count changed");
            foreach (var item in a)
                if (!b.TryGetValue(item.Key, out Snapshot after) || !item.Value.Position.Equals(after.Position) ||
                    !item.Value.Rotation.Equals(after.Rotation) || !item.Value.Scale.Equals(after.Scale))
                    throw new InvalidOperationException("raw pose changed across lifecycle: " + item.Key);
        }

        private static string Raw(L.Position3 p, L.Quaternion q, L.Vector3 s) =>
            V(p.Value) + "/q=" + R(q.X) + "," + R(q.Y) + "," + R(q.Z) + "," + R(q.W) + "/s=" + V(s);
        private static string V(L.Vector3 v) => S(v.X) + "," + S(v.Y) + "," + S(v.Z);
        private static string S(L.Scalar v) => v.Raw.Limb0.ToString("X16") + ":" + v.Raw.Limb1.ToString("X16") + ":" + v.Raw.Limb2.ToString("X16");
        private static string R(L.RotationScalar v) => v.Raw.Limb0.ToString("X16") + ":" + v.Raw.Limb1.ToString("X16");
        private static void SetPhase(string value, double seconds) { phase = value; phaseFrame = Time.frameCount; deadline = EditorApplication.timeSinceStartup + seconds; }
        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                lock (ErrorLock) Errors.Add(type + ": " + message + "\n" + stack);
        }
        private static string Status() => result + " phase=" + phase + " run=" + runId + " generation=" + Generation;
        private static void Finish(string outcome, string reason)
        {
            EditorApplication.update -= Step;
            if (disabledByProbe && street != null && EditorApplication.isPlaying && !EditorApplication.isPaused &&
                street.gameObject.scene.handle.GetRawData() == sceneHandle && !street.enabled)
            {
                try
                {
                    street.enabled = true;
                    if (!street.Shown || Owners().Count != 14) throw new InvalidOperationException("Street or actors did not resume");
                }
                catch (Exception e) { outcome = "Failed"; reason += " | restore failed: " + e; }
            }
            else if (disabledByProbe)
            {
                outcome = "Failed"; reason += " | probe-owned disable could not be restored";
            }
            if (hiddenByProbe)
            {
                try
                {
                    if (!EnvironmentReady(out _) || street == null || street.gameObject.scene.handle.GetRawData() != sceneHandle ||
                        !street.enabled || !SiteUnchanged())
                        throw new InvalidOperationException("restore preconditions unavailable");
                    if (!street.Shown) street.Show();
                    if (!street.Shown || Owners().Count != 14) throw new InvalidOperationException("Street or actors did not resume");
                }
                catch (Exception e) { outcome = "Failed"; reason += " | hidden state restore failed: " + e.Message; }
            }
            Application.logMessageReceivedThreaded -= OnLog;
            lock (ErrorLock) if (Errors.Count != 0) { outcome = "Failed"; reason += " | Unity error or exception recorded"; }
            disabledByProbe = false; hiddenByProbe = false; running = false; SessionState.SetBool(ActiveKey, false);
            result = outcome + ": " + reason; phase = "done";
            Evidence.AppendLine(result);
            lock (ErrorLock) foreach (string error in Errors) Evidence.AppendLine(error);
            try { Directory.CreateDirectory(Folder); File.WriteAllText(Path.Combine(Folder, "actor-lifecycle-" + runId + ".txt"), Evidence.ToString()); }
            catch (Exception e) { result = "Failed: evidence write: " + e.Message; }
        }
    }
}
