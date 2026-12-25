using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// プロジェクトの VFX（<c>t:VisualEffectAsset</c>、VFX Graph に付いてくるひな型を除く）のうち、対数用の写しが無いものを数えます
    /// （Omni Manager の Shaders タブ）。
    /// <para>
    /// 写しを自動で作るのは使う VFX（<see cref="RadialVfxUsage"/>）だけです。写しが無いこと自体は誤りではありません。残る件数は、
    /// Resources・Addressables・コードからだけ読み込む VFX の候補です。
    /// </para>
    /// <para>
    /// ファイルの有無だけを見るので、VFX は読み込みません。数え直しは描画（OnGUI）の中では行わず、<see cref="RequestUpdate"/> が次の
    /// Editor の更新に回します。
    /// </para>
    /// </summary>
    internal static class RadialVfxPatchCensus
    {
        private const string TemplateRoot = "Packages/com.unity.visualeffectgraph/";

        /// <summary>数えた結果です。</summary>
        internal sealed class Result
        {
            public int Total;
            /// <summary>写しの無い VFX のパス（Ordinal の順）。</summary>
            public readonly List<string> WithoutCopy = new List<string>();
            /// <summary>元の VFX が消えた写しのパス。</summary>
            public readonly List<string> Orphaned = new List<string>();
        }

        private static bool s_UpdateScheduled;

        /// <summary>数え終わった結果です。まだ数えていない、または取り込みで古くなったら null です。</summary>
        internal static Result Current { get; private set; }

        /// <summary>結果が変わったときに呼ばれます（Manager の再描画）。</summary>
        internal static event Action Changed;

        /// <summary>VFX のパスの一覧から数えます（純関数）。写し自身とひな型は数えず、パスは Ordinal の順にそろえます。</summary>
        internal static Result Summarize(IEnumerable<string> paths, Predicate<string> hasCopy)
        {
            var sources = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (RadialVfxUsage.IsVfxPath(path) && !OmniVfxCopyLedger.IsCopyPath(path) &&
                    !path.StartsWith(TemplateRoot, StringComparison.OrdinalIgnoreCase)) sources.Add(path);
            }

            var result = new Result { Total = sources.Count };
            foreach (string path in sources)
                if (!hasCopy(path)) result.WithoutCopy.Add(path);
            return result;
        }

        /// <summary>結果が無ければ、次の Editor の更新で数え直すよう頼みます（描画の中から呼んでよい）。</summary>
        internal static void RequestUpdate()
        {
            if (Current != null || s_UpdateScheduled) return;
            s_UpdateScheduled = true;
            EditorApplication.delayCall += UpdateWhenIdle;
        }

        /// <summary>
        /// VFX か写しが変わったら、次に数え直すまで <see cref="Current"/> を null にします（<see cref="RadialVfxAssetPostprocessor"/>
        /// から呼びます）。
        /// </summary>
        internal static void Forget(List<string> paths)
        {
            if (Current == null || !paths.Exists(RadialVfxUsage.IsVfxPath)) return;
            Current = null;
            Changed?.Invoke();
        }

        /// <summary>今の結果を数えます。Play 中、コンパイル中、取り込み中は数えずに今の結果を返します。</summary>
        internal static Result Recount()
        {
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating) return Current;
            Current = Summarize(
                Array.ConvertAll(AssetDatabase.FindAssets("t:VisualEffectAsset"), AssetDatabase.GUIDToAssetPath),
                path => File.Exists(OmniVfxCopyLedger.IoPath(OmniVfxCopyLedger.GetCopyPath(path))));
            Current.Orphaned.AddRange(OmniVfxCopyRefresher.FindOrphanedCopies());
            Changed?.Invoke();
            return Current;
        }

        private static void UpdateWhenIdle()
        {
            s_UpdateScheduled = false;
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                RequestUpdate();
                return;
            }

            Recount();
        }
    }
}
