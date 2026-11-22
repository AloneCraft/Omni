using System;
using System.Collections.Generic;
using Omni.ProceduralTree;
using UnityEngine;

namespace Omni.Earth{
    /// <summary>
    /// 地球の森の木の形の置き場(描き方 A: 種類ごとに数本を一度だけ作り、BRG のインスタンシングで使い回す)。
    /// 種類ごとに、手続きの絵と樹皮・小枝の材質を 1 組、種違い <see cref="Variants"/> 本 × 細部の段 <see cref="Details"/> のメッシュを、
    /// 初めて要るときに作って持つ(生成物は保存しない)。種類の資産はパラメーターだけ。
    /// 種類の選び方(住み分け、推測を含む初期値): 森林限界に対する高さ t = 標高 ÷ 森林限界 で、
    /// 広葉樹(ブナ 5 割・カエデ 2.5 割・白樺 2.5 割)は t が 0.55〜0.75 で減り、カラマツは 0.8〜0.97 で増え、残りがトウヒ。
    /// </summary>
    public sealed class EarthForestLibrary:IDisposable{
        /// <summary>種類ごとの種違いの本数。</summary>
        public const int Variants=4;
        /// <summary>細部の段(ProceduralTreeDetail の detail)。近い順。</summary>
        public static readonly float[] Details={1f,0.5f,0.25f};
        /// <summary>種類の並び(EarthSceneBuilder が資産をこの順に渡す)。</summary>
        public enum Kind{Spruce=0,Larch=1,Beech=2,Birch=3,Maple=4}

        private sealed class Entry{
            public ProceduralTreeSpecies Species;
            public ProceduralTreeTextures.Set Textures;
            public Material Bark,Spray;
            public Mesh[,] Meshes;
        }

        private readonly Entry[] entries;
        public int MeshCount{get;private set;}
        public double LastBuildMilliseconds{get;private set;}

        public EarthForestLibrary(IReadOnlyList<ProceduralTreeSpecies> species){
            if(species==null||species.Count<5){throw new ArgumentException("森の木の種類は 5 つ(トウヒ、カラマツ、ブナ、白樺、カエデ)が要ります。");}
            this.entries=new Entry[species.Count];
            for(int i=0;i<species.Count;i++){
                if(species[i]==null){throw new ArgumentException("森の木の種類 "+i+" がありません。");}
                this.entries[i]=new Entry{Species=species[i],Meshes=new Mesh[Variants,Details.Length]};
            }
        }

        private int prewarmCursor;
        /// <summary>先に作る処理(<see cref="PrewarmNext"/>)が全部終わったか。</summary>
        public bool PrewarmComplete=>this.prewarmCursor>=this.entries.Length*Variants*Details.Length;

        /// <summary>
        /// 使う前に、次の 1 つ(種類の模様か、細部の段のメッシュ)を作る。初めて使うときに作ると、そのフレームが数百 ms 止まって木が遅れて現れる。
        /// 最初に使う細部の段(いちばん粗い段)から順に、1 フレームに 1 つずつ作る。全部作ったら false。
        /// </summary>
        public bool PrewarmNext(){
            int perDetail=this.entries.Length*Variants;
            int total=perDetail*Details.Length;
            if(this.prewarmCursor>=total){return false;}
            int index=this.prewarmCursor++;
            int detail=Details.Length-1-index/perDetail;
            int within=index%perDetail;
            this.Mesh(within/Variants,within%Variants,detail,out _);
            return this.prewarmCursor<total;
        }

        public ProceduralTreeSpecies Species(int kind)=>this.entries[kind].Species;
        public float SpeciesHeight(int kind)=>this.entries[kind].Species.height;

        /// <summary>種類・種・細部の段のメッシュと材質(無ければ作る)。</summary>
        public Mesh Mesh(int kind,int variant,int detail,out Material[] materials){
            Entry e=this.entries[kind];
            if(e.Textures==null){
                // シェーダーは種類の資産が持つ(名前で探すと、Player に含まれていないときに黙って欠ける)
                Shader shader=e.Species.shader;
                if(shader==null){throw new InvalidOperationException("森の木の種類 "+e.Species.name+" にシェーダーが設定されていません。");}
                e.Textures=ProceduralTreeTextures.Generate(e.Species);
                foreach(Texture2D t in new[]{e.Textures.BarkAlbedo,e.Textures.BarkNormal,e.Textures.SprayAlbedo,e.Textures.SprayNormal}){t.hideFlags=HideFlags.DontSave;}
                e.Bark=new Material(shader){name="EarthForest_"+e.Species.name+"_Bark",hideFlags=HideFlags.DontSave,enableInstancing=true};
                e.Spray=new Material(shader){name="EarthForest_"+e.Species.name+"_Spray",hideFlags=HideFlags.DontSave,enableInstancing=true};
                ProceduralTreeModel.ConfigureBark(e.Bark,e.Species,e.Textures.BarkAlbedo,e.Textures.BarkNormal,false);
                ProceduralTreeModel.ConfigureSpray(e.Spray,e.Species,e.Textures.SprayAlbedo,e.Textures.SprayNormal,false);
            }
            materials=new[]{e.Bark,e.Spray};
            Mesh mesh=e.Meshes[variant,detail];
            if(mesh!=null){return mesh;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            ProceduralTreeSpecies source=Details[detail]<1?ProceduralTreeDetail.Simplify(e.Species,Details[detail]):e.Species;
            try{
                mesh=ProceduralTreeGenerator.Generate(source,variant+1).ToMesh("EarthForest_"+e.Species.name+"_"+variant+"_"+detail,false);
            }finally{
                if(source!=e.Species){Destroy(source);}
            }
            mesh.hideFlags=HideFlags.DontSave;
            e.Meshes[variant,detail]=mesh;
            this.MeshCount++;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
            return mesh;
        }

        /// <summary>その場所の木の種類。altitude: 足元の標高(m)、treeline: 森林限界(m)、u: 0〜1 の一様な乱数。</summary>
        public static int Choose(double altitude,double treeline,double u){
            double t=treeline>1?altitude/treeline:1;
            double broadleaf=1-Smooth(0.55,0.75,t);
            double larch=Smooth(0.8,0.97,t)*0.6;
            if(u<broadleaf){
                double b=u/Math.Max(broadleaf,1e-9);
                return b<0.5?(int)Kind.Beech:b<0.75?(int)Kind.Maple:(int)Kind.Birch;
            }
            if(u<broadleaf+larch){return (int)Kind.Larch;}
            return (int)Kind.Spruce;
        }

        /// <summary>
        /// 配置の木 1 本の、種類・種・大きさ(近くの木と遠くの木の絵で同じ値を使う)。speciesHeights: 種類ごとの、資産の木の高さ(m)。
        /// 大きさは、配置が決める高さ(12〜28 m)÷ 種類の高さを 0.55〜1.25 に収めた値。
        /// </summary>
        public static void Pick(in EarthGroundScatterModel.Rock tree,IReadOnlyList<float> speciesHeights,out int kind,out int variant,out double scale){
            double length=Math.Sqrt(tree.X*tree.X+tree.Y*tree.Y+tree.Z*tree.Z);
            EarthRegionMath.LatitudeLongitude(tree.X/length,tree.Y/length,tree.Z/length,out double latitude,out _);
            double altitude=length-EarthDefinition.RadiusMeters;
            kind=Choose(altitude,EarthGroundScatterModel.TreelineMeters(latitude),EarthGroundScatterModel.Unit(tree.Seed*2654435761u+17u));
            variant=(int)(tree.Seed%Variants);
            scale=Math.Clamp(tree.Radius/speciesHeights[kind],0.55,1.25);
        }

        /// <summary>種類ごとの、資産の木の高さ(m)。</summary>
        public float[] SpeciesHeights(){
            var heights=new float[this.entries.Length];
            for(int i=0;i<heights.Length;i++){heights[i]=this.entries[i].Species.height;}
            return heights;
        }

        /// <summary>木の絵の並び(種類 × 種)の番号。</summary>
        public static int ImpostorIndex(int kind,int variant)=>kind*Variants+variant;

        /// <summary>
        /// 全部の種類 × 種の木の絵を撮る(細部の段 <see cref="ImpostorDetail"/> のメッシュで)。並びは <see cref="ImpostorIndex"/>。
        /// 撮るために作ったメッシュはここで捨てない(近くの木も同じ段を使う)。
        /// </summary>
        public ProceduralTreeImpostorAtlas BakeImpostors(){
            var trees=new List<(Mesh,Material,Material)>();
            for(int kind=0;kind<this.entries.Length;kind++){
                for(int variant=0;variant<Variants;variant++){
                    Mesh mesh=this.Mesh(kind,variant,ImpostorDetail,out Material[] materials);
                    trees.Add((mesh,materials[0],materials[1]));
                }
            }
            return ProceduralTreeImpostorAtlas.Bake(trees);
        }

        /// <summary>木の絵を撮る細部の段(<see cref="Details"/> の番号。0.5)。</summary>
        public const int ImpostorDetail=1;

        private static double Smooth(double e0,double e1,double x){double t=Math.Clamp((x-e0)/(e1-e0),0,1);return t*t*(3-2*t);}

        /// <summary>BRG の sidecar の生成へ知らせる材質(実行時の材質は、同じシェーダーの資産の材質の sidecar へ写して描く)。</summary>
        /// <summary>その種類の小枝の材質(まだ作っていなければ null)。下草はトウヒの小枝の材質で描く。</summary>
        public Material SprayOf(Kind kind)=>this.entries[(int)kind].Spray;

        public void CollectMaterials(List<Material> destination){
            foreach(Entry e in this.entries){
                if(e.Bark!=null){destination.Add(e.Bark);}
                if(e.Spray!=null){destination.Add(e.Spray);}
            }
        }

        public void Dispose(){
            foreach(Entry e in this.entries){
                foreach(Mesh m in e.Meshes){Destroy(m);}
                Destroy(e.Bark);Destroy(e.Spray);
                e.Textures?.Dispose();
                e.Textures=null;e.Bark=null;e.Spray=null;
                e.Meshes=new Mesh[Variants,Details.Length];
            }
            this.MeshCount=0;
        }

        private static void Destroy(UnityEngine.Object o){
            if(o==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(o);}else{UnityEngine.Object.DestroyImmediate(o);}
        }
    }
}
