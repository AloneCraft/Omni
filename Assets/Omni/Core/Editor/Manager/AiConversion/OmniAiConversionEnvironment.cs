using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>判定 1 回ぶんの設定と結果の受け渡しです（<see cref="IOmniAiConversionEnvironment.Judge"/>）。</summary>
    internal sealed class OmniAiJudgeRun
    {
        /// <summary>真ならコンパイル検査を飛ばします（テスト用。結果は「変換済み」として見せない）。</summary>
        public bool SkipCompile;

        /// <summary>コンパイル検査で、中断できる進捗バーを出すか。</summary>
        public bool ShowProgress = true;

        /// <summary>真を返すと、走行中の判定を中断します（見張りが、元がさらに変わったときに使う）。</summary>
        public Func<bool> IsCancelled;

        /// <summary>出力。中断されたら真。そのときの結果は「合否不明」で、失敗として保存してはいけません。</summary>
        public bool Cancelled;
    }

    /// <summary>
    /// コーディネータ（<see cref="OmniAiConversionCoordinator"/>）と見張り（<see cref="OmniAiWatcherCore"/>）が Unity と判定器へ触れる口です。
    /// 本番は <see cref="OmniAiConversionEnvironment"/>。テストは判定・生成・コンパイルを走らせない差し替えを使います。
    /// すべて main thread から呼びます。
    /// </summary>
    internal interface IOmniAiConversionEnvironment
    {
        /// <summary>「利用者が編集できる自作 Shader」か（<see cref="OmniCustomShaderJudge.IsUserOwnedCustom"/>）。</summary>
        bool IsUserOwnedCustom(string assetPath);

        /// <summary>アセットの GUID（32 桁の 16 進）。無ければ空。</summary>
        string GuidOf(string assetPath);

        string PathOfGuid(string guid);

        bool TryComputeSourceFingerprint(string assetPath, out string fingerprint);

        bool TryComputeOutputFingerprint(string assetPath, out string fingerprint);

        /// <summary>副作用の無い先行判定（ShaderLab は J1〜J3、Graph は G1／G3／G5）。</summary>
        OmniJudgeReport PreJudge(string assetPath);

        /// <summary>完全な判定（生成とコンパイルを含む。重い）。</summary>
        OmniJudgeReport Judge(string assetPath, OmniAiJudgeRun run);

        OmniCustomShaderConversionConfirmations.State GetConfirmation(
            string assetPath, string currentSourceFingerprint, string currentOutputFingerprint);

        bool Confirm(string assetPath, string kind, string sourceFingerprint, string outputFingerprint);

        bool Unconfirm(string assetPath);

        bool ApproveSilentHit(string assetPath, string kind, string hitFingerprint);

        bool RevokeSilentHit(string assetPath, string hitFingerprint);

        /// <summary>ファイルの本文。読めなければ null。</summary>
        string ReadText(string assetPath);

        /// <summary>ファイルの最終更新時刻（UTC）。無ければ null。</summary>
        DateTime? LastWriteUtc(string assetPath);

        /// <summary>対象と、それが届く自作ファイルの閉包（対象が先頭。AI に見せてよいかの絞り込みはプロンプトの組み立てが行う）。</summary>
        void CollectOwnedFiles(string assetPath, bool isGraph, List<string> files);

        string GetShaderName(string assetPath);

        /// <summary>プロンプトに入れる Unity と URP の版（取れなければ空）。</summary>
        void DetectVersions(out string unityVersion, out string urpVersion);

        /// <summary>Shader Graph のノード要約（JSON 全文は入れない）。</summary>
        string BuildGraphSummary(string assetPath);

        bool MoveToTrash(string assetPath);

        void ImportAsset(string assetPath);

        /// <summary>コンパイル中・更新中・Play 中でないか（重い作業をしてよいか）。</summary>
        bool CanRunHeavyWork { get; }

        /// <summary>Unity が前面か（背面のとき、見張りは保存を自分で取り込む）。</summary>
        bool IsApplicationActive { get; }

        void AddUpdate(Action callback);

        void RemoveUpdate(Action callback);

        /// <summary>単調増加の秒（<c>EditorApplication.timeSinceStartup</c>）。</summary>
        double Now { get; }
    }

    /// <summary>本番の <see cref="IOmniAiConversionEnvironment"/> です。</summary>
    internal sealed class OmniAiConversionEnvironment : IOmniAiConversionEnvironment
    {
        public bool IsUserOwnedCustom(string assetPath) => OmniCustomShaderJudge.IsUserOwnedCustom(assetPath);

        public string GuidOf(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return string.Empty;
            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            return OmniAiConversionStore.IsValidGuid(guid) ? guid : string.Empty;
        }

        public string PathOfGuid(string guid)
        {
            return OmniAiConversionStore.IsValidGuid(guid) ? AssetDatabase.GUIDToAssetPath(guid) : string.Empty;
        }

        public bool TryComputeSourceFingerprint(string assetPath, out string fingerprint) =>
            OmniCustomShaderJudge.TryComputeSourceFingerprint(assetPath, out fingerprint);

        public bool TryComputeOutputFingerprint(string assetPath, out string fingerprint) =>
            OmniCustomShaderJudge.TryComputeOutputFingerprint(assetPath, out fingerprint);

        public OmniJudgeReport PreJudge(string assetPath) =>
            OmniCustomShaderJudge.PreJudge(assetPath, OmniCustomShaderJudge.JudgeOptions.FromConfirmations(assetPath));

        public OmniJudgeReport Judge(string assetPath, OmniAiJudgeRun run)
        {
            OmniCustomShaderJudge.JudgeOptions options = OmniCustomShaderJudge.JudgeOptions.FromConfirmations(assetPath);
            options.SkipCompile = run.SkipCompile;
            options.ShowProgress = run.ShowProgress;
            options.IsCancelled = run.IsCancelled;
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(assetPath, options);
            run.Cancelled = options.Cancelled;
            return report;
        }

        public OmniCustomShaderConversionConfirmations.State GetConfirmation(
            string assetPath, string currentSourceFingerprint, string currentOutputFingerprint) =>
            OmniCustomShaderConversionConfirmations.Evaluate(assetPath, currentSourceFingerprint, currentOutputFingerprint);

        public bool Confirm(string assetPath, string kind, string sourceFingerprint, string outputFingerprint)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            if (shader == null) return false;
            OmniCustomShaderConversionConfirmations.Confirm(shader, kind, sourceFingerprint, outputFingerprint);
            return true;
        }

        public bool Unconfirm(string assetPath)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            return shader != null && OmniCustomShaderConversionConfirmations.Unconfirm(shader) > 0;
        }

        public bool ApproveSilentHit(string assetPath, string kind, string hitFingerprint)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            return shader != null && OmniCustomShaderConversionConfirmations.ApproveSilentHit(shader, kind, hitFingerprint);
        }

        public bool RevokeSilentHit(string assetPath, string hitFingerprint)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            return shader != null && OmniCustomShaderConversionConfirmations.RevokeSilentHit(shader, hitFingerprint);
        }

        public string ReadText(string assetPath)
        {
            try
            {
                string full = UnityAssetPathResolver.GetFullPath(assetPath);
                return full != null && File.Exists(full) ? File.ReadAllText(full) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public DateTime? LastWriteUtc(string assetPath)
        {
            try
            {
                string full = UnityAssetPathResolver.GetFullPath(assetPath);
                return full != null && File.Exists(full) ? File.GetLastWriteTimeUtc(full) : (DateTime?)null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void CollectOwnedFiles(string assetPath, bool isGraph, List<string> files)
        {
            files.Add(assetPath);
            if (isGraph)
            {
                // Custom Function Node が指す自作 HLSL（Judge の G5 と同じ見方）と、使っている自作の Sub Graph。
                // 視線の使い方が Sub Graph の中にあると、親の Graph だけでは直せない（変換器は Sub Graph の中を直さない）。
                foreach (string dependency in AssetDatabase.GetDependencies(assetPath, true))
                {
                    string extension = Path.GetExtension(dependency).ToLowerInvariant();
                    if (extension != ".hlsl" && extension != ".cginc" && extension != ".hlslinc" && extension != ".shadersubgraph") continue;
                    if (!OmniSilentWarpScanner.DefaultIsUserOwnedInclude(dependency)) continue;
                    if (!files.Contains(dependency)) files.Add(dependency);
                }

                return;
            }

            var logical = new List<string>();
            var engine = new List<string>();
            var unresolved = new List<string>();
            if (!OmniShaderLabClosureCollector.Collect(assetPath, logical, engine, unresolved, out _)) return;
            foreach (string path in logical)
            {
                // URP の include など Omni も利用者も編集しないファイルは、一覧に出さない。
                if (!OmniSilentWarpScanner.DefaultIsUserOwnedInclude(path)) continue;
                if (!files.Contains(path)) files.Add(path);
            }
        }

        public string GetShaderName(string assetPath)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            return shader != null ? shader.name : string.Empty;
        }

        public void DetectVersions(out string unityVersion, out string urpVersion) =>
            OmniAiPromptBuilder.DetectVersions(out unityVersion, out urpVersion);

        public string BuildGraphSummary(string assetPath)
        {
            string text = ReadText(assetPath);
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return OmniAiGraphSummary.Build(text, guid =>
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                return string.IsNullOrEmpty(path) ? null : path;
            });
        }

        public bool MoveToTrash(string assetPath) => AssetDatabase.MoveAssetToTrash(assetPath);

        public void ImportAsset(string assetPath)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
        }

        public bool CanRunHeavyWork =>
            !EditorApplication.isCompiling && !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode;

        public bool IsApplicationActive => InternalEditorUtility.isApplicationActive;

        // Action と EditorApplication.CallbackFunction は別の型なので、解除できるよう対応を持つ。
        private readonly Dictionary<Action, EditorApplication.CallbackFunction> m_Updates =
            new Dictionary<Action, EditorApplication.CallbackFunction>();

        public void AddUpdate(Action callback)
        {
            if (callback == null || m_Updates.ContainsKey(callback)) return;
            var wrapper = new EditorApplication.CallbackFunction(callback.Invoke);
            m_Updates[callback] = wrapper;
            EditorApplication.update += wrapper;
        }

        public void RemoveUpdate(Action callback)
        {
            if (callback == null || !m_Updates.TryGetValue(callback, out EditorApplication.CallbackFunction wrapper)) return;
            m_Updates.Remove(callback);
            EditorApplication.update -= wrapper;
        }

        public double Now => EditorApplication.timeSinceStartup;
    }
}
