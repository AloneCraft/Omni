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
        /// <summary>プロキシGameObjectが存在する場合はtrueです。</summary>
        public readonly bool HasProxy;

        /// <summary>プロキシRendererが有効な場合はtrueです。</summary>
        public readonly bool ProxyEnabled;

        /// <summary>プロキシRendererが強制非表示なら trueです。通常はfalseのはずです。</summary>
        public readonly bool ProxyForceRenderingOff;

        /// <summary>プロキシの現在位置です。描画カメラの至近にいなければカリングされ得ます。</summary>
        public readonly Vector3 ProxyPosition;

        /// <summary>プロキシへ姿勢とマテリアルを同期した最後のフレームです。</summary>
        public readonly int LastSynchronizedFrame;

        /// <summary>元Rendererを抑制している場合はtrueです。プロキシ経路では通常trueです。</summary>
        public readonly bool SourceForceRenderingOff;

        /// <summary>有限描画プロキシ未対応として隔離している場合はtrueです。</summary>
        public readonly bool Unsupported;

        internal LogicalRenderProxyDiagnostics(
            bool hasProxy,bool proxyEnabled,bool proxyForceRenderingOff,Vector3 proxyPosition,
            int lastSynchronizedFrame,bool sourceForceRenderingOff,bool unsupported)
        {
            this.HasProxy=hasProxy;
            this.ProxyEnabled=proxyEnabled;
            this.ProxyForceRenderingOff=proxyForceRenderingOff;
            this.ProxyPosition=proxyPosition;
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
            internal GameObject ProxyObject;
            internal MeshFilter ProxyFilter;
            internal MeshRenderer ProxyRenderer;
            internal Collider[] Colliders;
            internal bool Unsupported;
            internal bool SourceForceRenderingOff;
            internal int LastSynchronizedFrame=-1;
        }

        private sealed class ColliderRecord
        {
            internal bool Enabled;
            internal int ReferenceCount;
        }

        private const string ProxyNamePrefix="[Omni Logical Proxy] ";
        private const string UseRadialTransformProperty="_RadialGlobal_UseRadialTransform";
        private static readonly Bounds s_ProxyBounds=new Bounds(Vector3.zero,Vector3.one*2.0f);
        private static readonly Dictionary<Renderer,ProxyRecord> s_Records=new();
        private static readonly Dictionary<Collider,ColliderRecord> s_ColliderRecords=new();
        private static readonly Dictionary<Renderer,LogicalPhysicalSafetyResult> s_LastResults=new();
        private static readonly HashSet<string> s_UnsupportedDescriptions=new();
        private static readonly HashSet<Renderer> s_ProxyRenderers=new();

        /// <summary>現在存在する有限描画プロキシ数です。</summary>
        public static int ProxyCount
        {
            get
            {
                int count=0;
                foreach(ProxyRecord record in s_Records.Values)
                {
                    if(record.ProxyRenderer!=null)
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
        /// 指定Rendererが有限描画プロキシ本体であればtrueです。
        /// プロキシはカメラ前へ置かれるため、Unity標準編集空間の位置しきい値で
        /// 非表示にしてはいけません（隠すと安全域外のコンテンツが全て描かれなくなります）。
        /// </summary>
        public static bool IsProxyRenderer(Renderer renderer)
        {
            return renderer!=null&&s_ProxyRenderers.Contains(renderer);
        }

        /// <summary>元Rendererを有限プロキシまたは未対応隔離で隠し続ける必要がある場合はtrueです。</summary>
        public static bool IsSourceSuppressed(Renderer source)
        {
            return source!=null&&s_Records.TryGetValue(source,out ProxyRecord record)&&
                (record.Unsupported||record.ProxyRenderer!=null);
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

            if(!TryGetMeshAndBounds(source,out Mesh mesh,out Bounds localBounds))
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

            ProxyRecord record=EnsureProxyRecord(source);
            if(record==null||record.ProxyRenderer==null)
            {
                EnsureUnsupportedRecord(source,"有限描画プロキシの生成に失敗しました");
                return false;
            }

            source.forceRenderingOff=true;
            OmniCullingDebug.NoteHidden(source,OmniHideLayer.FiniteProxy);
            SynchronizeProxy(record,mesh,camera);
            renderTarget=record.ProxyRenderer;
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

        private static ProxyRecord EnsureProxyRecord(Renderer source)
        {
            if(s_Records.TryGetValue(source,out ProxyRecord existing))
            {
                return existing;
            }

            var proxyObject=new GameObject(ProxyNamePrefix+source.name);
            proxyObject.hideFlags=HideFlags.HideAndDontSave;
            proxyObject.layer=source.gameObject.layer;
            MeshFilter proxyFilter=proxyObject.AddComponent<MeshFilter>();
            MeshRenderer proxyRenderer=proxyObject.AddComponent<MeshRenderer>();
            proxyRenderer.localBounds=s_ProxyBounds;
            RadialGlobalRenderSystem.SetWarpExcluded(proxyRenderer,true);
            s_ProxyRenderers.Add(proxyRenderer);

            var record=new ProxyRecord
            {
                Source=source,
                ProxyObject=proxyObject,
                ProxyFilter=proxyFilter,
                ProxyRenderer=proxyRenderer,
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

        private static void SynchronizeProxy(ProxyRecord record,Mesh mesh,Camera camera)
        {
            Renderer source=record.Source;
            MeshRenderer proxy=record.ProxyRenderer;
            record.ProxyObject.layer=source.gameObject.layer;
            record.ProxyFilter.sharedMesh=mesh;
            proxy.sharedMaterials=source.sharedMaterials;
            proxy.shadowCastingMode=source.shadowCastingMode;
            proxy.receiveShadows=source.receiveShadows;
            proxy.lightProbeUsage=source.lightProbeUsage;
            proxy.reflectionProbeUsage=source.reflectionProbeUsage;
            proxy.motionVectorGenerationMode=source.motionVectorGenerationMode;
            proxy.allowOcclusionWhenDynamic=source.allowOcclusionWhenDynamic;
            proxy.renderingLayerMask=source.renderingLayerMask;
            proxy.rendererPriority=source.rendererPriority;
            proxy.sortingLayerID=source.sortingLayerID;
            proxy.sortingOrder=source.sortingOrder;
            proxy.enabled=source.enabled&&source.gameObject.activeInHierarchy;
            proxy.forceRenderingOff=false;
            proxy.localBounds=s_ProxyBounds;

            Transform proxyTransform=record.ProxyObject.transform;
            proxyTransform.SetPositionAndRotation(ResolveFiniteCullingPosition(camera),Quaternion.identity);
            proxyTransform.localScale=Vector3.one;
            record.LastSynchronizedFrame=Time.renderedFrameCount;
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

            MeshRenderer proxy=record.ProxyRenderer;
            bool hasProxy=proxy!=null;
            diagnostics=new LogicalRenderProxyDiagnostics(
                hasProxy,
                hasProxy&&proxy.enabled,
                hasProxy&&proxy.forceRenderingOff,
                hasProxy ? proxy.transform.position : Vector3.zero,
                record.LastSynchronizedFrame,
                source.forceRenderingOff,
                record.Unsupported);
            return true;
        }

        /// <summary>
        /// 有限描画プロキシを置く位置を返します。プロキシの唯一の役目は
        /// 「Unityネイティブのカリングを必ず通過して描画機会を得ること」なので、
        /// <b>常に描画カメラの正面</b>へ置きます。
        /// <para>
        /// 以前はカメラが <c>LogicalPhysicalSafety.Limit*0.5</c> を越えると
        /// <see cref="Vector3.zero"/> へ落としていましたが、これはプロキシの前提そのものを壊します。
        /// カメラが原点から離れているほどプロキシは「遠方の2m立方」になり、視線を少し振っただけで
        /// 錐台から外れて安全域外のコンテンツが丸ごと消えました
        /// （カメラ位置 (11407,3550,5688) で直径8192m球が消える回帰）。
        /// 制約は「Unityネイティブへ渡すAABBが有限であること」だけなので、判定も有限性だけにします。
        /// </para>
        /// </summary>
        private static Vector3 ResolveFiniteCullingPosition(Camera camera)
        {
            Vector3 cameraPosition=camera.transform.position;
            if(!IsFinite(cameraPosition))
            {
                return Vector3.zero;
            }

            float offset=Mathf.Max(camera.nearClipPlane*2.0f,0.1f);
            Vector3 position=cameraPosition+camera.transform.forward*offset;
            if(!IsFinite(position))
            {
                return cameraPosition;
            }

            return position;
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
            }

            ReleaseColliders(record.Colliders);
            if(record.ProxyRenderer!=null)
            {
                RadialGlobalRenderSystem.SetWarpExcluded(record.ProxyRenderer,false);
                s_ProxyRenderers.Remove(record.ProxyRenderer);
            }

            DestroyObject(record.ProxyObject);
        }

        private static void DestroyObject(GameObject value)
        {
            if(value==null)
            {
                return;
            }

            if(Application.isPlaying)
            {
                Object.Destroy(value);
                return;
            }

            Object.DestroyImmediate(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
