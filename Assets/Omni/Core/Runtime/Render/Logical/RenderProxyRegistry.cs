using Omni;
using System.Collections.Generic;
using Omni.Core;
using Omni.Localization;
using TMPro;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 有限描画プロキシの現在状態です。プロキシは「隠す仕組み」ではなく「描く仕組み」なので、
    /// 対象が見えないときは<b>プロキシが実際に描かれているか</b>を確認する必要があります。
    /// </summary>
    public readonly struct RenderProxyDiagnostics
    {
        /// <summary>カリング用Boundsの上書きが有効な場合はtrueです。</summary>
        public readonly bool BoundsOverridden;

        /// <summary>上書きしたカリング用Boundsのワールド中心です。描画カメラの至近にあるはずです。</summary>
        public readonly global::UnityEngine.Vector3 CullingBoundsCenter;

        /// <summary>カリング用Boundsを同期した最後のフレームです。</summary>
        public readonly int LastSynchronizedFrame;

        /// <summary>元Rendererを抑制している場合はtrueです。未対応隔離のときだけtrueになります。</summary>
        public readonly bool SourceForceRenderingOff;

        /// <summary>有限描画経路が未対応として隔離している場合はtrueです。</summary>
        public readonly bool Unsupported;

        internal RenderProxyDiagnostics(
            bool boundsOverridden,global::UnityEngine.Vector3 cullingBoundsCenter,
            int lastSynchronizedFrame,bool sourceForceRenderingOff,bool unsupported)
        {
            this.BoundsOverridden=boundsOverridden;
            this.CullingBoundsCenter=cullingBoundsCenter;
            this.LastSynchronizedFrame=lastSynchronizedFrame;
            this.SourceForceRenderingOff=sourceForceRenderingOff;
            this.Unsupported=unsupported;
        }
    }
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "LogicalRenderProxyRegistry")]

    /// <summary>
    /// UnityネイティブCullingへ巨大Transformまたは巨大AABBを渡さないため、必要なRendererだけを
    /// 保存されない有限GameObjectへ置き換えるレジストリです。
    /// </summary>
    public static class RenderProxyRegistry
    {
        private sealed class ProxyRecord
        {
            internal Renderer Source;
            internal Collider[] Colliders;
            internal bool Unsupported;
            internal bool SourceForceRenderingOff;
            internal bool BoundsOverridden;
            internal global::UnityEngine.Vector3 AppliedWorldCenter;
            internal global::UnityEngine.Vector3 AppliedWorldExtent;
            internal Bounds AppliedWorldBounds;
            internal Bounds OriginalWorldBounds;
            internal bool OriginalWorldBoundsWasCustom;
            internal bool WorldBoundsOwnershipCaptured;
            internal bool ShadowPlaceholderAcquired;
            internal Omni.Logical.Transform ShadowLogical;
            internal global::UnityEngine.Vector3 ShadowPlaceholderPivot;
            internal int ShadowPlaceholderDepth;
            internal int LastSynchronizedFrame=-1;
        }

        /// <summary>影用の物理位置代理を所有する識別子です。他のpresentation ownerを奪いません。</summary>
        private static readonly object s_ShadowPlaceholderOwner=new object();

        /// <summary>影用の代理を保持しているレコード。Cameraごとの準備の最後に階層順で置き直します。</summary>
        private static readonly List<ProxyRecord> s_ShadowPlaceholderRecords=new();
        private static readonly System.Comparison<ProxyRecord> s_ShadowPlaceholderDepthOrder=
            (left,right)=>left.ShadowPlaceholderDepth.CompareTo(right.ShadowPlaceholderDepth);

        private sealed class ColliderRecord
        {
            internal bool Enabled;
            internal int ReferenceCount;
        }


        // カリング用Boundsのワールド半径です。カメラを中心に置くため、near clipより十分大きい
        // 必要があります（箱が丸ごとnearの内側に入るとカリングで落ちます）。
        private const float CullingBoundsWorldExtent=8.0f;

        // カメラがこの距離だけ動くまでBoundsを書き直しません。判定は必ずワールド単位で行います
        // （ローカル単位で比べると、lossyScaleが大きい対象で実質的に更新されなくなります）。
        private const float CullingBoundsResyncDistance=2.0f;

        // カリング用Boundsの中心をワールド原点から離せる上限です。
        //
        // Unityのソート距離はfloatで二乗されるため、中心の大きさが sqrt(float.MaxValue)≒1.8e19 を
        // 超えるとdistanceForSortがInfinityになり、Unityが
        // 「Invalid worldAABB. Object is too large or too far away from the origin.」を
        // 毎フレーム出します（対数モードでズームアウトすると実カメラ座標が1e19級まで離れ、
        // それをそのままBoundsの中心にしていたため実際に発生した）。IsFiniteの判定だけでは
        // floatの範囲内なので素通りしてしまうため、明示的にクランプします。
        // RadialObserverCulling.MaxCullingExtent が同じfloat32二乗の制約から1e18を選んでいるのに
        // 揃えます（二乗しても1e36で、float.MaxValueに対して十分な余裕があります）。
        private const float MaxCullingBoundsCenterMagnitude=1.0e18f;

        private static readonly Dictionary<Renderer,ProxyRecord> s_Records=new();
        private static readonly Dictionary<Collider,ColliderRecord> s_ColliderRecords=new();
        private static readonly Dictionary<Renderer,Omni.Logical.PhysicalSafetyResult> s_LastResults=new();
        // 警告判定のたびにGetComponentInParentを呼ばない。nullも負cacheとして保持し、
        // Hierarchy変更時はRestoreAll/RestoreMissingのcold pathで破棄する。
        private static readonly Dictionary<Renderer,Omni.Logical.Transform> s_Owners=new();
        private static readonly HashSet<string> s_UnsupportedDescriptions=new();
        /// <summary>
        /// <see cref="WarnIfNeutralizedButJudgedSafe"/>で警告済みのSceneです。対象ごとに
        /// 巨大な任意精度値とstack traceを生成すると、大量Sceneの初回Repaint自体を止めるため、
        /// Sceneごとの代表1件へ集約します。個別結果は<see cref="s_LastResults"/>に保持します。
        /// </summary>
        private static readonly HashSet<ulong> s_NeutralizedButSafeWarningScenes=new();

        /// <summary>現在カリング用Boundsを上書きしているRenderer数です。</summary>
        public static int ProxyCount
        {
            get
            {
                int count=0;
                foreach(ProxyRecord record in s_Records.Values)
                {
                    if(record.BoundsOverridden)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>現在隔離している未対応Renderer数です。</summary>
        public static int UnsupportedCount
        {
            get
            {
                int count=0;
                foreach(ProxyRecord record in s_Records.Values)
                {
                    if(record.Unsupported)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>未対応RendererまたはMaterialの説明です。</summary>
        public static IReadOnlyCollection<string> UnsupportedDescriptions=>s_UnsupportedDescriptions;

        /// <summary>
        /// 指定Rendererのカリング用Boundsを上書き中であればtrueです。
        /// この対象はUnityから見ると実際の描画位置と無関係な箱なので、Unity標準編集空間の
        /// 位置しきい値で非表示にしてはいけません（隠すと安全域外のコンテンツが全て消えます）。
        /// </summary>
        public static bool IsCullingBoundsOverridden(Renderer renderer)
        {
            return renderer!=null&&s_Records.TryGetValue(renderer,out ProxyRecord record)&&
                record.BoundsOverridden;
        }

        /// <summary>元Rendererを未対応隔離で隠し続ける必要がある場合はtrueです。</summary>
        public static bool IsSourceSuppressed(Renderer source)
        {
            return source!=null&&s_Records.TryGetValue(source,out ProxyRecord record)&&
                record.Unsupported;
        }

        /// <summary>
        /// BRG等の上位所有権を除いた、Proxyが復元すべきAuthoring側の抑止値を返します。
        /// </summary>
        internal static bool ResolveBaseForceRenderingOff(Renderer source,bool fallback)
        {
            return source!=null&&s_Records.TryGetValue(source,out ProxyRecord record)
                ? record.SourceForceRenderingOff
                : fallback;
        }

        /// <summary>永続所有権の解放時に、既存Proxyの復元値をAuthoring正本へ揃えます。</summary>
        internal static void RebaseForceRenderingOff(Renderer source,bool authoringValue)
        {
            if(source!=null&&s_Records.TryGetValue(source,out ProxyRecord record))
            {
                record.SourceForceRenderingOff=authoringValue;
            }
        }

        /// <summary>
        /// Rendererの論理AABBを評価し、安全域外なら有限プロキシを返します。
        /// 元RendererのTransform、Material、Scene、Prefabは変更しません。
        /// </summary>
        public static bool TryPrepare(
            Renderer source,Camera camera,in Omni.Logical.RenderPose pose,
            out Renderer renderTarget,out Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            Omni.Logical.PhysicalSafetyResult unused=default;
            return TryPrepareCore(
                source,camera,in pose,false,in unused,true,out renderTarget,out safetyResult);
        }

        /// <summary>Camera非依存段階で評価済みの安全性を再利用して有限プロキシを準備します。</summary>
        internal static bool TryPrepare(
            Renderer source,Camera camera,in Omni.Logical.RenderPose pose,
            in Omni.Logical.PhysicalSafetyResult precomputedSafety,
            out Renderer renderTarget,out Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            return TryPrepareCore(
                source,camera,in pose,true,in precomputedSafety,true,
                out renderTarget,out safetyResult);
        }

        /// <summary>
        /// Camera非依存Residentが安全域内と確定した対象を、巨大な任意精度AABBのout copyなしで
        /// 反映します。危険側は必ず従来のTryPrepareへ渡し、Material/Bounds検証を省略しません。
        /// </summary>
        internal static bool PrepareKnownSafe(
            Renderer source,
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.PhysicalSafetyResult safetyResult,
            bool warnIfNeutralizedButSafe)
        {
            if(source==null||!safetyResult.IsSafe)
            {
                return false;
            }

            s_LastResults[source]=safetyResult;
            if(warnIfNeutralizedButSafe)
            {
                WarnIfNeutralizedButJudgedSafe(source,in pose,in safetyResult);
            }
            Restore(source);
            return true;
        }

        /// <summary>Camera依存poseを中立化Transformとの矛盾として誤警告せず準備します。</summary>
        internal static bool TryPrepareCameraDependentPose(
            Renderer source,Camera camera,in Omni.Logical.RenderPose pose,
            out Renderer renderTarget,out Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            Omni.Logical.PhysicalSafetyResult unused=default;
            return TryPrepareCore(
                source,camera,in pose,false,in unused,false,
                out renderTarget,out safetyResult);
        }

        /// <summary>
        /// 旧cullingAnchorOffset引数を受け取る互換オーバーロードです。
        /// 引数は無視し、カメラ中心の有限プロキシBoundsへ委譲します。
        /// </summary>
        public static bool TryPrepare(
            Renderer source,Camera camera,in Omni.Logical.RenderPose pose,global::UnityEngine.Vector3 _legacyCullingAnchorOffset,
            out Renderer renderTarget,out Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            Omni.Logical.PhysicalSafetyResult unused=default;
            return TryPrepareCore(
                source,camera,in pose,false,in unused,true,out renderTarget,out safetyResult);
        }

        private static bool TryPrepareCore(
            Renderer source,Camera camera,in Omni.Logical.RenderPose pose,
            bool hasPrecomputedSafety,in Omni.Logical.PhysicalSafetyResult precomputedSafety,
            bool warnIfNeutralizedButSafe,
            out Renderer renderTarget,out Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            renderTarget=source;
            safetyResult=default;
            if(source==null||camera==null)
            {
                return false;
            }

            // Camera非依存段階で安全性を評価済みなら、その時点でMeshとBoundsの取得にも
            // 成功しています。ここで再取得すると、TextMeshProではCameraごとに文字Meshを
            // 再構築する経路へ入り得るため、未評価時だけlocal Boundsを取得します。
            Bounds localBounds=default;
            if(!hasPrecomputedSafety&&
               !TryGetMeshAndBounds(source,out Mesh _,out localBounds))
            {
                safetyResult=Omni.Logical.PhysicalSafety.Evaluate(
                    in pose,new Bounds(global::UnityEngine.Vector3.zero,global::UnityEngine.Vector3.one));
                if(safetyResult.IsSafe)
                {
                    Restore(source);
                    renderTarget=source;
                    s_LastResults[source]=safetyResult;
                    return true;
                }

                safetyResult=new Omni.Logical.PhysicalSafetyResult(
                    false,OmniL10n.Tr("{0} does not support the finite render proxy",source.GetType().Name),
                    safetyResult.Bounds,
                    safetyResult.Minimum,
                    safetyResult.Maximum);
                s_LastResults[source]=safetyResult;
                EnsureUnsupportedRecord(source,safetyResult.Reason);
                return false;
            }

            safetyResult=hasPrecomputedSafety
                ? precomputedSafety
                : Omni.Logical.PhysicalSafety.Evaluate(in pose,in localBounds);
            s_LastResults[source]=safetyResult;
            if(safetyResult.IsSafe)
            {
                if(warnIfNeutralizedButSafe)
                {
                    WarnIfNeutralizedButJudgedSafe(source,in pose,in safetyResult);
                }
                Restore(source);
                renderTarget=source;
                return true;
            }

            bool supportsPoseMaterials=SupportsPoseMaterials(source.sharedMaterials);
            if(!supportsPoseMaterials)
            {
                safetyResult=new Omni.Logical.PhysicalSafetyResult(
                    false,OmniL10n.Tr("The material does not support RadialTransform. Generate one explicitly via Omni Manager's Materials/Shaders."),
                    safetyResult.Bounds,
                    safetyResult.Minimum,
                    safetyResult.Maximum);
                s_LastResults[source]=safetyResult;
                EnsureUnsupportedRecord(source,safetyResult.Reason);
                return false;
            }

            if(source is not MeshRenderer)
            {
                EnsureUnsupportedRecord(source,safetyResult.Reason);
                return false;
            }

            // Indexed/Camera-scopeの保守BoundsはlocalBoundsを所有します。これを残したまま
            // world Bounds型のLogical Proxyが元状態を捕捉すると、カメラ中心の有限値を
            // Authoring正本と誤認し、Unity標準表示へ戻した後も対象が実位置へ戻りません。
            // 安全域外でProxy所有へ移る瞬間だけ先行ownerを復元し、通常の安全域内hot pathには
            // 追加処理を入れません。
            RadialRendererBoundsRegistry.Restore(source);

            // 元Rendererをそのまま描きます。forceRenderingOffは立てません——立てると
            // シーンビューのピッキングパスからも消え、クリック選択できなくなります。
            //
            // Bounds同期に失敗しても隠してはいけません（fail-open）。ここを
            // EnsureUnsupportedRecordへ回すと forceRenderingOff が立ち、しかもそれは
            // 「カリング全オフ（全表示）」でも解除されないため、対象が永久に消えます。
            ProxyRecord record=EnsureBoundsRecord(source);
            if(record!=null)
            {
                SynchronizeCullingBounds(record,camera,pose);
            }

            renderTarget=source;
            return true;
        }

        /// <summary>明示opt-in骨格のrootBone Bounds評価を使い、world Boundsだけを所有します。</summary>
        internal static bool TryPrepareFiniteSkinned(
            SkinnedMeshRenderer source, Camera camera, in Omni.Logical.PhysicalSafetyResult safety,
            out Renderer renderTarget)
        {
            renderTarget = source;
            if (source == null || camera == null ||
                !Omni.Logical.FiniteSkinnedPresentation.TryGetOwner(source, out _)) return false;
            s_LastResults[source] = safety;
            if (!SupportsPoseMaterials(source.sharedMaterials))
            {
                RejectFiniteSkinned(source, "The opted-in skin material does not support RadialTransform.");
                return false;
            }
            // Skinned localBoundsはrootBone空間です。Renderer GO逆変換のlocal overrideを所有しません。
            RadialRendererBoundsRegistry.Restore(source);
            ProxyRecord record = EnsureBoundsRecord(source);
            Omni.Logical.RenderPose.TryResolve(source.transform, out Omni.Logical.RenderPose skinPose);
            if (record == null || !SynchronizeCullingBounds(record, camera, skinPose))
            {
                RejectFiniteSkinned(source, "The opted-in skin could not apply finite world culling Bounds.");
                return false;
            }
            return true;
        }

        /// <summary>不成立の明示骨格経路を、誤った原点描画へfallbackさせず診断付きで隔離します。</summary>
        internal static void RejectFiniteSkinned(SkinnedMeshRenderer source, string reason)
        {
            if (source == null) return;
            s_LastResults[source] = new Omni.Logical.PhysicalSafetyResult(false, reason, default, default, default);
            EnsureUnsupportedRecord(source, reason);
        }

        /// <summary>直近の安全域判定を取得します。</summary>
        public static bool TryGetLastResult(
            Renderer source,out Omni.Logical.PhysicalSafetyResult result)
        {
            if(source!=null&&s_LastResults.TryGetValue(source,out result))
            {
                return true;
            }

            result=default;
            return false;
        }

        /// <summary>RendererのMeshアセットからローカルBoundsを取得します。</summary>
        public static bool TryGetLocalBounds(Renderer source,out Bounds localBounds)
        {
            return TryGetMeshAndBounds(source,out Mesh _,out localBounds);
        }

        /// <summary>指定元Rendererの一時状態を復元し、プロキシを破棄します。</summary>
        public static void Restore(Renderer source)
        {
            if(source==null||!s_Records.TryGetValue(source,out ProxyRecord record))
            {
                return;
            }

            RestoreRecord(record);
            s_Records.Remove(source);
        }

        /// <summary>全ての元状態を復元し、保存されないプロキシを破棄します。</summary>
        public static void RestoreAll()
        {
            var records=new List<ProxyRecord>(s_Records.Values);
            for(int i=0;i<records.Count;i++)
            {
                RestoreRecord(records[i]);
            }

            s_Records.Clear();
            s_ColliderRecords.Clear();
            s_LastResults.Clear();
            s_Owners.Clear();
            s_UnsupportedDescriptions.Clear();
            s_NeutralizedButSafeWarningScenes.Clear();
        }

        /// <summary>現在の収集対象から外れた元Rendererだけを復元します。</summary>
        /// <remarks>
        /// <see cref="s_LastResults"/> も同じ基準で捨てます。ここを掃除しないと、収集対象から
        /// 外れて<see cref="TryPrepare"/>が呼ばれなくなったRendererの判定が残り続け、
        /// Omni Debugパネルの「経路 / 理由 / 実距離」が<b>更新の止まった古い値を出し続けます</b>
        /// （エントリが在る限り「判定待ち」にもならないので、画面からは止まっていることが
        /// 分からない）。実際にこれで何度も誤った原因へ誘導されました。判定は毎フレーム
        /// <see cref="TryPrepare"/>が作り直すので、捨てても次のフレームで復活します。
        /// </remarks>
        public static void RestoreMissing(ISet<Renderer> activeSources)
        {
            var staleSources=new List<Renderer>();
            foreach(Renderer source in s_Records.Keys)
            {
                if(source==null||activeSources==null||!activeSources.Contains(source))
                {
                    staleSources.Add(source);
                }
            }

            for(int i=0;i<staleSources.Count;i++)
            {
                Renderer source=staleSources[i];
                if(s_Records.TryGetValue(source,out ProxyRecord record))
                {
                    RestoreRecord(record);
                    s_Records.Remove(source);
                }
            }

            var staleResults=new List<Renderer>();
            foreach(Renderer source in s_LastResults.Keys)
            {
                if(source==null||activeSources==null||!activeSources.Contains(source))
                {
                    staleResults.Add(source);
                }
            }

            for(int i=0;i<staleResults.Count;i++)
            {
                Renderer source=staleResults[i];
                s_LastResults.Remove(source);
                s_Owners.Remove(source);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            RestoreAll();
            Omni.Logical.PhysicalSafety.ResetDefaults();
        }

        /// <summary>
        /// カリング用Bounds上書き（＝「描く」経路）のレコードを用意します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>未対応隔離からの復帰をここで必ず解除します。</b>ここへ到達した時点で
        /// <see cref="TryPrepare"/> は既に「Materialは対応している」と判定して<b>描く</b>経路を
        /// 選んでいるので、以前の<see cref="EnsureUnsupportedRecord"/>が付けた
        /// <see cref="ProxyRecord.Unsupported"/>は過去の状態です。
        /// </para>
        /// <para>
        /// 以前は既存レコードをそのまま返していたため、このフラグが<b>二度と降りませんでした</b>。
        /// <see cref="IsSourceSuppressed"/>が真のままになり、
        /// <c>RadialGlobalRenderSystem.RestoreCameraScopedVisibility</c>が
        /// <c>forceRenderingOff</c>を戻さず、しかも追跡リストは無条件にクリアされ、
        /// <c>HideLogicalRendererForCamera</c>は既に<c>forceRenderingOff</c>が真の対象を
        /// 早期returnで飛ばすため再追跡もされません。結果、
        /// <b>安全域外の対象（直径8192m以上の球など）が永久に消え、ピッキングパスからも
        /// 外れて選択の輪郭すら出ない</b>状態になりました。マテリアルを正しく適用し直しても
        /// 直らないのは、レコード側が古い判定を握り続けていたためです。
        /// </para>
        /// <para>
        /// 安全域内へ戻った対象は<see cref="TryPrepare"/>が<see cref="Restore"/>を呼ぶので
        /// レコードごと消えますが、安全域外に留まる対象はその経路を通りません。
        /// つまりここが唯一の復帰点です。
        /// </para>
        /// </remarks>
        private static ProxyRecord EnsureBoundsRecord(Renderer source)
        {
            if(s_Records.TryGetValue(source,out ProxyRecord existing))
            {
                if(existing.Unsupported)
                {
                    existing.Unsupported=false;
                    RadialRendererSuppressionRegistry.RestoreTransient(
                        source,
                        existing.SourceForceRenderingOff);

                    // 診断文字列も一緒に落とします。残すとOmni Debugの
                    // 「未対応Renderer／Material」が解消済みの対象を挙げ続け、
                    // 原因調査を誤った方向へ誘導します。
                    string prefix=source.name+": ";
                    s_UnsupportedDescriptions.RemoveWhere(
                        description=>description.StartsWith(prefix,System.StringComparison.Ordinal));
                }

                return existing;
            }

            var record=new ProxyRecord
            {
                Source=source,
                Colliders=FindOwnedColliders(source),
                SourceForceRenderingOff=
                    RadialRendererSuppressionRegistry.ResolveBaseForceRenderingOff(
                        source,source.forceRenderingOff),
            };
            s_Records.Add(source,record);
            AcquireColliders(record.Colliders);
            return record;
        }

        private static void EnsureUnsupportedRecord(Renderer source,string reason)
        {
            // 記録は毎フレーム行います。下のContainsKeyで抜けるのは「隔離済みだから」であって
            // 「隠していないから」ではないため、ここで返すと隔離中の件数が0に見えてしまいます。
            Omni.Logical.OmniCullingDebug.NoteHidden(source,Omni.Logical.OmniHideLayer.Unsupported);
            if(s_Records.TryGetValue(source,out ProxyRecord existing))
            {
                // 直前まで有限Boundsを使って描いていた対象も、Materialが未対応へ変わった瞬間に
                // 隔離へ遷移させます。レコードがあることは「既に隔離済み」を意味しません。
                existing.Unsupported=true;
                source.forceRenderingOff=true;
                string existingPrefix=source.name+": ";
                s_UnsupportedDescriptions.RemoveWhere(
                    description=>description.StartsWith(existingPrefix,System.StringComparison.Ordinal));
                s_UnsupportedDescriptions.Add($"{source.name}: {reason}");
                return;
            }

            var record=new ProxyRecord
            {
                Source=source,
                Colliders=FindOwnedColliders(source),
                Unsupported=true,
                SourceForceRenderingOff=
                    RadialRendererSuppressionRegistry.ResolveBaseForceRenderingOff(
                        source,source.forceRenderingOff),
            };
            s_Records.Add(source,record);
            AcquireColliders(record.Colliders);
            source.forceRenderingOff=true;
            s_UnsupportedDescriptions.Add($"{source.name}: {reason}");
        }

        /// <summary>
        /// 元Rendererのカリング用Boundsを、描画カメラを包む有限の箱へ同期します。
        /// </summary>
        /// <remarks>
        /// 安全域外の対象は頂点シェーダーで論理位置を再構成するため、UnityのAABBを
        /// カメラ中心の有限箱へ差し替え、CPU標準カリングから欠落しないようにします。
        /// </remarks>
        private static bool SynchronizeCullingBounds(
            ProxyRecord record,Camera camera,in Omni.Logical.RenderPose pose)
        {
            if(record.Source is not MeshRenderer && record.Source is not SkinnedMeshRenderer)
            {
                return false;
            }

            global::UnityEngine.Vector3 cameraPosition=camera.transform.position;
            if(!IsFinite(cameraPosition))
            {
                return false;
            }

            // 原点から極端に離れた位置へBoundsを置くとUnityがworldAABBごと拒否するため、
            // 有効な範囲へ丸めます。ここまで離れるとカメラへの追従精度より
            // 「有効なBoundsを渡し続けること」が優先です。
            global::UnityEngine.Vector3 boundsCenter=ClampToCullingBoundsRange(cameraPosition);
            global::UnityEngine.Vector3 worldExtent=ResolveWorldExtent();
            var desiredWorldBounds=new Bounds(boundsCenter,worldExtent*2.0f);
            // 影を落とす追加ライト(Spot/Point)は光の錐台でcasterをカリングします。カメラ中心の箱だけだと、
            // 実位置(camera + 相対位置)にあるcasterが落ちるので、その物理位置の箱も和集合へ含めます(SHADOW-HUGE-001)。
            bool shadowedAdditionalLights=Omni.RadialGlobalRenderSystem.HasShadowedAdditionalLightForBounds();
            bool hasPhysicalPivot=false;
            global::UnityEngine.Vector3 physicalPivot=default;
            if(shadowedAdditionalLights&&
                Omni.Logical.RenderPose.TryResolve(camera.transform,out Omni.Logical.RenderPose cameraPose)&&
                Omni.Logical.Position3.TryDifference(pose.Position,cameraPose.Position,out Omni.Logical.Vector3 relative)&&
                relative.TryToFloat3(out Unity.Mathematics.float3 relativeFloat))
            {
                var physicalCenter=cameraPosition+new global::UnityEngine.Vector3(relativeFloat.x,relativeFloat.y,relativeFloat.z);
                if(IsFinite(physicalCenter)&&
                    Mathf.Max(Mathf.Abs(physicalCenter.x),Mathf.Max(Mathf.Abs(physicalCenter.y),Mathf.Abs(physicalCenter.z)))<=MaxCullingBoundsCenterMagnitude)
                {
                    // 元のRenderer境界の広がり(最低でも既定半径)を持たせます。
                    global::UnityEngine.Vector3 physicalExtent=worldExtent;
                    if(record.WorldBoundsOwnershipCaptured&&IsFinite(record.OriginalWorldBounds.extents))
                    {
                        physicalExtent=global::UnityEngine.Vector3.Max(worldExtent,record.OriginalWorldBounds.extents);
                    }
                    desiredWorldBounds.Encapsulate(new Bounds(physicalCenter,physicalExtent*2.0f));
                    hasPhysicalPivot=true;
                    physicalPivot=physicalCenter;
                }
            }
            if(!IsFinite(desiredWorldBounds.center)||!IsFinite(desiredWorldBounds.extents))
            {
                return false;
            }

            // 追加ライトの影のcaster culling（CullingResults.GetShadowCasterBounds）は、Renderer.boundsのworld
            // custom Boundsも、巨大なlocalBoundsも参照せず、Unity Transformの位置から作ったAABBを使います
            // （実測: customを6000mにしても、Transformが代理位置のままだと影のcasterが0件）。影を落とす追加ライトが
            // あるMeshRendererだけは、Unity Transformを描画Cameraの物理位置（camera + 相対位置）へ代理として置き、
            // localBoundsで保守Boundsを渡します。描画はLogicalのpacketで行うため、Transformの代理位置は描画位置に影響しません。
            // 安全域内の対象はTransformが実値なので代理を持ちません（Transform側も代理を適用しません）。
            if(shadowedAdditionalLights&&hasPhysicalPivot&&record.Source is MeshRenderer&&
                record.Source.TryGetComponent(out Omni.Logical.Transform shadowLogical)&&
                shadowLogical.IsPoseNeutralizedForFiniteProxy)
            {
                if(record.BoundsOverridden&&record.WorldBoundsOwnershipCaptured)
                {
                    RestoreWorldBoundsOwnership(
                        record.Source,
                        in record.OriginalWorldBounds,
                        record.OriginalWorldBoundsWasCustom);
                    record.WorldBoundsOwnershipCaptured=false;
                    record.BoundsOverridden=false;
                }

                if(shadowLogical.TryAcquirePresentationPlaceholder(s_ShadowPlaceholderOwner,physicalPivot))
                {
                    if(!record.ShadowPlaceholderAcquired)
                    {
                        record.ShadowPlaceholderAcquired=true;
                        s_ShadowPlaceholderRecords.Add(record);
                    }
                    record.ShadowLogical=shadowLogical;
                    record.ShadowPlaceholderPivot=physicalPivot;
                    if(RadialRendererBoundsRegistry.TryApply(record.Source,in desiredWorldBounds))
                    {
                        record.LastSynchronizedFrame=Time.renderedFrameCount;
                        return true;
                    }
                }
            }
            else
            {
                ReleaseShadowPlaceholder(record);
            }

            // カメラがResyncDistance以内にとどまっている間は書き直しません。判定は必ず
            // ワールド単位で行います。ローカル距離としきい値を比べると、lossyScaleが大きい対象で
            // 「ローカルで2」が「ワールドで数千m」を意味し、カメラが動いてもBoundsが更新されず
            // 置き去りになって対象が錐台から外れます。中心と固定半径を同時に比較します。
            if(record.BoundsOverridden&&
                (record.AppliedWorldCenter-boundsCenter).sqrMagnitude<=
                    CullingBoundsResyncDistance*CullingBoundsResyncDistance&&
                (record.AppliedWorldExtent-worldExtent).sqrMagnitude<=
                    CullingBoundsResyncDistance*CullingBoundsResyncDistance&&
                BoundsContainsBounds(record.Source.bounds,in desiredWorldBounds))
            {
                record.LastSynchronizedFrame=Time.renderedFrameCount;
                return true;
            }

            if(!record.WorldBoundsOwnershipCaptured)
            {
                CaptureWorldBoundsOwnership(
                    record.Source,
                    out record.OriginalWorldBounds,
                    out record.OriginalWorldBoundsWasCustom);
                record.WorldBoundsOwnershipCaptured=true;
            }

            // 巨大TransformではInverseTransformPointでworld中心をlocalへ落とすと、
            // 1e12位置・1e9 scale程度でも数十km単位の丸め誤差になります。
            // Renderer.boundsのworld-space custom BoundsならTransform精度から独立し、
            // Unity native cullingへ意図したカメラ中心AABBをそのまま渡せます。
            record.Source.bounds=desiredWorldBounds;
            Bounds appliedWorldBounds=record.Source.bounds;
            if(!BoundsContainsBounds(in appliedWorldBounds,in desiredWorldBounds))
            {
                RestoreWorldBoundsOwnership(
                    record.Source,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
                record.WorldBoundsOwnershipCaptured=false;
                record.BoundsOverridden=false;
                return false;
            }

            record.AppliedWorldCenter=boundsCenter;
            record.AppliedWorldExtent=worldExtent;
            record.AppliedWorldBounds=desiredWorldBounds;
            record.BoundsOverridden=true;
            record.LastSynchronizedFrame=Time.renderedFrameCount;
            return true;
        }

        /// <summary>
        /// カメラ中心を包む、有限かつ等方なBounds半径を返します。
        /// </summary>
        private static global::UnityEngine.Vector3 ResolveWorldExtent()
        {
            float extent=CullingBoundsWorldExtent;
            return new global::UnityEngine.Vector3(extent,extent,extent);
        }

        /// <summary>
        /// カリング用Boundsの中心を、Unityが受け付ける範囲へ方向を保ったまま丸めます。
        /// </summary>
        /// <remarks>
        /// 大きさの判定に<see cref="global::UnityEngine.Vector3.magnitude"/>や<see cref="global::UnityEngine.Vector3.sqrMagnitude"/>を
        /// 使ってはいけません。1e19級の入力では二乗した時点でfloatが溢れ、判定自体が
        /// Infinityになります。最大成分だけを見て一様に縮めることで、二乗を経由せずに
        /// 方向を保ったまま丸めます。
        /// </remarks>
        private static global::UnityEngine.Vector3 ClampToCullingBoundsRange(global::UnityEngine.Vector3 value)
        {
            float maxComponent=Mathf.Max(
                Mathf.Abs(value.x),Mathf.Max(Mathf.Abs(value.y),Mathf.Abs(value.z)));
            if(!float.IsFinite(maxComponent)||maxComponent<=MaxCullingBoundsCenterMagnitude)
            {
                return value;
            }

            return value*(MaxCullingBoundsCenterMagnitude/maxComponent);
        }

        /// <summary>
        /// ワールド半径<paramref name="worldExtent"/>に相当するローカル半径を返します。
        /// </summary>
        private static global::UnityEngine.Vector3 ResolveLocalExtents(global::UnityEngine.Transform target,global::UnityEngine.Vector3 worldExtent)
        {
            global::UnityEngine.Vector3 lossyScale=target.lossyScale;
            return new global::UnityEngine.Vector3(
                ResolveLocalExtent(lossyScale.x,worldExtent.x),
                ResolveLocalExtent(lossyScale.y,worldExtent.y),
                ResolveLocalExtent(lossyScale.z,worldExtent.z));
        }

        // lossyScaleがこの値未満の軸は、除算すると極端に巨大なローカル半径になり得ます。
        // LogicalTransformが安全域外で精度を落とした実値をUnity Transformへ書くようになった
        // ことで、scaleが真にゼロに近い対象がこの経路へ到達し得るようになりました（以前は
        // 中立化により常に1でした）。除算をやめてworldExtentをそのまま返すと、実際の
        // lossyScaleを掛け戻したときのワールド半径が意図よりnaメートル級まで潰れてしまうため、
        // 下限でクランプして除算します（誤差は残りますが、桁で見て意図した大きさへ近づきます）。
        private const float MinimumUsableLossyScale=1.0e-6f;

        private static float ResolveLocalExtent(float scale,float worldExtent)
        {
            float magnitude=Mathf.Abs(scale);
            if(!float.IsFinite(magnitude))
            {
                return worldExtent;
            }

            return worldExtent/Mathf.Max(magnitude,MinimumUsableLossyScale);
        }

        /// <summary>
        /// 選択対象の診断用に、有限描画プロキシの現在状態を返します。
        /// プロキシ経路の対象が見えないとき、「同期が止まっている」「プロキシがカメラの至近にいない」
        /// 「元Rendererだけ抑制されてプロキシが無い」を切り分けるために使います。
        /// </summary>
        public static bool TryGetProxyDiagnostics(
            Renderer source,out Omni.Logical.RenderProxyDiagnostics diagnostics)
        {
            if(source==null||!s_Records.TryGetValue(source,out ProxyRecord record))
            {
                diagnostics=default;
                return false;
            }

            diagnostics=new Omni.Logical.RenderProxyDiagnostics(
                record.BoundsOverridden,
                record.BoundsOverridden ? record.AppliedWorldCenter : global::UnityEngine.Vector3.zero,
                record.LastSynchronizedFrame,
                source.forceRenderingOff,
                record.Unsupported);
            return true;
        }

        private static bool TryGetMeshAndBounds(
            Renderer source,out Mesh mesh,out Bounds localBounds)
        {
            mesh=null;
            localBounds=default;
            if(source is not MeshRenderer)
            {
                return false;
            }

            MeshFilter meshFilter=source.GetComponent<MeshFilter>();
            if(meshFilter!=null&&meshFilter.sharedMesh!=null)
            {
                mesh=meshFilter.sharedMesh;
                localBounds=mesh.bounds;
                return true;
            }

            TextMeshPro text=source.GetComponent<TextMeshPro>();
            if(text==null)
            {
                return false;
            }

            mesh=text.mesh;
            // TMPの生成済みMeshはCameraに依存しません。Camera callbackのたびに
            // ForceMeshUpdateすると、大量ラベル×Camera数の同期再生成になってEditorを
            // 数分間GameView.Repaintへ拘束します。未生成またはdirty時だけ一度更新します。
            if(mesh==null||mesh.vertexCount==0||text.havePropertiesChanged)
            {
                text.ForceMeshUpdate(ignoreActiveState:true,forceTextReparsing:false);
                mesh=text.mesh;
            }
            if(mesh==null)
            {
                return false;
            }

            localBounds=mesh.bounds;
            return true;
        }

        private static Collider[] FindOwnedColliders(Renderer source)
        {
            Omni.Logical.Transform logicalOwner=source.GetComponentInParent<Omni.Logical.Transform>(true);
            if(logicalOwner!=null)
            {
                return logicalOwner.GetComponentsInChildren<Collider>(true);
            }

            return source.GetComponents<Collider>();
        }

        /// <summary>
        /// 「Unity Transformは中立化されているのに、安全域判定は安全域内と言っている」という
        /// 定義上あり得ない矛盾を検出して警告します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 中立化（<see cref="Omni.Logical.Transform.IsPoseNeutralizedForFiniteProxy"/>）は
        /// 「安全域を超えたのでUnity Transformへ実値を書けない」という判断です。その対象を
        /// 安全域<b>内</b>と判定するのは、姿勢の解決が壊れている（原点へ潰れている等）ことを
        /// 意味します。こうなると<see cref="TryPrepare"/>は<see cref="Restore"/>を呼んで
        /// カリングBoundsの上書きをやめるため、対象は中立化されたTransform（原点・スケール1）の
        /// まま素の経路で描かれ、<b>原点付近の極小オブジェクトになって事実上見えなくなります</b>。
        /// </para>
        /// <para>
        /// 2026-08に「直径8192m以上の球が対数Scene Viewで表示されない」という不具合を追った際、
        /// この状態（Omni Debugの「Bounds上書き」が0のまま）に至っていながら、どの経路で
        /// 消えているのかを特定できず何時間も費やしました。症状から経路を推測すると必ず外れます。
        /// 次に同じことが起きたときに、この1行で経路を確定できるようにするための検知です。
        /// </para>
        /// <para>
        /// Sceneごとの代表1件だけをstack traceなしで警告します。対象ごとの警告文字列生成は
        /// CameraCombinationVerificationのような大量SceneでGameView.Repaintを数分止めます。
        /// </para>
        /// </remarks>
        private static void WarnIfNeutralizedButJudgedSafe(
            Renderer source,in Omni.Logical.RenderPose pose,in Omni.Logical.PhysicalSafetyResult safetyResult)
        {
            if(!s_Owners.TryGetValue(source,out Omni.Logical.Transform logical))
            {
                logical=source.GetComponentInParent<Omni.Logical.Transform>(true);
                s_Owners[source]=logical;
            }
            ulong sceneHandle=source.gameObject.scene.handle.GetRawData();
            if(logical==null||!logical.IsPoseNeutralizedForFiniteProxy||
                !s_NeutralizedButSafeWarningScenes.Add(sceneHandle))
            {
                return;
            }

            pose.TryGetWorldPosition(out Omni.Logical.Position3 worldPosition);
            string message=OmniL10n.Tr(
                    "[Omni] '{0}''s Unity Transform is neutralized (meaning it was judged to be outside " +
                    "the real-coordinate sphere (object)), yet the real-coordinate sphere (object) check " +
                    "returned \"inside the real-coordinate sphere (object)\". Pose resolution is broken. " +
                    "In this state the culling Bounds are not overridden, and the target is drawn as a " +
                    "tiny object near the origin, effectively invisible.\n" +
                    "  Resolved logical world position: {1} (PrecisionGuaranteed={2})\n" +
                    "  Evaluated AABB: min={3} max={4}\n" +
                    "  Real-coordinate sphere (object): ±{5:G9}m / Generation={6}\n" +
                    "  To recover, either rewrite the target's LogicalTransform values in the Inspector " +
                    "(this advances the generation number and invalidates memoization), or reopen the scene.",
                    source.name, worldPosition, pose.PrecisionGuaranteed, safetyResult.Minimum,
                    safetyResult.Maximum, Omni.Logical.PhysicalSafety.Limit, Omni.Logical.Transform.Generation);
            Debug.LogFormat(LogType.Warning,LogOption.NoStacktrace,source,"{0}",message);
        }

        private static bool SupportsPoseMaterials(Material[] materials)
        {
            if(materials==null||materials.Length==0)
            {
                return false;
            }

            for(int i=0;i<materials.Length;i++)
            {
                Material material=materials[i];
                if(material!=null&&!RadialMaterialContract.DeclaresRadialTransform(material))
                {
                    return false;
                }
            }

            return true;
        }

        private static void AcquireColliders(Collider[] colliders)
        {
            if(colliders==null)
            {
                return;
            }

            for(int i=0;i<colliders.Length;i++)
            {
                Collider collider=colliders[i];
                if(collider==null)
                {
                    continue;
                }

                if(!s_ColliderRecords.TryGetValue(collider,out ColliderRecord state))
                {
                    state=new ColliderRecord
                    {
                        Enabled=collider.enabled,
                    };
                    s_ColliderRecords.Add(collider,state);
                }

                state.ReferenceCount++;
                collider.enabled=false;
            }
        }

        private static void ReleaseColliders(Collider[] colliders)
        {
            if(colliders==null)
            {
                return;
            }

            for(int i=0;i<colliders.Length;i++)
            {
                Collider collider=colliders[i];
                if(collider==null||!s_ColliderRecords.TryGetValue(collider,out ColliderRecord state))
                {
                    continue;
                }

                state.ReferenceCount--;
                if(state.ReferenceCount>0)
                {
                    continue;
                }

                collider.enabled=state.Enabled;
                s_ColliderRecords.Remove(collider);
            }
        }

        private static void RestoreRecord(ProxyRecord record)
        {
            if(record.Source!=null)
            {
                RadialRendererSuppressionRegistry.RestoreTransient(
                    record.Source,
                    record.SourceForceRenderingOff);

                if(record.BoundsOverridden&&
                    (record.Source is MeshRenderer || record.Source is SkinnedMeshRenderer)&&
                    record.WorldBoundsOwnershipCaptured&&
                    record.Source.bounds.Equals(record.AppliedWorldBounds))
                {
                    RestoreWorldBoundsOwnership(
                        record.Source,
                        in record.OriginalWorldBounds,
                        record.OriginalWorldBoundsWasCustom);
                }
            }

            record.BoundsOverridden=false;
            record.WorldBoundsOwnershipCaptured=false;
            // 代理を残すと、Scene保存やRadial解除の後もUnity Transformがcamera相対の値のまま残ります。
            ReleaseShadowPlaceholder(record);
            ReleaseColliders(record.Colliders);
        }

        private static void ReleaseShadowPlaceholder(ProxyRecord record)
        {
            if(!record.ShadowPlaceholderAcquired)
            {
                return;
            }

            record.ShadowPlaceholderAcquired=false;
            s_ShadowPlaceholderRecords.Remove(record);
            if(record.ShadowLogical!=null)
            {
                record.ShadowLogical.TryReleasePresentationPlaceholder(s_ShadowPlaceholderOwner);
            }
            record.ShadowLogical=null;
        }

        /// <summary>
        /// 現Cameraの準備で置いた影用の代理を、階層の浅い順に確かめて置き直します。
        /// </summary>
        /// <remarks>
        /// 代理はworld位置で指定しますが、Unityの子Transformは親の代理が後から動くと一緒にずれます。
        /// 準備の順序は階層順ではないため、複数Cameraや移動中は子のcasterが親の移動量だけ外れていました。
        /// 浅い順に処理すると、各対象を確かめる時点で祖先の位置が確定しています。
        /// </remarks>
        internal static void ReassertShadowPlaceholders()
        {
            if(s_ShadowPlaceholderRecords.Count==0)
            {
                return;
            }

            for(int i=0;i<s_ShadowPlaceholderRecords.Count;i++)
            {
                ProxyRecord record=s_ShadowPlaceholderRecords[i];
                int depth=0;
                if(record.ShadowLogical!=null)
                {
                    for(global::UnityEngine.Transform t=record.ShadowLogical.transform.parent;t!=null;t=t.parent)
                    {
                        depth++;
                    }
                }
                record.ShadowPlaceholderDepth=depth;
            }
            s_ShadowPlaceholderRecords.Sort(s_ShadowPlaceholderDepthOrder);

            for(int i=0;i<s_ShadowPlaceholderRecords.Count;i++)
            {
                ProxyRecord record=s_ShadowPlaceholderRecords[i];
                Omni.Logical.Transform logical=record.ShadowLogical;
                if(logical!=null&&logical.IsPresentationPlaceholderOwnedBy(s_ShadowPlaceholderOwner)&&
                    !logical.IsPresentationPlaceholderApplied())
                {
                    logical.TryAcquirePresentationPlaceholder(s_ShadowPlaceholderOwner,record.ShadowPlaceholderPivot);
                }
            }
        }

        private static void CaptureWorldBoundsOwnership(
            Renderer renderer,out Bounds originalWorldBounds,
            out bool originalWorldBoundsWasCustom)
        {
            originalWorldBounds=renderer.bounds;
            renderer.ResetBounds();
            Bounds nativeWorldBounds=renderer.bounds;
            originalWorldBoundsWasCustom=!originalWorldBounds.Equals(nativeWorldBounds);
            if(originalWorldBoundsWasCustom)
            {
                renderer.bounds=originalWorldBounds;
            }
        }

        private static void RestoreWorldBoundsOwnership(
            Renderer renderer,in Bounds originalWorldBounds,
            bool originalWorldBoundsWasCustom)
        {
            if(originalWorldBoundsWasCustom)
            {
                renderer.bounds=originalWorldBounds;
            }
            else
            {
                renderer.ResetBounds();
            }
        }

        private static bool BoundsContainsBounds(
            in Bounds container,in Bounds content)
        {
            if(!IsFinite(container.center)||!IsFinite(container.extents))
            {
                return false;
            }

            global::UnityEngine.Vector3 containerMinimum=container.min;
            global::UnityEngine.Vector3 containerMaximum=container.max;
            global::UnityEngine.Vector3 contentMinimum=content.min;
            global::UnityEngine.Vector3 contentMaximum=content.max;
            return containerMinimum.x<=contentMinimum.x&&
                containerMinimum.y<=contentMinimum.y&&
                containerMinimum.z<=contentMinimum.z&&
                containerMaximum.x>=contentMaximum.x&&
                containerMaximum.y>=contentMaximum.y&&
                containerMaximum.z>=contentMaximum.z;
        }

        private static bool IsFinite(global::UnityEngine.Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
