using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 実行時に作る近景の区画メッシュの集まり（峡谷の区間、レイヤードシティの区画）。区画ごとに Logical の子を置き、メッシュを BRG に登録します。
    /// 片付ける区画は登録を解除して描画を止め、DeferredDestructionFrames 後に破棄します
    /// （旧 PlanetSurfaceLod.DeferRendererDestruction と同じく、解除と同じフレームの破棄を避ける。Scene BRG の Fatal Fault の前例）。
    /// Scene には保存しません（DontSave）。
    /// </summary>
    public sealed class AsteriaTileSet{
        private const int DeferredDestructionFrames=30;

        private sealed class Tile{
            public GameObject Owner;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public RadialBatchInstanceHandle Handle;
        }

        private readonly Transform parent;
        private readonly string name;
        private readonly Material material;
        private readonly Dictionary<long,Tile> tiles=new();
        private readonly Queue<(int Frame,GameObject Owner,Mesh Mesh)> deferred=new();

        /// <param name="parent">区画の親（惑星の中心の Logical Transform、回転なし）。</param>
        /// <param name="name">区画の GameObject の名前の頭。</param>
        /// <param name="material">区画の材質。</param>
        public AsteriaTileSet(Transform parent,string name,Material material){
            this.parent=parent;
            this.name=name;
            this.material=material;
        }

        /// <summary>作った区画の数。</summary>
        public int Count=>this.tiles.Count;
        /// <summary>作った区画の頂点の合計。</summary>
        public int VertexCount{get;private set;}
        /// <summary>作った区画の番号。</summary>
        public IEnumerable<long> Keys=>this.tiles.Keys;

        public bool Contains(long key)=>this.tiles.ContainsKey(key);

        /// <summary>区画を加えます。位置と回転は親（惑星の中心）からの天体座標。頂点の無いメッシュは登録しません。</summary>
        public void Add(long key,double x,double y,double z,Quaternion rotation,Mesh mesh){
            var owner=new GameObject(this.name+key){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.parent,false);
            pose.LocalPosition=AsteriaMath.Vector(x,y,z);
            pose.LocalRotation=AsteriaMath.Rotation(rotation);
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=this.material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            var tile=new Tile{Owner=owner,Mesh=mesh,Renderer=renderer};
            if(mesh.vertexCount>0){tile.Handle=RadialBatchRendererRegistry.Register(renderer);}
            else{renderer.enabled=false;}
            this.tiles.Add(key,tile);
            this.VertexCount+=mesh.vertexCount;
        }

        /// <summary>区画を片付けます（登録を解除して描画を止め、後で破棄）。</summary>
        public void Release(long key){
            if(!this.tiles.TryGetValue(key,out Tile tile)){return;}
            this.tiles.Remove(key);
            if(tile.Handle.IsValid){RadialBatchRendererRegistry.Unregister(tile.Handle);}
            if(tile.Mesh!=null){this.VertexCount-=tile.Mesh.vertexCount;}
            if(tile.Renderer!=null){tile.Renderer.enabled=false;}
            this.deferred.Enqueue((Time.frameCount+DeferredDestructionFrames,tile.Owner,tile.Mesh));
        }

        /// <summary>破棄を待つ区画のうち、時間の来たもの（force なら全部）を破棄します。毎フレーム呼びます。</summary>
        public void Flush(bool force){
            while(this.deferred.Count>0&&(force||this.deferred.Peek().Frame<=Time.frameCount)){
                var pending=this.deferred.Dequeue();
                if(pending.Owner!=null){Object.Destroy(pending.Owner);}
                if(pending.Mesh!=null){Object.Destroy(pending.Mesh);}
            }
        }

        /// <summary>全部を片付けて破棄します（OnDestroy）。</summary>
        public void Clear(){
            foreach(long key in new List<long>(this.tiles.Keys)){this.Release(key);}
            this.Flush(true);
        }
    }
}
