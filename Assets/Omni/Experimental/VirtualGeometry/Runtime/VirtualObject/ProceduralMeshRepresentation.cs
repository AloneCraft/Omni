using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.VirtualObject{
    /// <summary><see cref="ProceduralMeshRepresentation"/> が集めるメッシュの材料。ビルダーはここへ足していく。</summary>
    public sealed class ProceduralMeshBuffer{
        public readonly List<Vector3> Vertices=new List<Vector3>();
        public readonly List<Vector3> Normals=new List<Vector3>();
        public readonly List<Vector2> Uvs=new List<Vector2>();
        /// <summary>頂点番号 3 つで 1 三角形。</summary>
        public readonly List<int> Indices=new List<int>();

        public int TriangleCount=>this.Indices.Count/3;

        /// <summary>CPU 側で持つ大きさ（頂点 32 バイト = 位置 12 + 法線 12 + UV 8、インデックス 4 バイト）。</summary>
        public long Bytes=>this.Vertices.Count*32L+this.Indices.Count*4L;

        public void Clear(){
            this.Vertices.Clear();this.Normals.Clear();this.Uvs.Clear();this.Indices.Clear();
        }
    }

    /// <summary>
    /// メッシュを少しずつ作る関数。呼ばれるたびに <paramref name="buffer"/> へ最大 <paramref name="triangleBudget"/> 個の三角形を足し、全部できたら true を返す。
    /// どこまで作ったかは buffer（<see cref="ProceduralMeshBuffer.TriangleCount"/> など）から読んで再開する（関数自体は状態を持たなくてよい）。
    /// 予算を超えて足すと失敗として扱う。
    /// </summary>
    public delegate bool ProceduralMeshStep(ProceduralMeshBuffer buffer,int triangleBudget);

    /// <summary>
    /// プロシージャルなメッシュを 1 つの段の表現にする。<see cref="Prepare"/> 1 回で足す三角形を絞り（<c>trianglesPerPrepare</c>）、全部できたらメッシュと
    /// 非アクティブな GameObject を作る（IsReady）。全体の三角形とバイトの上限（<c>maxTriangles</c>、<c>maxBytes</c>）を超えたら Fail Closed:
    /// <see cref="Failure"/> に理由を残して資源を捨て、準備できた状態にならない（<see cref="ResetFailure"/> までやり直さない）。
    /// </summary>
    public sealed class ProceduralMeshRepresentation:IVirtualRepresentation{
        private readonly ProceduralMeshStep step;
        private readonly Material material;
        private readonly Transform parent;
        private readonly int trianglesPerPrepare;
        private readonly int maxTriangles;
        private readonly long maxBytes;
        private readonly string name;
        private readonly ProceduralMeshBuffer buffer=new ProceduralMeshBuffer();
        private GameObject host;
        private Mesh mesh;
        private bool complete;
        private bool shown;
        private int builtTriangles;
        private long builtBytes;

        public ProceduralMeshRepresentation(ProceduralMeshStep step,Material material,Transform parent,int trianglesPerPrepare,int maxTriangles,long maxBytes,string name="VO Procedural Mesh"){
            if(trianglesPerPrepare<1){throw new ArgumentOutOfRangeException(nameof(trianglesPerPrepare));}
            if(maxTriangles<1){throw new ArgumentOutOfRangeException(nameof(maxTriangles));}
            if(maxBytes<1){throw new ArgumentOutOfRangeException(nameof(maxBytes));}
            this.step=step??throw new ArgumentNullException(nameof(step));
            this.material=material;this.parent=parent;this.trianglesPerPrepare=trianglesPerPrepare;this.maxTriangles=maxTriangles;this.maxBytes=maxBytes;this.name=name;
        }

        /// <summary>最後の失敗の理由（なければ null）。</summary>
        public string Failure{get;private set;}

        /// <summary>作ったメッシュ（できる前と解放後は null）。</summary>
        public Mesh Mesh=>VirtualObjectUtility.Alive(this.mesh)?this.mesh:null;

        public GameObject Host=>VirtualObjectUtility.Alive(this.host)?this.host:null;

        public bool IsReady=>this.complete&&VirtualObjectUtility.Alive(this.host);
        public bool IsShown=>this.shown&&this.IsReady;
        public int TriangleCount=>this.builtTriangles;
        public long ByteCount=>this.IsReady?this.builtBytes:this.buffer.Bytes;

        public void Prepare(){
            if(this.complete||this.Failure!=null){return;}
            int before=this.buffer.TriangleCount;
            bool done;
            try{
                done=this.step(this.buffer,this.trianglesPerPrepare);
            }catch(Exception exception){
                this.Fail("メッシュのビルダーが例外を投げました: "+exception.Message);return;
            }
            if(this.buffer.TriangleCount-before>this.trianglesPerPrepare){
                this.Fail("1 回の準備の三角形の予算 "+this.trianglesPerPrepare+" を超えました（"+(this.buffer.TriangleCount-before)+"）。");return;
            }
            if(this.buffer.TriangleCount>this.maxTriangles){
                this.Fail("三角形の上限 "+this.maxTriangles+" を超えました（"+this.buffer.TriangleCount+"）。");return;
            }
            if(this.buffer.Bytes>this.maxBytes){
                this.Fail("バイトの上限 "+this.maxBytes+" を超えました（"+this.buffer.Bytes+"）。");return;
            }
            if(!done){return;}
            if(!this.Finish()){return;}
        }

        public void Show(){
            if(!this.IsReady){throw new InvalidOperationException("プロシージャルメッシュの表現を、準備ができる前に Show しました。");}
            this.host.SetActive(true);
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            this.shown=false;
            if(VirtualObjectUtility.Alive(this.host)){this.host.SetActive(false);}
        }

        /// <summary>失敗の記録を消して、最初から作り直せるようにする（上限を変えたときなど）。</summary>
        public void ResetFailure(){
            this.Release();this.Failure=null;
        }

        /// <summary>描くのをやめ、メッシュと GameObject と材料を捨てる（再び Prepare すると最初から作る）。</summary>
        public void Release(){
            this.shown=false;this.complete=false;
            VirtualObjectUtility.Dispose(this.host);VirtualObjectUtility.Dispose(this.mesh);
            this.host=null;this.mesh=null;
            this.buffer.Clear();this.builtTriangles=0;this.builtBytes=0;
        }

        private bool Finish(){
            if(this.buffer.TriangleCount==0){this.Fail("メッシュのビルダーが三角形を作らずに終わりました。");return false;}
            int vertexCount=this.buffer.Vertices.Count;
            foreach(int index in this.buffer.Indices){
                if(index<0||index>=vertexCount){this.Fail("三角形が範囲外の頂点 "+index+"（頂点数 "+vertexCount+"）を指しています。");return false;}
            }
            if((this.buffer.Normals.Count!=0&&this.buffer.Normals.Count!=vertexCount)||(this.buffer.Uvs.Count!=0&&this.buffer.Uvs.Count!=vertexCount)){
                this.Fail("法線または UV の数が頂点の数と合いません。");return false;
            }
            var made=new Mesh{name=this.name};
            made.indexFormat=vertexCount>65535?IndexFormat.UInt32:IndexFormat.UInt16;
            made.SetVertices(this.buffer.Vertices);
            if(this.buffer.Normals.Count!=0){made.SetNormals(this.buffer.Normals);}
            if(this.buffer.Uvs.Count!=0){made.SetUVs(0,this.buffer.Uvs);}
            made.SetIndices(this.buffer.Indices,MeshTopology.Triangles,0);
            if(this.buffer.Normals.Count==0){made.RecalculateNormals();}
            made.RecalculateBounds();
            var created=new GameObject(this.name);
            created.SetActive(false);
            if(this.parent!=null){created.transform.SetParent(this.parent,false);}
            created.AddComponent<MeshFilter>().sharedMesh=made;
            MeshRenderer renderer=created.AddComponent<MeshRenderer>();
            if(this.material!=null){renderer.sharedMaterial=this.material;}
            this.mesh=made;this.host=created;
            this.builtTriangles=this.buffer.TriangleCount;this.builtBytes=this.buffer.Bytes;
            // CPU 側の材料は GPU に渡したので持たない。
            this.buffer.Clear();
            this.complete=true;
            return true;
        }

        private void Fail(string reason){
            this.Failure=reason;
            this.buffer.Clear();this.complete=false;
        }
    }
}
