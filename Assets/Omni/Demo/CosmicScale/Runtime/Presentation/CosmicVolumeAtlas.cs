using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 星雲・電波銀河のローブ（星雲の atlas）と円盤銀河（銀河の atlas）の、手続き生成の3次元密度テクスチャ。
    /// 起動時に compute shader（CosmicVolumeBake.compute）で天体ごとの形を GPU で焼き、資産としては保存しません（配布物の容量を増やさない）。
    /// どちらも1つの3次元 RenderTexture の奥行き方向に、天体ごとのスラブを積みます（材質を実行中に変えても BRG に届かないため、
    /// テクスチャは global で渡し、材質は _CosmicBody.w にスラブの番号だけを持ちます）。
    /// チャンネル: R = Hα など赤い輝線、G = [O III] の青緑 / 若い星の青、B = 塵（吸収）、A = 連続光（古い星・シンクロトロン・中心の星）。
    /// compute shader が使えない環境では global の _CosmicVolumeBaked を 0 にし、シェーダーは解析的な形へ戻します。
    /// </summary>
    public static class CosmicVolumeAtlas{
        /// <summary>焼く形（CosmicVolumeBake.compute の _Shape と同じ番号）。</summary>
        public enum Shape{Bipolar=0,Ring=1,Helix=2,Remnant=3,Blister=4,Pillars=5,Tarantula=6,RadioLobes=7,BarredSpiral=8,GiantLowSurface=9,BarredIrregular=10,DwarfIrregular=11,CosmicWeb=12,Universe=13}

        public readonly struct Slab{
            public readonly string Id;public readonly Shape Shape;public readonly bool Galaxy;public readonly int Index;public readonly int Seed;
            /// <summary>形ごとの数値（宇宙の網: x = 網の細かさ、y = 形（0 球、1 壁）、z = 中心へ集まる流れ）。材質の _CosmicP2 と同じ値。</summary>
            public readonly Vector4 Parameters;
            public Slab(string id,Shape shape,bool galaxy,int index,int seed):this(id,shape,galaxy,index,seed,Vector4.zero){}
            public Slab(string id,Shape shape,bool galaxy,int index,int seed,Vector4 parameters){this.Id=id;this.Shape=shape;this.Galaxy=galaxy;this.Index=index;this.Seed=seed;this.Parameters=parameters;}
            /// <summary>材質の _CosmicBody.w に入れる値（星雲 1..、銀河 101..、0 は焼いた形を使わない）。</summary>
            public int Code=>(this.Galaxy?101:1)+this.Index;
        }

        public static readonly Slab[] All={
            new Slab("CatsEye",Shape.Bipolar,false,0,101),
            new Slab("Ring",Shape.Ring,false,1,103),
            new Slab("Helix",Shape.Helix,false,2,107),
            new Slab("Crab",Shape.Remnant,false,3,109),
            new Slab("Orion",Shape.Blister,false,4,113),
            new Slab("Eagle",Shape.Pillars,false,5,127),
            new Slab("Tarantula",Shape.Tarantula,false,6,137),
            new Slab("Alcyoneus",Shape.RadioLobes,false,7,167),
            // 宇宙の網（大規模構造）: Worley の壁を正確に計算して密度として焼きます。シェーダーで低解像度のテクスチャから
            // F1・F2 を補間して壁を作ると、補間の等値線が同心円の縞（モアレ）として見えたため。
            new Slab("LocalSupercluster",Shape.CosmicWeb,false,8,173,new Vector4(3.5f,0,0,0)),
            new Slab("Laniakea",Shape.CosmicWeb,false,9,179,new Vector4(4,0,1,0)),
            new Slab("SloanWall",Shape.CosmicWeb,false,10,181,new Vector4(5,1,0,0)),
            new Slab("HerculesWall",Shape.CosmicWeb,false,11,191,new Vector4(5,1,0,0)),
            new Slab("ObservableUniverse",Shape.Universe,false,12,193,new Vector4(8,0,0,0)),
            new Slab("Barnard",Shape.DwarfIrregular,true,0,139),
            new Slab("LMC",Shape.BarredIrregular,true,1,149),
            new Slab(CosmicCatalog.AnchorId,Shape.BarredSpiral,true,2,151),
            new Slab("Malin1",Shape.GiantLowSurface,true,3,157),
        };
        public const int NebulaSlabs=13,GalaxySlabs=4;

        private static readonly int NebulaId=Shader.PropertyToID("_CosmicNebulaAtlas");
        private static readonly int GalaxyId=Shader.PropertyToID("_CosmicGalaxyAtlas");
        private static readonly int BakedId=Shader.PropertyToID("_CosmicVolumeBaked");
        private static readonly int AtlasInfoId=Shader.PropertyToID("_CosmicAtlasInfo");
        private static readonly int TargetId=Shader.PropertyToID("_Target");
        private static readonly int ShapeId=Shader.PropertyToID("_Shape");
        private static readonly int SeedId=Shader.PropertyToID("_Seed");
        private static readonly int OffsetId=Shader.PropertyToID("_SlabOffset");
        private static readonly int SizeId=Shader.PropertyToID("_SlabSize");
        private static readonly int ParametersId=Shader.PropertyToID("_ShapeParameters");
        private static readonly int GuideId=Shader.PropertyToID("_Guide");
        private static readonly int GuideRotationId=Shader.PropertyToID("_GuideRotation");
        private static readonly int GuideEyeId=Shader.PropertyToID("_GuideEye");
        private static readonly int GuidedMaskId=Shader.PropertyToID("_CosmicGuidedMask");
        private static readonly int PlaneId=Shader.PropertyToID("_CosmicAtlasPlane");
        /// <summary>
        /// 画像のガイドの Resources の場所（開発用プロジェクトだけにあり、配布物には含めない）。
        /// &lt;Id&gt;.png（星を除いた低解像度の RGBA、make_guides.py が作る）と &lt;Id&gt;Credit.txt（1行目 = 出典の表示、2行目 = ライセンス）。
        /// 無ければその星雲は手続き生成の形のままです。
        /// </summary>
        public const string GuideFolder="CosmicScaleGuides";
        private static RenderTexture s_Nebula,s_Galaxy;
        private static int s_GuidedMask;
        private static readonly System.Collections.Generic.Dictionary<string,(string credit,string license)> s_Credits=new System.Collections.Generic.Dictionary<string,(string,string)>();

        /// <summary>画像のガイドから形を作った天体なら、その出典（表示）とライセンス。</summary>
        public static bool TryGetCredit(string id,out string credit,out string license){
            if(s_Credits.TryGetValue(id,out var value)){credit=value.credit;license=value.license;return true;}
            credit=null;license=null;return false;
        }

        /// <summary>材質の _CosmicBody.w の値（焼いた形が無ければ 0）。</summary>
        public static int CodeOf(string id){
            foreach(Slab slab in All){if(slab.Id==id){return slab.Code;}}
            return 0;
        }

        /// <summary>Web は解像度を半分にします（GPU のメモリと起動時の生成時間を抑える）。</summary>
        public static int NebulaSize=>Application.platform==RuntimePlatform.WebGLPlayer?64:128;
        public static int GalaxyPlaneSize=>Application.platform==RuntimePlatform.WebGLPlayer?128:256;
        public static int GalaxyDepth=>Application.platform==RuntimePlatform.WebGLPlayer?16:32;

        /// <summary>まだ焼いていなければ（またはデバイスの喪失でテクスチャが消えていれば）焼いて、global に設定します。</summary>
        public static void EnsureBaked(ComputeShader bake){
            if(bake==null||!SystemInfo.supportsComputeShaders||!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32)){
                Shader.SetGlobalFloat(BakedId,0);return;
            }
            if(s_Nebula!=null&&s_Nebula.IsCreated()&&s_Galaxy!=null&&s_Galaxy.IsCreated()){Bind();return;}
            Release();
            int n=NebulaSize,g=GalaxyPlaneSize,d=GalaxyDepth;
            s_Nebula=Create("CosmicNebulaAtlas",n,n,n*NebulaSlabs);
            s_Galaxy=Create("CosmicGalaxyAtlas",g,g,d*GalaxySlabs);
            int nebulaKernel=bake.FindKernel("BakeNebula"),galaxyKernel=bake.FindKernel("BakeGalaxy"),guidedKernel=bake.FindKernel("BakeGuided");
            s_GuidedMask=0;s_Credits.Clear();
            foreach(Slab slab in All){
                RenderTexture target=slab.Galaxy?s_Galaxy:s_Nebula;
                int kernel=slab.Galaxy?galaxyKernel:nebulaKernel;
                if(!slab.Galaxy){
                    Texture2D guide=Resources.Load<Texture2D>(GuideFolder+"/"+slab.Id);
                    TextAsset credit=Resources.Load<TextAsset>(GuideFolder+"/"+slab.Id+"Credit");
                    // 出典を画面に出せないガイドは使いません（CC BY の表示義務）。
                    if(guide!=null&&credit!=null){
                        string[] lines=credit.text.Replace("\r","").Split('\n');
                        if(lines.Length>=2&&lines[0].Trim().Length>0){
                            kernel=guidedKernel;bake.SetTexture(kernel,GuideId,guide);
                            // 画像の正面をカメラ（比較の並びの −Z 側）へ向けるため、天体の向きを compute へ渡します。
                            int index=CosmicCatalog.IndexOf(slab.Id);
                            CosmicEntry entry=CosmicCatalog.All[index];
                            bake.SetMatrix(GuideRotationId,Matrix4x4.Rotate(CosmicLayout.OrientationOf(entry)));
                            // 主役のときのカメラの位置（天体の中心から、見た目の半径 = 1 の単位、世界の軸）。compute はこの点から
                            // 画像の面へ透視投影してガイドを読むので、主役の視点では奥行きがあっても筋にならず、画像どおりに見えます。
                            CosmicLayout layout=CosmicLayout.Default;
                            var hero=new CosmicShotState(CosmicCatalog.Count);
                            CosmicShot.Evaluate(layout,index,hero);
                            CosmicVector eye=CosmicMath.Difference(hero.CameraPosition,layout[index].Center)/entry.VisualRadiusMeters;
                            bake.SetVector(GuideEyeId,new Vector4((float)eye.X,(float)eye.Y,(float)eye.Z,0));
                            s_GuidedMask|=1<<slab.Index;s_Credits[slab.Id]=(lines[0].Trim(),lines[1].Trim());
                        }
                    }
                }
                int sx=slab.Galaxy?g:n,sy=slab.Galaxy?g:n,sz=slab.Galaxy?d:n;
                bake.SetTexture(kernel,TargetId,target);
                bake.SetInt(ShapeId,(int)slab.Shape);
                bake.SetFloat(SeedId,slab.Seed);
                bake.SetVector(ParametersId,slab.Parameters);
                bake.SetInt(OffsetId,slab.Index*sz);
                bake.SetInts(SizeId,sx,sy,sz);
                bake.Dispatch(kernel,(sx+3)/4,(sy+3)/4,(sz+3)/4);
            }
            // ミップマップ: スラブの奥行きは2の冪で、境界がミップの区切りと揃うので、隣のスラブと混ざりません。
            s_Nebula.GenerateMips();s_Galaxy.GenerateMips();
            Bind();
        }

        private static void Bind(){
            Shader.SetGlobalTexture(NebulaId,s_Nebula);Shader.SetGlobalTexture(GalaxyId,s_Galaxy);
            // x = 星雲のスラブ数、y = 銀河のスラブ数、z = 星雲の1スラブの格子数、w = 銀河の1スラブの奥行きの格子数。
            Shader.SetGlobalVector(AtlasInfoId,new Vector4(NebulaSlabs,GalaxySlabs,s_Nebula.width,s_Galaxy.volumeDepth/(float)GalaxySlabs));
            Shader.SetGlobalVector(PlaneId,new Vector4(s_Galaxy.width,0,0,0));
            Shader.SetGlobalFloat(GuidedMaskId,s_GuidedMask);
            Shader.SetGlobalFloat(BakedId,1);
        }

        private static RenderTexture Create(string name,int width,int height,int depth){
            var texture=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name=name,dimension=UnityEngine.Rendering.TextureDimension.Tex3D,volumeDepth=depth,enableRandomWrite=true,
                useMipMap=true,autoGenerateMips=false,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave,
            };
            texture.Create();
            return texture;
        }

        /// <summary>テクスチャを解放します（テストと、Scene を閉じたとき用）。</summary>
        public static void Release(){
            if(s_Nebula!=null){s_Nebula.Release();UnityEngine.Object.DestroyImmediate(s_Nebula);s_Nebula=null;}
            if(s_Galaxy!=null){s_Galaxy.Release();UnityEngine.Object.DestroyImmediate(s_Galaxy);s_Galaxy=null;}
        }
    }
}
