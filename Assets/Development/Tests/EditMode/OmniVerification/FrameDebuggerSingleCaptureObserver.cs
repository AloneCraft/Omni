using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Functions同期CaptureHdr一回専用の候補。FrameDebuggerによるRG alias無効化は観測介入であり、製品受入の代替ではありません。
    /// </summary>
    internal static class FrameDebuggerSingleCaptureObserver
    {
        [Serializable]
        private sealed class ValueRecord
        {
            public string name, type, value, error;
            public List<ValueRecord> fields = new();
        }

        [Serializable]
        private sealed class EventRecord
        {
            public int index;
            public string label, error;
            public bool dataAvailable;
            public ValueRecord descriptor, data;
        }

        [Serializable]
        private sealed class Report
        {
            public string status = "pending", error, restorationError, cameraEntityId;
            public string scope = "One synchronous CaptureHdr, no repaint/yield/retry/replay/limit/display-option mutation during capture. FrameDebugger disables RenderGraph memory aliasing. Diagnostic intervention, not acceptance.";
            public bool priorEnabled, restored, locallySupported, connectionIsEditor;
            public int priorRemote, priorLimit, enabledLimit, finalLimit, finalCount, eventCount;
            public int eventsHashBefore, eventsHashAfter, targetBegins, targetEnds, otherCameras, editorUpdates;
            public uint eventDataHashBefore, eventDataHashAfter;
            public List<EventRecord> events = new();
        }

        private static bool owned;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public;

        /// <summary>
        /// callbackには既存CaptureHdr一回だけを渡します。独立mask描画はfalseとし、既存画像assertは戻り値に対してそのまま実行します。
        /// 既存owner、API不一致、空/古いevent、部分draw制限、復元失敗は明示失敗。Unity native APIはEditor以外から呼べません。
        /// </summary>
        internal static T CaptureOnce<T>(Camera camera, string reportPath, Func<T> capture, bool requireEventData = true)
        {
            if (camera == null || capture == null) throw new ArgumentNullException();
            if (string.IsNullOrWhiteSpace(reportPath)) throw new ArgumentException("保存先がありません。", nameof(reportPath));
            if (owned || FrameDebugger.enabled) throw new InvalidOperationException("既存FrameDebugger ownerがあるため開始しません。");
            var api = new Api();
            var report = new Report { cameraEntityId = camera.GetEntityId().ToString() };
            report.priorEnabled = FrameDebugger.enabled;
            report.priorRemote = api.Call<int>("GetRemotePlayerGUID");
            report.priorLimit = api.Read<int>("limit");
            report.locallySupported = api.Read<bool>("locallySupported");
            report.connectionIsEditor = api.IsConnectionEditor();
            if (!report.locallySupported || !report.connectionIsEditor)
                throw new InvalidOperationException("Local FrameDebugger対応とEditor profiler接続を確認できません。");

            bool enabledByUs = false, entered = false;
            Exception failure = null;
            T result = default;
            void Begin(ScriptableRenderContext context, Camera drawn)
            {
                if (drawn == camera) report.targetBegins++;
                else report.otherCameras++;
            }
            void End(ScriptableRenderContext context, Camera drawn)
            {
                if (drawn == camera) report.targetEnds++;
            }
            void Updated() { report.editorUpdates++; }
            owned = true;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
            EditorApplication.update += Updated;
            try
            {
                // Windowを開くとRepaintとPauseを伴うため、native scopeだけを使います。
                enabledByUs = true;
                api.Invoke("SetEnabled", true, ProfilerDriver.connectedProfiler);
                if (!FrameDebugger.enabled || !api.IsLocalEnabled())
                    throw new InvalidOperationException("Local FrameDebuggerが有効になりませんでした。");
                report.enabledLimit = api.Read<int>("limit");
                api.Invoke("EnterCapturingScope");
                entered = true;
                try
                {
                    result = capture();
                }
                catch (Exception error)
                {
                    // 撮影例外もeventsを取得してから元例外として再送します。
                    failure = error;
                }
                finally
                {
                    api.Invoke("LeaveCapturingScope");
                    entered = false;
                }

                report.finalCount = api.Read<int>("count");
                report.finalLimit = api.Read<int>("limit");
                report.eventsHashBefore = api.Read<int>("eventsHash");
                report.eventDataHashBefore = api.Read<uint>("eventDataHash");
                Array events = api.Call<Array>("GetFrameEvents");
                report.eventCount = events?.Length ?? 0;
                bool allDataAvailable = report.eventCount != 0;
                for (int index = 0; index < report.eventCount; index++)
                {
                    var record = new EventRecord { index = index };
                    report.events.Add(record);
                    record.descriptor = Describe("descriptor", events.GetValue(index));
                    try
                    {
                        record.label = api.Call<string>("GetFrameEventInfoName", index);
                        object data = Activator.CreateInstance(api.DataType, true);
                        // indexを書き換えず、返されたindexを検証します。未取得を空dataで成功にしません。
                        api.EventIndex.SetValue(data, -1);
                        record.dataAvailable = api.Call<bool>("GetFrameEventData", index, data);
                        record.data = Describe("data", data);
                        if (!record.dataAvailable || (int)api.EventIndex.GetValue(data) != index)
                        {
                            record.error = "Unavailable/stale event data. No replay or limit mutation attempted.";
                            allDataAvailable = false;
                        }
                    }
                    catch (Exception error)
                    {
                        record.error = error.ToString();
                        allDataAvailable = false;
                    }
                }
                report.eventsHashAfter = api.Read<int>("eventsHash");
                report.eventDataHashAfter = api.Read<uint>("eventDataHash");
                if (report.targetBegins != 1 || report.targetEnds != 1 || report.otherCameras != 0 || report.editorUpdates != 0)
                    throw new InvalidOperationException("対象Cameraの同期一回描画だけに対応付けられません。");
                if (report.finalCount <= 0 || report.finalLimit < report.finalCount)
                    throw new InvalidOperationException("eventが空またはdraw limitが全件未満です。画像を受入証拠にしません。");
                if (report.eventsHashBefore != report.eventsHashAfter)
                    throw new InvalidOperationException("event一覧が読取中に変化しました。");
                bool detailsComplete = allDataAvailable && report.eventDataHashBefore == report.eventDataHashAfter;
                if (requireEventData && !detailsComplete)
                    throw new InvalidOperationException("全eventの同一snapshot dataを一回で取得できませんでした。");
                report.status = failure != null ? "capture-failed" : detailsComplete
                    ? "observation-complete-not-acceptance"
                    : "event-labels-only-incomplete-data-not-acceptance";
            }
            catch (Exception error)
            {
                failure = failure == null ? error : new AggregateException(failure, error);
                report.status = "diagnostic-unavailable";
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                RenderPipelineManager.endCameraRendering -= End;
                EditorApplication.update -= Updated;
                var restoreErrors = new List<Exception>();
                if (entered)
                {
                    try { api.Invoke("LeaveCapturingScope"); }
                    catch (Exception error) { restoreErrors.Add(error); }
                }
                if (enabledByUs)
                {
                    try { api.Invoke("SetEnabled", false, report.priorRemote); }
                    catch (Exception error) { restoreErrors.Add(error); }
                    // capture終了かつ無効化後だけ、元limitを戻します。途中drawを選択しません。
                    try
                    {
                        if (FrameDebugger.enabled) throw new InvalidOperationException("FrameDebuggerを無効化できません。");
                        if (api.Read<int>("limit") != report.priorLimit) api.Limit.SetValue(null, report.priorLimit);
                        report.restored = !FrameDebugger.enabled && api.Read<int>("limit") == report.priorLimit &&
                            api.Call<int>("GetRemotePlayerGUID") == report.priorRemote;
                        if (!report.restored) throw new InvalidOperationException("FrameDebugger元状態と一致しません。");
                    }
                    catch (Exception error) { restoreErrors.Add(error); }
                }
                owned = false;
                if (restoreErrors.Count != 0)
                {
                    var error = new AggregateException("FrameDebugger復元失敗", restoreErrors);
                    report.restorationError = error.ToString();
                    failure = failure == null ? error : new AggregateException(failure, error);
                    report.status = "restoration-failed";
                }
                report.error = failure?.ToString();
                try
                {
                    string directory = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                }
                catch (Exception error) { failure = failure == null ? error : new AggregateException(failure, error); }
            }
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return result;
        }

        private static ValueRecord Describe(string name, object value)
        {
            var record = new ValueRecord { name = name, type = value?.GetType().FullName ?? "null" };
            if (value == null) { record.value = "null"; return record; }
            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is decimal)
                record.value = Convert.ToString(value, CultureInfo.InvariantCulture);
            else if (value is UnityEngine.Object unityObject)
            {
                try
                {
                    record.value = unityObject.GetEntityId().ToString();
                    if (unityObject != null) record.fields.Add(new ValueRecord { name = "objectName", value = unityObject.name });
                }
                catch (Exception error) { record.error = error.ToString(); }
            }
            else if (value is IEnumerable sequence)
            {
                int index = 0;
                foreach (object item in sequence) record.fields.Add(Describe((index++).ToString(CultureInfo.InvariantCulture), item));
            }
            else
            {
                FieldInfo[] fields = type.GetFields(Fields);
                if (fields.Length == 0) record.value = Convert.ToString(value, CultureInfo.InvariantCulture);
                else foreach (FieldInfo field in fields) record.fields.Add(Describe(field.Name, field.GetValue(value)));
            }
            return record;
        }

        /// <summary>6000.6.0f1と6000.6.4f1の実DLLで同じ形を確認した形だけを接続します。native実行可否は実測前に推定しません。</summary>
        private sealed class Api
        {
            internal readonly Type DataType;
            internal readonly FieldInfo EventIndex;
            internal readonly PropertyInfo Limit;
            private readonly Type utility;
            private readonly MethodInfo isLocalEnabled;
            private readonly MethodInfo isConnectionEditor;
            private readonly Dictionary<string, MethodInfo> methods = new();
            internal Api()
            {
                Assembly assembly = typeof(EditorWindow).Assembly;
                utility = assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility", true);
                DataType = assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData", true);
                Type eventType = assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEvent", true);
                isLocalEnabled = typeof(FrameDebugger).GetMethod("IsLocalEnabled", Static, null, Type.EmptyTypes, null);
                if (isLocalEnabled?.ReturnType != typeof(bool)) throw new MissingMethodException("FrameDebugger local-state API mismatch.");
                isConnectionEditor = typeof(ProfilerDriver).GetMethod("IsConnectionEditor", Static, null, Type.EmptyTypes, null);
                if (isConnectionEditor?.ReturnType != typeof(bool)) throw new MissingMethodException("Profiler Editor-connection API mismatch.");
                Bind("SetEnabled", typeof(void), typeof(bool), typeof(int));
                Bind("GetRemotePlayerGUID", typeof(int));
                Bind("EnterCapturingScope", typeof(void));
                Bind("LeaveCapturingScope", typeof(void));
                Bind("GetFrameEvents", eventType.MakeArrayType());
                Bind("GetFrameEventInfoName", typeof(string), typeof(int));
                Bind("GetFrameEventData", typeof(bool), typeof(int), DataType);
                EventIndex = DataType.GetField("m_FrameEventIndex", Fields);
                if (EventIndex?.FieldType != typeof(int)) throw new MissingFieldException("Frame event index schema mismatch.");
                Limit = Property("limit", typeof(int));
                if (Limit.SetMethod == null) throw new MissingMethodException("Frame event limit setter missing.");
                Property("locallySupported", typeof(bool));
                Property("count", typeof(int));
                Property("eventsHash", typeof(int));
                Property("eventDataHash", typeof(uint));
            }
            private void Bind(string name, Type result, params Type[] parameters)
            {
                MethodInfo method = utility.GetMethod(name, Static, null, parameters, null);
                if (method?.ReturnType != result) throw new MissingMethodException("FrameDebugger API mismatch: " + name);
                methods.Add(name, method);
            }
            private PropertyInfo Property(string name, Type result)
            {
                PropertyInfo property = utility.GetProperty(name, Static);
                if (property?.PropertyType != result || property.GetMethod == null)
                    throw new MissingMemberException("FrameDebugger property mismatch: " + name);
                return property;
            }
            internal T Read<T>(string name) { return (T)Property(name, typeof(T)).GetValue(null); }
            internal bool IsLocalEnabled() { return (bool)isLocalEnabled.Invoke(null, null); }
            internal bool IsConnectionEditor() { return (bool)isConnectionEditor.Invoke(null, null); }
            internal T Call<T>(string name, params object[] arguments) { return (T)methods[name].Invoke(null, arguments); }
            internal void Invoke(string name, params object[] arguments) { methods[name].Invoke(null, arguments); }
        }
    }
}
