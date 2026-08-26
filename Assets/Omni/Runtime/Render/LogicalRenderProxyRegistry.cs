using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Localization;
using TMPro;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 有限描画プロキシの現在状態です。プロキシは「隠す仕組み」ではなく「描く仕組み」なので、
    /// 対象が見えないときは<b>プロキシが実際に描かれているか</b>を確認する必要があります。
    /// </summary>
    public readonly struct LogicalRenderProxyDiagnostics
    {
        /// <summary>カリング用Boundsの上書きが有効な場合はtrueです。</summary>
        public readonly bool BoundsOverridden;

        /// <summary>上書きしたカリング用Boundsのワールド中心です。描画カメラの至近にあるはずです。</summary>
        public readonly Vector3 CullingBoundsCenter;

        /// <summary>カリング用Boundsを同期した最後のフレームです。</summary>
        public readonly int LastSynchronizedFrame;

        /// <summary>元Rendererを抑制している場合はtrueです。未対応隔離のときだけtrueになります。</summary>
        public readonly bool SourceForceRenderingOff;

        /// <summary>有限描画経路が未対応として隔離している場合はtrueです。</summary>
        public readonly bool Unsupported;

        internal LogicalRenderProxyDiagnostics(
            bool boundsOverridden,Vector3 cullingBoundsCenter,
            int lastSynchronizedFrame,bool sourceForceRenderingOff,bool unsupported)
        {
            this.BoundsOverridden=boundsOverridden;
            this.CullingBoundsCenter=cullingBoundsCenter;
            this.LastSynchronizedFrame=lastSynchronizedFrame;
            this.SourceForceRenderingOff=sourceForceRenderingOff;
            this.Unsupported=unsupported;
        }
    }

    /// <summary>
    /// UnityネイティブCullingへ巨大Transformまたは巨大AABBを渡さないため、必要なRendererだけを
    /// 保存されない有限GameObjectへ置き換えるレジストリです。
    /// </summary>
    public static class LogicalRenderProxyRegistry
    {
        private sealed class ProxyRecord
        {
            internal Renderer Source;
            internal Collider[] Colliders;
            internal bool Unsupported;
            internal bool SourceForceRenderingOff;
            internal bool BoundsOverridden;
            internal Vector3 AppliedWorldCenter;
            internal Vector3 AppliedWorldExtent;
            internal int LastSynchronizedFrame=-1;
        }

        private sealed class ColliderRecord
        {
            internal bool Enabled;
            internal int ReferenceCount;
        }

        private const string UseRadialTransformProperty="_RadialGlobal_UseRadialTransform";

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
        private static readonly Dictionary<Renderer,LogicalPhysicalSafetyResult> s_LastResults=new();
        private static readonly HashSet<string> s_UnsupportedDescriptions=new();
        /// <summary>
        /// <see cref="WarnIfNeutralizedButJudgedSafe"/>で警告済みの対象です。毎フレーム出すと
        /// Consoleが埋まるため、対象ごとに1回へ抑制します。
        /// </summary>
        private static readonly HashSet<Renderer> s_NeutralizedButSafeWarnings=new();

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
        /// Rendererの論理AABBを評価し、安全域外なら有限プロキシを返します。
        /// 元RendererのTransform、Material、Scene、Prefabは変更しません。
        /// </summary>
        public static bool TryPrepare(
            Renderer source,Camera camera,in LogicalRenderPose pose,
            out Renderer renderTarget,out LogicalPhysicalSafetyResult safetyResult)
        {
            return TryPrepare(source,camera,in pose,Vector3.zero,out renderTarget,out safetyResult);
        }

        /// <summary>
        /// <paramref name="cullingAnchorOffset"/>を受け取るオーバーロードです。
        /// </summary>
        /// <remarks>
        /// カメラ追従Bounds（安全域外対象のカリング用Bounds）は「カメラを中心にした箱へ
        /// 差し替えて必ず描画機会を得られるようにする」ものですが、判定に使われる
        /// カリング行列の頂点は<c>camera.transform.position</c>そのものではなく
        /// <c>camera.transform.position + cullingAnchorOffset</c>（論理Scene View広域錐台の
        /// 頂点、<see cref="RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset"/>
        /// 参照）です。<paramref name="cullingAnchorOffset"/>を無視して箱の
        /// 中心をカメラ位置だけに置くと、物理ピボットが原点へ固定されている間
        /// （安全域の外）は箱が頂点まで届かず、視点の向きだけで内外判定が反転します
        /// （実機で確認済みの不具合）。箱の半径をこのオフセットぶんだけ広げることで、頂点を常に内側へ含めます。
        /// </remarks>
        public static bool TryPrepare(
            Renderer source,Camera camera,in LogicalRenderPose pose,Vector3 cullingAnchorOffset,
            out Renderer renderTarget,out LogicalPhysicalSafetyResult safetyResult)
        {
            renderTarget=source;
            safetyResult=default;
            if(source==null||camera==null)
            {
                return false;
            }

            if(!TryGetMeshAndBounds(source,out Mesh _,out Bounds localBounds))
            {
                safetyResult=LogicalPhysicalSafety.Evaluate(
                    in pose,new Bounds(Vector3.zero,Vector3.one));
                if(safetyResult.IsSafe)
                {
                    Restore(source);
                    renderTarget=source;
                    s_LastResults[source]=safetyResult;
                    return true;
                }

                safetyResult=new LogicalPhysicalSafetyResult(
                    false,OmniL10n.Tr("{0} does not support the finite render proxy",source.GetType().Name),
                    safetyResult.LogicalBounds,
                    safetyResult.Minimum,
                    safetyResult.Maximum);
                s_LastResults[source]=safetyResult;
                EnsureUnsupportedRecord(source,safetyResult.Reason);
                return false;
            }

            safetyResult=LogicalPhysicalSafety.Evaluate(in pose,in localBounds);
            s_LastResults[source]=safetyResult;
            if(safetyResult.IsSafe)
            {
                WarnIfNeutralizedButJudgedSafe(source,in pose,in safetyResult);
                Restore(source);
                renderTarget=source;
                return true;
            }

            if(!SupportsLogicalPoseMaterials(source.sharedMaterials))
            {
                safetyResult=new LogicalPhysicalSafetyResult(
                    false,OmniL10n.Tr("The material does not support RadialTransform. Generate one explicitly via Omni Manager's Materials/Shaders."),
                    safetyResult.LogicalBounds,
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

            // 元Rendererをそのまま描きます。forceRenderingOffは立てません——立てると
            // シーンビューのピッキングパスからも消え、クリック選択できなくなります。
            //
            // Bounds同期に失敗しても隠してはいけません（fail-open）。ここを
            // EnsureUnsupportedRecordへ回すと forceRenderingOff が立ち、しかもそれは
            // 「カリング全オフ（全表示）」でも解除されないため、対象が永久に消えます。
            ProxyRecord record=EnsureBoundsRecord(source);
            if(record!=null)
            {
                SynchronizeCullingBounds(record,camera,cullingAnchorOffset);
            }

            renderTarget=source;
            return true;
        }

        /// <summary>直近の安全域判定を取得します。</summary>
        public static bool TryGetLastResult(
            Renderer source,out LogicalPhysicalSafetyResult result)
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
            s_UnsupportedDescriptions.Clear();
            s_NeutralizedButSafeWarnings.Clear();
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
                s_LastResults.Remove(staleResults[i]);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            RestoreAll();
            LogicalPhysicalSafety.ResetDefaults();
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
                    source.forceRenderingOff=existing.SourceForceRenderingOff;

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
                SourceForceRenderingOff=source.forceRenderingOff,
            };
            s_Records.Add(source,record);
            AcquireColliders(record.Colliders);
            return record;
        }

        private static void EnsureUnsupportedRecord(Renderer source,string reason)
        {
            // 記録は毎フレーム行います。下のContainsKeyで抜けるのは「隔離済みだから」であって
            // 「隠していないから」ではないため、ここで返すと隔離中の件数が0に見えてしまいます。
            OmniCullingDebug.NoteHidden(source,OmniHideLayer.Unsupported);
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
                SourceForceRenderingOff=source.forceRenderingOff,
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
        /// <para>
        /// 安全域外の対象は、Unityから見たAABBが実際に描かれる場所と無関係です（頂点シェーダーが
        /// MPBの仮数＋指数から真の位置を再構成するため）。そのままではCPU錐台カリングが意味を
        /// 持たないので、カメラを中心にした箱へ差し替えて必ず描画機会を得られるようにします。
        /// <see cref="Renderer.localBounds"/> はローカル空間なので、親に残る変換を
        /// <see cref="Transform.InverseTransformPoint"/> で吸収します。
        /// </para>
        /// <para>
        /// <b>箱の半径は<paramref name="cullingAnchorOffset"/>ぶんだけ広げます。</b>
        /// 判定に使われるカリング行列の頂点は<c>camera.transform.position</c>そのものではなく
        /// <c>camera.transform.position + cullingAnchorOffset</c>です（物理ピボットが原点へ
        /// 固定されている間、両者は一致しません）。半径を固定のまま中心をカメラへ置くだけでは、
        /// 頂点が箱の外にはみ出し得るため、視点の向きだけで内外判定が反転していました
        /// （実機で確認済みの不具合）。
        /// </para>
        /// </remarks>
        private static bool SynchronizeCullingBounds(
            ProxyRecord record,Camera camera,Vector3 cullingAnchorOffset)
        {
            if(record.Source is not MeshRenderer meshRenderer)
            {
                return false;
            }

            Vector3 cameraPosition=camera.transform.position;
            if(!IsFinite(cameraPosition)||!IsFinite(cullingAnchorOffset))
            {
                return false;
            }

            // 原点から極端に離れた位置へBoundsを置くとUnityがworldAABBごと拒否するため、
            // 有効な範囲へ丸めます。ここまで離れるとカメラへの追従精度より
            // 「有効なBoundsを渡し続けること」が優先です。
            Vector3 boundsCenter=ClampToCullingBoundsRange(cameraPosition);
            Vector3 worldExtent=ResolveWorldExtent(cullingAnchorOffset);

            // カメラがResyncDistance以内にとどまっている間は書き直しません。判定は必ず
            // ワールド単位で行います。ローカル距離としきい値を比べると、lossyScaleが大きい対象で
            // 「ローカルで2」が「ワールドで数千m」を意味し、カメラが動いてもBoundsが更新されず
            // 置き去りになって対象が錐台から外れます。中心だけでなく、必要な半径
            // （cullingAnchorOffsetの大きさ次第で変わる）も同じ許容幅で比較します。
            if(record.BoundsOverridden&&
                (record.AppliedWorldCenter-boundsCenter).sqrMagnitude<=
                    CullingBoundsResyncDistance*CullingBoundsResyncDistance&&
                (record.AppliedWorldExtent-worldExtent).sqrMagnitude<=
                    CullingBoundsResyncDistance*CullingBoundsResyncDistance)
            {
                record.LastSynchronizedFrame=Time.renderedFrameCount;
                return true;
            }

            Transform target=meshRenderer.transform;
            Vector3 localCenter=target.InverseTransformPoint(boundsCenter);
            Vector3 localExtents=ResolveLocalExtents(target,worldExtent);
            if(!IsFinite(localCenter)||!IsFinite(localExtents))
            {
                return false;
            }

            meshRenderer.localBounds=new Bounds(localCenter,localExtents*2.0f);
            record.AppliedWorldCenter=boundsCenter;
            record.AppliedWorldExtent=worldExtent;
            record.BoundsOverridden=true;
            record.LastSynchronizedFrame=Time.renderedFrameCount;
            return true;
        }

        /// <summary>
        /// カメラ追従Boundsのワールド半径を、<paramref name="cullingAnchorOffset"/>の
        /// 絶対値ぶんだけ広げて返します。錐台の頂点（camera.transform.position +
        /// cullingAnchorOffset）を箱が常に内側へ含むための広げ方です。
        /// </summary>
        /// <remarks>
        /// <b>3軸とも同じ値（等方）で返します。</b>以前は軸ごとに独立した値
        /// （<c>CullingBoundsWorldExtent+Mathf.Abs(cullingAnchorOffset.axis)</c>）を返していましたが、
        /// 対象がワールド回転を持つ場合（<c>LogicalCreateSphere</c>系列の球は親Rootの
        /// tilt（約19°）をワールド回転として引き継ぐ）、非等方なworld半径を軸ごと独立に
        /// <see cref="ResolveLocalExtents"/>で<c>lossyScale</c>により逆算してローカルBoundsを
        /// 作ると、回転後のワールドAABBが軸によって要求半径を下回り得ます（実機で確認済み。
        /// 物理ピボットが原点へ固定され<c>cullingAnchorOffset</c>が大きくかつ非等方になる
        /// 場面で、視点をわずかに回転させるだけで対象が消えていました）。
        /// <para>
        /// TRS合成順序（Scale→Rotate→Translate）で考えると、ローカル半径<c>E</c>を
        /// スケールしたのちワールド軸<c>j</c>へ回転行列<c>R</c>で投影した結果は
        /// <c>Σ_i |R[j,i]|・(E_i・scale_i)</c>になります。スケール後の値が<b>等方</b>
        /// （全軸で同じ）なら、直交行列の各行の絶対値和が1以上という性質
        /// （<c>Σ_i|R[j,i]|≥1</c>、L1ノルム≥L2ノルム=1）により、どの回転でもワールド半径は
        /// 要求値以上になることが数学的に保証されます。非等方だとこの保証が成り立ちません。
        /// 等方なworld半径を渡せば、<see cref="ResolveLocalExtents"/>側は軸ごと独立の除算のままで
        /// この保証を満たせるため、そちらは変更していません。
        /// </para>
        /// </remarks>
        private static Vector3 ResolveWorldExtent(Vector3 cullingAnchorOffset)
        {
            float extent=CullingBoundsWorldExtent+Mathf.Max(
                Mathf.Abs(cullingAnchorOffset.x),
                Mathf.Max(Mathf.Abs(cullingAnchorOffset.y),Mathf.Abs(cullingAnchorOffset.z)));
            return new Vector3(extent,extent,extent);
        }

        /// <summary>
        /// カリング用Boundsの中心を、Unityが受け付ける範囲へ方向を保ったまま丸めます。
        /// </summary>
        /// <remarks>
        /// 大きさの判定に<see cref="Vector3.magnitude"/>や<see cref="Vector3.sqrMagnitude"/>を
        /// 使ってはいけません。1e19級の入力では二乗した時点でfloatが溢れ、判定自体が
        /// Infinityになります。最大成分だけを見て一様に縮めることで、二乗を経由せずに
        /// 方向を保ったまま丸めます。
        /// </remarks>
        private static Vector3 ClampToCullingBoundsRange(Vector3 value)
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
        private static Vector3 ResolveLocalExtents(Transform target,Vector3 worldExtent)
        {
            Vector3 lossyScale=target.lossyScale;
            return new Vector3(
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
            Renderer source,out LogicalRenderProxyDiagnostics diagnostics)
        {
            if(source==null||!s_Records.TryGetValue(source,out ProxyRecord record))
            {
                diagnostics=default;
                return false;
            }

            diagnostics=new LogicalRenderProxyDiagnostics(
                record.BoundsOverridden,
                record.BoundsOverridden ? record.AppliedWorldCenter : Vector3.zero,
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

            text.ForceMeshUpdate(ignoreActiveState:true,forceTextReparsing:false);
            mesh=text.mesh;
            if(mesh==null)
            {
                return false;
            }

            localBounds=mesh.bounds;
            return true;
        }

        private static Collider[] FindOwnedColliders(Renderer source)
        {
            LogicalTransform logicalOwner=source.GetComponentInParent<LogicalTransform>(true);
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
        /// 中立化（<see cref="LogicalTransform.IsPoseNeutralizedForFiniteProxy"/>）は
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
        /// 対象ごとに1回だけ警告します。毎フレーム出すとConsoleが埋まって使い物になりません。
        /// </para>
        /// </remarks>
        private static void WarnIfNeutralizedButJudgedSafe(
            Renderer source,in LogicalRenderPose pose,in LogicalPhysicalSafetyResult safetyResult)
        {
            LogicalTransform logical=source.GetComponentInParent<LogicalTransform>(true);
            if(logical==null||!logical.IsPoseNeutralizedForFiniteProxy||
                !s_NeutralizedButSafeWarnings.Add(source))
            {
                return;
            }

            pose.TryGetWorldPosition(out LogicalPosition3 worldPosition);
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] '{0}''s Unity Transform is neutralized (meaning it was judged to be outside " +
                    "the real-coordinate sphere (object)), yet the real-coordinate sphere (object) check " +
                    "returned \"inside the real-coordinate sphere (object)\". Pose resolution is broken. " +
                    "In this state the culling Bounds are not overridden, and the target is drawn as a " +
                    "tiny object near the origin, effectively invisible.\n" +
                    "  Resolved logical world position: {1} (PrecisionGuaranteed={2})\n" +
                    "  Evaluated AABB: min={3} max={4}\n" +
                    "  Real-coordinate sphere (object): ±{5:G9}m / LogicalGeneration={6}\n" +
                    "  To recover, either rewrite the target's LogicalTransform values in the Inspector " +
                    "(this advances the generation number and invalidates memoization), or reopen the scene.",
                    source.name, worldPosition, pose.PrecisionGuaranteed, safetyResult.Minimum,
                    safetyResult.Maximum, LogicalPhysicalSafety.Limit, LogicalTransform.LogicalGeneration),
                source);
        }

        private static bool SupportsLogicalPoseMaterials(Material[] materials)
        {
            if(materials==null||materials.Length==0)
            {
                return false;
            }

            for(int i=0;i<materials.Length;i++)
            {
                Material material=materials[i];
                if(material!=null&&!material.HasProperty(UseRadialTransformProperty))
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
                record.Source.forceRenderingOff=record.SourceForceRenderingOff;

                // Meshから導かれる本来のBoundsへ戻します。上書き前の値を代入し直すのではなく
                // Resetを使うのは、代入し直すと「上書き済み」フラグが立ったままになり、
                // 以降Meshを差し替えてもBoundsが追従しなくなるためです。
                if(record.BoundsOverridden&&record.Source is MeshRenderer meshRenderer)
                {
                    meshRenderer.ResetLocalBounds();
                }
            }

            record.BoundsOverridden=false;
            ReleaseColliders(record.Colliders);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
