using System.Collections.Generic;
using ScaleSpace.Render;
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
                    false,$"{source.GetType().Name}は有限描画プロキシ未対応です",
                    safetyResult.Minimum,safetyResult.Maximum);
                s_LastResults[source]=safetyResult;
                EnsureUnsupportedRecord(source,safetyResult.Reason);
                return false;
            }

            safetyResult=LogicalPhysicalSafety.Evaluate(in pose,in localBounds);
            s_LastResults[source]=safetyResult;
            if(safetyResult.IsSafe)
            {
                Restore(source);
                renderTarget=source;
                return true;
            }

            if(!SupportsLogicalPoseMaterials(source.sharedMaterials))
            {
                safetyResult=new LogicalPhysicalSafetyResult(
                    false,"MaterialがRadialTransform未対応です。Omni Managerのマテリアル／シェーダーで明示生成してください",
                    safetyResult.Minimum,safetyResult.Maximum);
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
                SynchronizeCullingBounds(record,camera);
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
        }

        /// <summary>現在の収集対象から外れた元Rendererだけを復元します。</summary>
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
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            RestoreAll();
            LogicalPhysicalSafety.ResetDefaults();
        }

        private static ProxyRecord EnsureBoundsRecord(Renderer source)
        {
            if(s_Records.TryGetValue(source,out ProxyRecord existing))
            {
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
            if(s_Records.ContainsKey(source))
            {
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
        /// 安全域外の対象は、Unityから見たAABBが実際に描かれる場所と無関係です（頂点シェーダーが
        /// MPBの仮数＋指数から真の位置を再構成するため）。そのままではCPU錐台カリングが意味を
        /// 持たないので、カメラを中心にした箱へ差し替えて必ず描画機会を得られるようにします。
        /// <see cref="Renderer.localBounds"/> はローカル空間なので、親に残る変換を
        /// <see cref="Transform.InverseTransformPoint"/> で吸収します。
        /// </remarks>
        private static bool SynchronizeCullingBounds(ProxyRecord record,Camera camera)
        {
            if(record.Source is not MeshRenderer meshRenderer)
            {
                return false;
            }

            Vector3 cameraPosition=camera.transform.position;
            if(!IsFinite(cameraPosition))
            {
                return false;
            }

            // 原点から極端に離れた位置へBoundsを置くとUnityがworldAABBごと拒否するため、
            // 有効な範囲へ丸めます。ここまで離れるとカメラへの追従精度より
            // 「有効なBoundsを渡し続けること」が優先です。
            Vector3 boundsCenter=ClampToCullingBoundsRange(cameraPosition);

            // カメラがResyncDistance以内にとどまっている間は書き直しません。判定は必ず
            // ワールド単位で行います。ローカル距離としきい値を比べると、lossyScaleが大きい対象で
            // 「ローカルで2」が「ワールドで数千m」を意味し、カメラが動いてもBoundsが更新されず
            // 置き去りになって対象が錐台から外れます。
            if(record.BoundsOverridden&&
                (record.AppliedWorldCenter-boundsCenter).sqrMagnitude<=
                    CullingBoundsResyncDistance*CullingBoundsResyncDistance)
            {
                record.LastSynchronizedFrame=Time.renderedFrameCount;
                return true;
            }

            Transform target=meshRenderer.transform;
            Vector3 localCenter=target.InverseTransformPoint(boundsCenter);
            Vector3 localExtents=ResolveLocalExtents(target);
            if(!IsFinite(localCenter)||!IsFinite(localExtents))
            {
                return false;
            }

            meshRenderer.localBounds=new Bounds(localCenter,localExtents*2.0f);
            record.AppliedWorldCenter=boundsCenter;
            record.BoundsOverridden=true;
            record.LastSynchronizedFrame=Time.renderedFrameCount;
            return true;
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
        /// ワールド半径<see cref="CullingBoundsWorldExtent"/>に相当するローカル半径を返します。
        /// </summary>
        private static Vector3 ResolveLocalExtents(Transform target)
        {
            Vector3 lossyScale=target.lossyScale;
            return new Vector3(
                ResolveLocalExtent(lossyScale.x),
                ResolveLocalExtent(lossyScale.y),
                ResolveLocalExtent(lossyScale.z));
        }

        private static float ResolveLocalExtent(float scale)
        {
            float magnitude=Mathf.Abs(scale);
            if(!float.IsFinite(magnitude)||magnitude<1.0e-6f)
            {
                return CullingBoundsWorldExtent;
            }

            return CullingBoundsWorldExtent/magnitude;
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
