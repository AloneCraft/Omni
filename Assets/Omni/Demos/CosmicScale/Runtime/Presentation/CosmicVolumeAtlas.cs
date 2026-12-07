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
    /// 画像のガイドがある星雲は、ガイドの画像を配列のテクスチャ（_CosmicGuideArray）にもまとめます。形の模型（<see cref="ModelOf"/>、
    /// CosmicNebulaModels.hlsl）がある星雲は、画像の滑らかな下地を模型の体積に、細部を模型の厚さの無い曲面の上に置いて描き（CosmicGuidedNebula。
    /// 主役のカメラからの視線ごとの曲面の重みの合計と体積の密度の積分を _CosmicGuideColumn に焼いて割り、正面を画像に一致させる）、
    /// 模型の無い星雲はカメラへ向く 1 枚の面で描きます（CosmicGuidedCards）。形の模型がある星雲は、ガイドから除いた星の一覧（CosmicGuideLibrary）を
    /// 配列のテクスチャ（_CosmicNebulaStars）にまとめ、星の数を _CosmicGuideModel の z に入れます（CosmicNebulaStars.shader が点で描く）。
    /// 配列を作れない環境（ガイドの寸法・形式が揃わない、テクスチャの複写ができない）では、焼いた体積で描きます。
    /// 画像のガイドが無い環境（配布物）では、形の模型がある星雲の正面の絵を、模型から手続きで作ります（<see cref="CreateProceduralGuides"/>、
    /// CosmicVolumeBake.compute の BakeProceduralGuide）。同じ配列・同じ描き方（CosmicGuidedNebula）で描くので、横や上から見ても立体です。
    /// 星も手続きで作ります（<see cref="CosmicNebulaProceduralStars"/>）。出典の表示はありません。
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
        private static readonly int GuideArrayId=Shader.PropertyToID("_CosmicGuideArray");
        private static readonly int GuideBasisId=Shader.PropertyToID("_CosmicGuideBasis");
        private static readonly int GuideCardsId=Shader.PropertyToID("_CosmicGuideCards");
        private static readonly int GuideInfoId=Shader.PropertyToID("_CosmicGuideInfo");
        private static readonly int GuideModelId=Shader.PropertyToID("_CosmicGuideModel");
        private static readonly int GuideColumnId=Shader.PropertyToID("_CosmicGuideColumn");
        private static readonly int ColumnTargetId=Shader.PropertyToID("_ColumnTarget");
        private static readonly int ColumnSizeId=Shader.PropertyToID("_ColumnSize");
        private static readonly int ColumnSliceId=Shader.PropertyToID("_ColumnSlice");
        private static readonly int ColumnModelId=Shader.PropertyToID("_ColumnModel");
        private static readonly int MipSourceId=Shader.PropertyToID("_MipSource");
        private static readonly int MipTargetId=Shader.PropertyToID("_MipTarget");
        private static readonly int MipSourceSizeId=Shader.PropertyToID("_MipSourceSize");
        private static readonly int MipTargetSizeId=Shader.PropertyToID("_MipTargetSize");
        private static readonly int ProcRawTargetId=Shader.PropertyToID("_ProcRawTarget");
        private static readonly int ProcRawSourceId=Shader.PropertyToID("_ProcRawSource");
        private static readonly int ProcGuideTargetId=Shader.PropertyToID("_ProcGuideTarget");
        private static readonly int ProcSizeId=Shader.PropertyToID("_ProcSize");
        private static readonly int ProcSliceId=Shader.PropertyToID("_ProcSlice");
        private static readonly int ProcTopMipId=Shader.PropertyToID("_ProcTopMip");
        private static readonly int ProcTargetMeanId=Shader.PropertyToID("_ProcTargetMean");
        private static readonly int GuideMipSourceId=Shader.PropertyToID("_GuideMipSource");
        private static readonly int GuideMipTargetId=Shader.PropertyToID("_GuideMipTarget");
        private static readonly int GuideMipSourceLevelId=Shader.PropertyToID("_GuideMipSourceLevel");
        private static readonly int GuideMipSizeId=Shader.PropertyToID("_GuideMipSize");
        private static readonly int GuideMipSlicesId=Shader.PropertyToID("_GuideMipSlices");
        private static readonly int NebulaStarsId=Shader.PropertyToID("_CosmicNebulaStars");
        private static readonly int NebulaStarsInfoId=Shader.PropertyToID("_CosmicNebulaStarsInfo");
        /// <summary>星雲の星のテクスチャの 1 行の星の数（1 つの星は 2 画素）。</summary>
        public const int StarsPerRow=256;
        /// <summary>1 つの星雲の星の数の上限（星の一覧は明るい順なので、超えた分は暗い星から落とします）。星のメッシュの四角形の数と同じ。</summary>
        public const int MaxStars=8192;
        private static Texture2DArray s_Stars,s_EmptyStars;
        /// <summary>_CosmicGuideBasis の行数（星雲のスラブ 16 個 × 3 行）。シェーダーの配列の長さと同じ。</summary>
        public const int GuideBasisRows=48;
        private static RenderTexture s_Nebula,s_Galaxy;
        private static readonly System.Collections.Generic.List<RenderTexture> s_MipScratch=new System.Collections.Generic.List<RenderTexture>();
        private static int s_MipScratchFrame;
        /// <summary>ミップの作業用のテクスチャを破棄するまで待つフレーム数（GPU が使い終わるまで）。</summary>
        private const int MipScratchReleaseFrames=3;
        private static Texture2DArray s_GuideArray,s_EmptyGuideArray;
        /// <summary>手続きのガイド（画像のガイドが無い環境）。スライス = 星雲のスラブの番号、RGBA を平方根で符号化（画像のガイドと同じ）。</summary>
        private static RenderTexture s_ProceduralGuide;
        /// <summary>
        /// 画像のガイドがあっても手続きのガイドで描きます（開発用。配布物の見た目を開発用のプロジェクトで確かめるため。
        /// 変えたら <see cref="Release"/> で焼き直す）。
        /// </summary>
        public static bool PreferProceduralGuides;
        /// <summary>手続きのガイドの明るさ（最大の成分）の、画像全体の平均の目安。画像のガイドの平均（0.05〜0.19）と同じ程度。</summary>
        public const float ProceduralGuideMean=0.16f;
        private static readonly Vector4[] s_GuideBasis=new Vector4[GuideBasisRows];
        /// <summary>_CosmicGuideModel の長さ（星雲のスラブ 16 個）。シェーダーの配列の長さと同じ。</summary>
        public const int GuideModelRows=16;
        /// <summary>形の模型の視線ごとの積分の一辺の画素数。模型は滑らかなので画像（1024²）より粗くてよい。</summary>
        public const int GuideColumnSize=512;
        private static readonly Vector4[] s_GuideModel=new Vector4[GuideModelRows];
        private static RenderTexture s_GuideColumn;

        /// <summary>
        /// 画像のガイドの星雲の形の模型の番号（CosmicNebulaModels.hlsl の COSMIC_NEBULA_MODEL_*）。0 は模型なし（1 枚の面で描く）。
        /// 模型は DevelopmentDocs/Plans/CosmicNebula3D.md の段階に沿って足します。
        /// </summary>
        public static int ModelOf(string id)=>id switch{"Ring"=>1,"Helix"=>2,"CatsEye"=>3,"Crab"=>4,"Orion"=>5,"Eagle"=>6,"Tarantula"=>7,_=>0};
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
        /// <summary>手続きのガイドの一辺（画像のガイドと同じ 1024²。Web は半分）。</summary>
        public static int ProceduralGuideSize=>Application.platform==RuntimePlatform.WebGLPlayer?512:1024;

        /// <summary>まだ焼いていなければ（またはデバイスの喪失でテクスチャが消えていれば）焼いて、global に設定します。</summary>
        public static void EnsureBaked(ComputeShader bake){
            if(bake==null||!SystemInfo.supportsComputeShaders||!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32)){
                Shader.SetGlobalFloat(BakedId,0);return;
            }
            if(s_Nebula!=null&&s_Nebula.IsCreated()&&s_Galaxy!=null&&s_Galaxy.IsCreated()&&(s_GuideColumn==null||s_GuideColumn.IsCreated())&&
               (s_ProceduralGuide==null||s_ProceduralGuide.IsCreated())){
                if(s_MipScratch.Count>0&&Time.frameCount-s_MipScratchFrame>=MipScratchReleaseFrames){ReleaseMipScratch();}
                Bind();return;
            }
            Release();
            int n=NebulaSize,g=GalaxyPlaneSize,d=GalaxyDepth;
            s_Nebula=Create("CosmicNebulaAtlas",n,n,n*NebulaSlabs);
            s_Galaxy=Create("CosmicGalaxyAtlas",g,g,d*GalaxySlabs);
            int nebulaKernel=bake.FindKernel("BakeNebula"),galaxyKernel=bake.FindKernel("BakeGalaxy"),guidedKernel=bake.FindKernel("BakeGuided");
            // 画像のガイドの一覧（開発用、CosmicGuideLibrary）。無ければ、形の模型がある星雲は手続きのガイドで、それ以外は手続き生成の形で描きます。
            CosmicGuideLibrary library=PreferProceduralGuides?null:CosmicGuideLibrary.Find();
            bool procedural=library==null&&ProceduralGuidesSupported;
            s_GuidedMask=0;s_Credits.Clear();
            var guides=new System.Collections.Generic.List<(int Index,Texture2D Guide)>();
            var proceduralSlabs=new System.Collections.Generic.List<Slab>();
            var eyes=new System.Collections.Generic.Dictionary<int,Vector3>();
            Array.Clear(s_GuideBasis,0,s_GuideBasis.Length);
            Array.Clear(s_GuideModel,0,s_GuideModel.Length);
            foreach(Slab slab in All){
                RenderTexture target=slab.Galaxy?s_Galaxy:s_Nebula;
                int kernel=slab.Galaxy?galaxyKernel:nebulaKernel;
                if(!slab.Galaxy){
                    Texture2D guide=null;TextAsset credit=null;
                    // 出典を画面に出せないガイドは使いません（CC BY の表示義務）。
                    if(library!=null&&library.TryGet(slab.Id,out guide,out credit)&&credit!=null){
                        string[] lines=credit.text.Replace("\r","").Split('\n');
                        if(lines.Length>=2&&lines[0].Trim().Length>0){
                            kernel=guidedKernel;bake.SetTexture(kernel,GuideId,guide);
                            // 画像の正面をカメラ（比較の並びの −Z 側）へ向けるため、天体の向きを compute へ渡します。
                            Matrix4x4 rotation=PlaceGuide(slab,eyes);
                            bake.SetMatrix(GuideRotationId,rotation);
                            Vector3 eye=eyes[slab.Index];
                            bake.SetVector(GuideEyeId,new Vector4(eye.x,eye.y,eye.z,0));
                            guides.Add((slab.Index,guide));
                            s_GuidedMask|=1<<slab.Index;s_Credits[slab.Id]=(lines[0].Trim(),lines[1].Trim());
                        }
                    }else if(procedural&&ModelOf(slab.Id)>0){
                        // 配布物: 形の模型から作る手続きのガイド。3次元の atlas のスラブは手続き生成の形のまま（ガイドの配列で描くので使わない）。
                        PlaceGuide(slab,eyes);
                        proceduralSlabs.Add(slab);
                        s_GuidedMask|=1<<slab.Index;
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
            BuildMipmaps(bake,s_Nebula);BuildMipmaps(bake,s_Galaxy);
            s_GuideArray=CreateGuideArray(guides);
            if(s_GuideArray!=null||proceduralSlabs.Count>0){BakeGuideColumns(bake,eyes);}
            if(s_GuideArray==null&&proceduralSlabs.Count>0&&s_GuideColumn!=null){s_ProceduralGuide=CreateProceduralGuides(bake,proceduralSlabs,eyes);}
            if(s_GuideArray==null&&s_ProceduralGuide==null){s_GuidedMask=0;}
            s_Stars=s_GuideColumn!=null?CreateStarArray(library,s_ProceduralGuide!=null):null;
            Bind();
        }

        /// <summary>手続きのガイドを作れる環境か（compute で 8 bit と半精度の 2 次元の配列へ書ける）。</summary>
        private static bool ProceduralGuidesSupported=>SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)&&
                                                     SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32);

        /// <summary>
        /// ガイドの星雲の、画像の面の軸と主役のときのカメラの位置を決め、_CosmicGuideBasis と eyes に入れて、回転（物体の座標から画像の面の座標へ）を返します。
        /// 画像の正面は比較の並びの −Z 側（カメラの側）を向きます。カメラの位置は天体の中心から、見た目の半径 = 1 の単位、世界の軸です。
        /// compute と描くシェーダーは、この点から画像の面へ透視投影してガイドを読むので、主役の視点では奥行きがあっても画像どおりに見えます。
        /// </summary>
        private static Matrix4x4 PlaceGuide(Slab slab,System.Collections.Generic.Dictionary<int,Vector3> eyes){
            int index=CosmicCatalog.IndexOf(slab.Id);
            CosmicEntry entry=CosmicCatalog.All[index];
            Matrix4x4 rotation=Matrix4x4.Rotate(CosmicLayout.OrientationOf(entry));
            CosmicLayout layout=CosmicLayout.Default;
            var hero=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(layout,index,hero);
            CosmicVector eye=CosmicMath.Difference(hero.CameraPosition,layout[index].Center)/entry.VisualRadiusMeters;
            eyes[slab.Index]=new Vector3((float)eye.X,(float)eye.Y,(float)eye.Z);
            // 描くシェーダーへ、画像の軸（回転の行 = q の座標での画像の x・y・奥行き）と、w に主役のカメラの位置を渡します。
            for(int row=0;row<3;row++){Vector4 r=rotation.GetRow(row);s_GuideBasis[slab.Index*3+row]=new Vector4(r.x,r.y,r.z,(float)(row==0?eye.X:row==1?eye.Y:eye.Z));}
            return rotation;
        }

        /// <summary>
        /// 形の模型がある星雲の手続きのガイド（画像のガイドと同じ形式: RGB = 星を除いた線形の色、A = 塵、平方根で符号化、ミップ付き）を作ります。
        /// 1. BakeProceduralGuide: 主役の視線ごとに模型の曲面と下地の体積の光を足した、生の明るさ（半精度）。
        /// 2. 生の明るさのミップを作り、最上段（1×1 = 画像全体の平均）から露出を決めます。
        /// 3. ToneProceduralGuide: 平均が <see cref="ProceduralGuideMean"/> の程度になるよう 1 − exp(−倍率 × 明るさ) で丸め、8 bit へ書きます。
        /// 4. ガイドのミップを作ります（画像のガイドの取り込みと同じく、平方根で符号化した値の平均）。
        /// ミップは compute で作ります（Unity の GenerateMips は WebGPU で配列のテクスチャを扱えないことがあったため。<see cref="BuildMipmaps"/> と同じ理由）。
        /// </summary>
        private static RenderTexture CreateProceduralGuides(ComputeShader bake,System.Collections.Generic.List<Slab> slabs,System.Collections.Generic.Dictionary<int,Vector3> eyes){
            int size=ProceduralGuideSize,slices=0;
            foreach(Slab slab in slabs){slices=Math.Max(slices,slab.Index+1);}
            RenderTexture raw=CreateGuideArrayTexture("CosmicProceduralGuideRaw",size,slices,RenderTextureFormat.ARGBHalf);
            RenderTexture guide=CreateGuideArrayTexture("CosmicProceduralGuide",size,slices,RenderTextureFormat.ARGB32);
            int bakeKernel=bake.FindKernel("BakeProceduralGuide"),toneKernel=bake.FindKernel("ToneProceduralGuide");
            bake.SetInt(ProcSizeId,size);
            bake.SetTexture(bakeKernel,ProcRawTargetId,raw);
            foreach(Slab slab in slabs){
                Vector3 eye=eyes[slab.Index];
                bake.SetVector(GuideEyeId,new Vector4(eye.x,eye.y,eye.z,0));
                bake.SetInt(ProcSliceId,slab.Index);
                bake.SetInt(ColumnModelId,ModelOf(slab.Id));
                bake.SetFloat(SeedId,slab.Seed);
                bake.Dispatch(bakeKernel,(size+7)/8,(size+7)/8,1);
            }
            BuildGuideMipmaps(bake,raw,slices);
            bake.SetTexture(toneKernel,ProcRawSourceId,raw);
            bake.SetTexture(toneKernel,ProcGuideTargetId,guide);
            bake.SetInt(ProcTopMipId,raw.mipmapCount-1);
            bake.SetFloat(ProcTargetMeanId,ProceduralGuideMean);
            foreach(Slab slab in slabs){
                bake.SetInt(ProcSliceId,slab.Index);
                bake.Dispatch(toneKernel,(size+7)/8,(size+7)/8,1);
            }
            BuildGuideMipmaps(bake,guide,slices);
            // 生の明るさは、GPU が使い終わるまで（数フレーム後の EnsureBaked まで）残します。
            s_MipScratch.Add(raw);
            return guide;
        }

        private static RenderTexture CreateGuideArrayTexture(string name,int size,int slices,RenderTextureFormat format){
            var texture=new RenderTexture(size,size,0,format,RenderTextureReadWrite.Linear){
                name=name,dimension=UnityEngine.Rendering.TextureDimension.Tex2DArray,volumeDepth=slices,enableRandomWrite=true,
                useMipMap=true,autoGenerateMips=false,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave,
            };
            texture.Create();
            return texture;
        }

        /// <summary>
        /// 2次元の配列のテクスチャのミップを compute で作ります（CosmicVolumeBake.compute の DownsampleGuide・StoreGuideMip）。
        /// 1段ごとに、前の段の 2×2 の平均を作業用のテクスチャへ書き、それをその段へ写します（同じテクスチャを読みと書きに同時に結び付けない）。
        /// </summary>
        private static void BuildGuideMipmaps(ComputeShader bake,RenderTexture texture,int slices){
            int downsample=bake.FindKernel("DownsampleGuide"),store=bake.FindKernel("StoreGuideMip");
            bake.SetInt(GuideMipSlicesId,slices);
            for(int level=1;level<texture.mipmapCount;level++){
                int size=Math.Max(1,texture.width>>level);
                var scratch=new RenderTexture(size,size,0,texture.format,RenderTextureReadWrite.Linear){
                    name=texture.name+"Mip"+level,dimension=UnityEngine.Rendering.TextureDimension.Tex2DArray,volumeDepth=slices,enableRandomWrite=true,
                    useMipMap=false,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point,hideFlags=HideFlags.DontSave,
                };
                scratch.Create();
                bake.SetTexture(downsample,GuideMipSourceId,texture);
                bake.SetTexture(downsample,GuideMipTargetId,scratch);
                bake.SetInt(GuideMipSourceLevelId,level-1);
                bake.SetInts(GuideMipSizeId,size,size);
                bake.Dispatch(downsample,(size+7)/8,(size+7)/8,slices);
                bake.SetTexture(store,GuideMipSourceId,scratch);
                bake.SetTexture(store,GuideMipTargetId,texture,level);
                bake.Dispatch(store,(size+7)/8,(size+7)/8,slices);
                s_MipScratch.Add(scratch);
            }
            s_MipScratchFrame=Time.frameCount;
        }

        private static void Bind(){
            Shader.SetGlobalTexture(NebulaId,s_Nebula);Shader.SetGlobalTexture(GalaxyId,s_Galaxy);
            // x = 星雲のスラブ数、y = 銀河のスラブ数、z = 星雲の1スラブの格子数、w = 銀河の1スラブの奥行きの格子数。
            Shader.SetGlobalVector(AtlasInfoId,new Vector4(NebulaSlabs,GalaxySlabs,s_Nebula.width,s_Galaxy.volumeDepth/(float)GalaxySlabs));
            Shader.SetGlobalVector(PlaneId,new Vector4(s_Galaxy.width,0,0,0));
            Shader.SetGlobalFloat(GuidedMaskId,s_GuidedMask);
            Shader.SetGlobalVectorArray(GuideBasisId,s_GuideBasis);
            Texture guideTexture=s_GuideArray!=null?s_GuideArray:(Texture)s_ProceduralGuide;
            bool cards=guideTexture!=null;
            if(!cards&&s_EmptyGuideArray==null){
                // 層で描かない環境でも、シェーダーの配列のテクスチャには何かを結び付けておきます（未設定の警告を出さない）。
                s_EmptyGuideArray=new Texture2DArray(1,1,1,TextureFormat.RGBA32,false,true){name="CosmicGuideArrayEmpty",hideFlags=HideFlags.DontSave};
                s_EmptyGuideArray.SetPixels(new[]{Color.clear},0);s_EmptyGuideArray.Apply(false,true);
            }
            Texture bound=cards?guideTexture:s_EmptyGuideArray;
            Shader.SetGlobalTexture(GuideArrayId,bound);
            Shader.SetGlobalVector(GuideInfoId,new Vector4(bound.width,bound.mipmapCount,0,0));
            Shader.SetGlobalFloat(GuideCardsId,cards?1:0);
            Shader.SetGlobalVectorArray(GuideModelId,s_GuideModel);
            // 積分のテクスチャが無いとき（模型が無い）も、シェーダーの配列のテクスチャには何かを結び付けておきます。
            Shader.SetGlobalTexture(GuideColumnId,s_GuideColumn!=null?s_GuideColumn:(Texture)bound);
            // 星の一覧が無いとき（配布物）も、シェーダーの配列のテクスチャには何かを結び付けておきます（星の数は 0）。
            if(s_Stars==null&&s_EmptyStars==null){
                s_EmptyStars=new Texture2DArray(2,1,1,TextureFormat.RGBA32,false,true){name="CosmicNebulaStarsEmpty",filterMode=FilterMode.Point,hideFlags=HideFlags.DontSave};
                s_EmptyStars.SetPixels(new[]{Color.clear,Color.clear},0);s_EmptyStars.Apply(false,true);
            }
            Shader.SetGlobalTexture(NebulaStarsId,s_Stars!=null?s_Stars:s_EmptyStars);
            Shader.SetGlobalVector(NebulaStarsInfoId,new Vector4(StarsPerRow,0,0,0));
            Shader.SetGlobalFloat(BakedId,1);
        }

        /// <summary>
        /// 形の模型がある星雲の星の一覧を、配列のテクスチャ（スライス = 星雲のスラブの番号）へ入れ、星の数を _CosmicGuideModel の z に入れます。
        /// 手続きのガイドで描くとき（procedural）は、星も手続きで作ります（<see cref="CosmicNebulaProceduralStars"/>）。
        /// 星の一覧が 1 つも無いか、浮動小数のテクスチャが使えない環境では null（星を描かない）。
        /// </summary>
        private static Texture2DArray CreateStarArray(CosmicGuideLibrary library,bool procedural){
            if((library==null&&!procedural)||!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat)){return null;}
            var lists=new System.Collections.Generic.List<(int Index,Color[] Texels,int Count)>();
            int slices=0,rows=1;
            foreach(Slab slab in All){
                if(slab.Galaxy||s_GuideModel[slab.Index].x<0.5f){continue;}
                var texels=new Color[StarsPerRow*2*(MaxStars/StarsPerRow)];
                int count;
                if(procedural){count=CosmicNebulaProceduralStars.Write(ModelOf(slab.Id),slab.Seed,texels);}
                else if(library.TryGetStars(slab.Id,out TextAsset stars)){count=WriteStars(stars.text,texels,slab.Seed);}
                else{continue;}
                if(count==0){continue;}
                lists.Add((slab.Index,texels,count));
                slices=Math.Max(slices,slab.Index+1);rows=Math.Max(rows,(count+StarsPerRow-1)/StarsPerRow);
            }
            if(lists.Count==0){return null;}
            var array=new Texture2DArray(StarsPerRow*2,rows,slices,TextureFormat.RGBAFloat,false,true){
                name="CosmicNebulaStars",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point,hideFlags=HideFlags.DontSave,
            };
            int width=StarsPerRow*2;
            foreach(var (index,texels,count) in lists){
                var slice=new Color[width*rows];
                Array.Copy(texels,slice,Math.Min(slice.Length,texels.Length));
                array.SetPixels(slice,index);
                s_GuideModel[index].z=count;
            }
            array.Apply(false,true);
            return array;
        }

        /// <summary>
        /// 星の一覧（CSV、1 行目が列の名前。px, py, r, g, b は必須、z は任意）を、星雲の星のテクスチャの画素の並び（星 k の 2 画素は
        /// 行 k / <see cref="StarsPerRow"/> の 2 (k mod <see cref="StarsPerRow"/>) と +1）へ書き、星の数を返します。
        /// 1 つ目の画素 = (px, py, z, 一様乱数)、2 つ目 = (r, g, b, 0)。z が無い星は 9（模型の密度から奥行きを選ぶ）。
        /// 乱数は星雲のシードと星の番号から決めます（毎回同じ奥行き）。<see cref="MaxStars"/> を超えた行と、数値の読めない行は使いません。
        /// gaia の列（任意、GuideSources/gaia_members.py）が foreground か background の星は、Gaia の距離で星雲より明らかに手前・奥なので使いません
        /// （背景の星は空が描く）。それ以外（member・nodistance・unmatched・空）は星雲の仲間として描きます。
        /// </summary>
        public static int WriteStars(string csv,Color[] texels,int seed){
            string[] lines=csv.Replace("\r","").Split('\n');
            if(lines.Length==0){return 0;}
            string[] header=lines[0].Split(',');
            int Column(string name)=>Array.IndexOf(header,name);
            int px=Column("px"),py=Column("py"),r=Column("r"),g=Column("g"),b=Column("b"),z=Column("z"),gaia=Column("gaia");
            if(px<0||py<0||r<0||g<0||b<0){return 0;}
            int capacity=Math.Min(MaxStars,texels.Length/2);
            int count=0;
            var invariant=System.Globalization.CultureInfo.InvariantCulture;
            const System.Globalization.NumberStyles style=System.Globalization.NumberStyles.Float;
            for(int line=1;line<lines.Length&&count<capacity;line++){
                string[] cells=lines[line].Split(',');
                if(cells.Length<header.Length){continue;}
                if(gaia>=0&&(cells[gaia]=="foreground"||cells[gaia]=="background")){continue;}
                if(!float.TryParse(cells[px],style,invariant,out float x)||!float.TryParse(cells[py],style,invariant,out float y)||
                   !float.TryParse(cells[r],style,invariant,out float red)||!float.TryParse(cells[g],style,invariant,out float green)||
                   !float.TryParse(cells[b],style,invariant,out float blue)){continue;}
                float depth=9;
                if(z>=0&&float.TryParse(cells[z],style,invariant,out float fixedDepth)&&Math.Abs(fixedDepth)<=1.5f){depth=fixedDepth;}
                int texel=(count/StarsPerRow)*StarsPerRow*2+(count%StarsPerRow)*2;
                texels[texel]=new Color(x,y,depth,StarRandom(seed,count));
                texels[texel+1]=new Color(red,green,blue,0);
                count++;
            }
            return count;
        }

        /// <summary>星ごとの一様乱数 [0, 1)（整数のハッシュ）。</summary>
        public static float StarRandom(int seed,int index){
            uint h=(uint)seed*0x9E3779B9u^(uint)index*0x85EBCA6Bu;
            h^=h>>16;h*=0x7FEB352Du;h^=h>>15;h*=0x846CA68Bu;h^=h>>16;
            return (h>>8)*(1f/16777216f);
        }

        /// <summary>
        /// 形の模型がある画像のガイドの星雲について、主役のカメラからの視線ごとの曲面の重みの合計、塵の層を載せる交点、下地の体積の密度の積分を焼きます
        /// （CosmicVolumeBake.compute の BakeGuideColumn）。層の番号と模型の番号を _CosmicGuideModel に入れます。
        /// </summary>
        private static void BakeGuideColumns(ComputeShader bake,System.Collections.Generic.Dictionary<int,Vector3> eyes){
            var modeled=new System.Collections.Generic.List<(int Index,int Model)>();
            foreach(Slab slab in All){
                if(slab.Galaxy||(s_GuidedMask&(1<<slab.Index))==0||!eyes.ContainsKey(slab.Index)){continue;}
                int model=ModelOf(slab.Id);
                if(model>0){modeled.Add((slab.Index,model));}
            }
            if(modeled.Count==0||!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)){return;}
            s_GuideColumn=new RenderTexture(GuideColumnSize,GuideColumnSize,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){
                name="CosmicGuideColumn",dimension=UnityEngine.Rendering.TextureDimension.Tex2DArray,volumeDepth=modeled.Count,enableRandomWrite=true,
                useMipMap=false,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave,
            };
            s_GuideColumn.Create();
            int kernel=bake.FindKernel("BakeGuideColumn");
            bake.SetTexture(kernel,ColumnTargetId,s_GuideColumn);
            bake.SetInt(ColumnSizeId,GuideColumnSize);
            for(int slice=0;slice<modeled.Count;slice++){
                var (index,model)=modeled[slice];
                Vector3 eye=eyes[index];
                bake.SetVector(GuideEyeId,new Vector4(eye.x,eye.y,eye.z,0));
                bake.SetInt(ColumnSliceId,slice);
                bake.SetInt(ColumnModelId,model);
                bake.Dispatch(kernel,(GuideColumnSize+7)/8,(GuideColumnSize+7)/8,1);
                s_GuideModel[index]=new Vector4(model,slice,0,0);
            }
        }

        /// <summary>層で描くか（ガイドの配列があるか）。</summary>
        public static bool GuideCardsAvailable=>s_GuideArray!=null||s_ProceduralGuide!=null;

        /// <summary>手続きのガイド（画像のガイドが無い環境で作る、形の模型の正面の絵）で描いているか。</summary>
        public static bool ProceduralGuidesActive=>s_ProceduralGuide!=null;

        /// <summary>手続きのガイド（無ければ null）。検証用。</summary>
        public static RenderTexture ProceduralGuide=>s_ProceduralGuide;

        /// <summary>ガイドで描く星雲のスラブの番号の組（ビット）。検証用。</summary>
        public static int GuidedMask=>s_GuidedMask;

        /// <summary>
        /// ガイドの画像を配列のテクスチャへ GPU で複写します（スライス = 星雲のスラブの番号）。寸法・形式・ミップの数が揃わないか、
        /// テクスチャの複写ができない環境では null（焼いた体積で描く）。
        /// </summary>
        private static Texture2DArray CreateGuideArray(System.Collections.Generic.List<(int Index,Texture2D Guide)> guides){
            if(guides.Count==0||SystemInfo.copyTextureSupport==UnityEngine.Rendering.CopyTextureSupport.None){return null;}
            Texture2D first=guides[0].Guide;
            int slices=0;
            foreach(var (index,guide) in guides){
                if(guide.width!=first.width||guide.height!=first.height||guide.format!=first.format||guide.mipmapCount!=first.mipmapCount){
                    Debug.LogWarning("[CosmicScale] 画像のガイドの寸法・形式が揃わないので、星雲は焼いた体積で描きます: "+guide.name);
                    return null;
                }
                slices=Math.Max(slices,index+1);
            }
            var array=new Texture2DArray(first.width,first.height,slices,first.format,first.mipmapCount>1,true){
                name="CosmicGuideArray",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave,
            };
            foreach(var (index,guide) in guides){Graphics.CopyTexture(guide,0,array,index);}
            return array;
        }

        /// <summary>
        /// 3次元の atlas のミップマップを compute（CosmicVolumeBake.compute の DownsampleVolume・StoreVolumeMip）で作ります。
        /// Unity の GenerateMips は WebGPU（Unity 6.6）で 3次元のテクスチャを 2次元の配列として扱い、検証のエラー（配列の範囲の誤り、
        /// 3次元の描画先の depthSlice 未指定）になって、そのコマンドバッファごと捨てられました。ミップを作らないと、シェーダーが粗い段を
        /// 選ぶ所（画素が格子より大きい所）で 0 段の格子を点で拾い、体積が細かいノイズ（冒頭の月面のざらつき）になります。
        /// どの環境でも同じ経路で作り、Windows の結果で WebGPU の経路も確かめられるようにします。
        /// </summary>
        private static void BuildMipmaps(ComputeShader bake,RenderTexture atlas){
            int downsample=bake.FindKernel("DownsampleVolume"),store=bake.FindKernel("StoreVolumeMip");
            Texture source=atlas;
            int sourceWidth=atlas.width,sourceHeight=atlas.height,sourceDepth=atlas.volumeDepth;
            for(int level=1;level<atlas.mipmapCount;level++){
                int width=Math.Max(1,atlas.width>>level),height=Math.Max(1,atlas.height>>level),depth=Math.Max(1,atlas.volumeDepth>>level);
                RenderTexture scratch=CreateVolume(atlas.name+"Mip"+level,width,height,depth,false);
                bake.SetTexture(downsample,MipSourceId,source);
                bake.SetTexture(downsample,MipTargetId,scratch);
                bake.SetInts(MipSourceSizeId,sourceWidth,sourceHeight,sourceDepth);
                bake.SetInts(MipTargetSizeId,width,height,depth);
                bake.Dispatch(downsample,(width+3)/4,(height+3)/4,(depth+3)/4);
                bake.SetTexture(store,MipSourceId,scratch);
                bake.SetTexture(store,MipTargetId,atlas,level);
                bake.Dispatch(store,(width+3)/4,(height+3)/4,(depth+3)/4);
                // 作業用のテクスチャは、GPU が使い終わるまで（数フレーム後の EnsureBaked まで）残します。
                // 送信前のコマンドが使うテクスチャをすぐ破棄すると、WebGPU では送信が検証のエラーになるため。
                s_MipScratch.Add(scratch);
                source=scratch;sourceWidth=width;sourceHeight=height;sourceDepth=depth;
            }
            s_MipScratchFrame=Time.frameCount;
        }

        private static void ReleaseMipScratch(){
            foreach(RenderTexture scratch in s_MipScratch){if(scratch!=null){scratch.Release();UnityEngine.Object.DestroyImmediate(scratch);}}
            s_MipScratch.Clear();
        }

        private static RenderTexture Create(string name,int width,int height,int depth)=>CreateVolume(name,width,height,depth,true);

        private static RenderTexture CreateVolume(string name,int width,int height,int depth,bool mipmaps){
            var texture=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name=name,dimension=UnityEngine.Rendering.TextureDimension.Tex3D,volumeDepth=depth,enableRandomWrite=true,
                useMipMap=mipmaps,autoGenerateMips=false,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave,
            };
            texture.Create();
            return texture;
        }

        /// <summary>テクスチャを解放します（テストと、Scene を閉じたとき用）。</summary>
        public static void Release(){
            ReleaseMipScratch();
            if(s_Nebula!=null){s_Nebula.Release();UnityEngine.Object.DestroyImmediate(s_Nebula);s_Nebula=null;}
            if(s_Galaxy!=null){s_Galaxy.Release();UnityEngine.Object.DestroyImmediate(s_Galaxy);s_Galaxy=null;}
            if(s_GuideArray!=null){UnityEngine.Object.DestroyImmediate(s_GuideArray);s_GuideArray=null;}
            if(s_ProceduralGuide!=null){s_ProceduralGuide.Release();UnityEngine.Object.DestroyImmediate(s_ProceduralGuide);s_ProceduralGuide=null;}
            if(s_GuideColumn!=null){s_GuideColumn.Release();UnityEngine.Object.DestroyImmediate(s_GuideColumn);s_GuideColumn=null;}
            if(s_Stars!=null){UnityEngine.Object.DestroyImmediate(s_Stars);s_Stars=null;}
            Array.Clear(s_GuideModel,0,s_GuideModel.Length);
        }
    }
}
