using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Tether（惑星の中心の Logical Transform、回転なし）に付き、イシュアの索と摺動子を実行時に作ります（Scene には保存しない）。
    /// 形は AsteriaTetherModel が衛星の実際の位置（衛星の Logical Transform）から決めます。衛星が RelayoutDistance より動いたら作り直します
    /// （衛星は場面の切り替えで暦から置き直す設計なので、毎フレームは動かない前提）。
    /// 索の区間は AsteriaStructure の種類 0（トラスの弦材と区切り。弦材の模様の幅は材質の値 PatternWidth）、摺動子は種類 1（軌道都市と同じ灯りの帯。材質の灯りを強くして光点にする）。
    /// 区間と摺動子は Logical の子として置き、BRG に登録します（AsteriaTileSet。片付けは登録を解除して 30 フレーム後に破棄）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaTether:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>作り直す衛星の移動の大きさ（m）。</summary>
        public const double RelayoutDistance=1000;
        /// <summary>摺動子のメッシュの三角形の辺（m）。</summary>
        private const float SliderEdge=2000;

        [SerializeField]private AsteriaShading m_Shading;
        /// <summary>索を持つ衛星（イシュア）の Logical Transform。</summary>
        [SerializeField]private L.Transform m_Moon;
        [SerializeField]private Material m_TetherMaterial;
        [SerializeField]private Material m_SliderMaterial;

        private AsteriaTetherModel m_Model;
        private AsteriaTileSet m_TetherTiles;
        private AsteriaTileSet m_SliderTiles;
        private long m_NextKey;
        private bool m_Placed;
        private double m_MoonX,m_MoonY,m_MoonZ;

        /// <summary>いまの形（作る前は null）。</summary>
        public AsteriaTetherShape Shape{get;private set;}
        /// <summary>作った索の区間と摺動子の数。</summary>
        public int PieceCount=>this.m_TetherTiles?.Count??0;
        public int SliderCount=>this.m_SliderTiles?.Count??0;

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,L.Transform moon,Material tetherMaterial,Material sliderMaterial){
            this.m_Shading=shading;
            this.m_Moon=moon;
            this.m_TetherMaterial=tetherMaterial;
            this.m_SliderMaterial=sliderMaterial;
        }

        /// <summary>実行時に作る区間の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_TetherMaterial!=null){destination.Add(this.m_TetherMaterial);}
            if(this.m_SliderMaterial!=null){destination.Add(this.m_SliderMaterial);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Moon==null||this.m_TetherMaterial==null||this.m_SliderMaterial==null){
                Debug.LogError("[Asteria] 索の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Model=new AsteriaTetherModel(this.m_Shading.World);
            this.m_TetherTiles=new AsteriaTileSet(this.transform,"Tether",this.m_TetherMaterial);
            this.m_SliderTiles=new AsteriaTileSet(this.transform,"Slider",this.m_SliderMaterial);
            this.UpdatePlacement();
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.UpdatePlacement();
            this.m_TetherTiles.Flush(false);
            this.m_SliderTiles.Flush(false);
        }

        /// <summary>衛星の位置（この Transform からの差）を読み、動いていれば作り直します。</summary>
        private void UpdatePlacement(){
            if(!AsteriaMath.TryGetWorldPosition(this.m_Moon.transform,out L.Position3 moon)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 center)||
               !AsteriaMath.TryDifference(moon,center,out double x,out double y,out double z)){return;}
            if(this.m_Placed){
                double dx=x-this.m_MoonX,dy=y-this.m_MoonY,dz=z-this.m_MoonZ;
                if(dx*dx+dy*dy+dz*dz<RelayoutDistance*RelayoutDistance){return;}
            }
            this.m_MoonX=x;this.m_MoonY=y;this.m_MoonZ=z;this.m_Placed=true;
            this.Relayout(this.m_Model.Shape(x,y,z));
        }

        private void Relayout(AsteriaTetherShape shape){
            foreach(long key in new List<long>(this.m_TetherTiles.Keys)){this.m_TetherTiles.Release(key);}
            foreach(long key in new List<long>(this.m_SliderTiles.Keys)){this.m_SliderTiles.Release(key);}
            this.Shape=shape;
            foreach(AsteriaTetherPiece piece in shape.Pieces){
                double cx=0.5*(piece.StartX+piece.EndX),cy=0.5*(piece.StartY+piece.EndY),cz=0.5*(piece.StartZ+piece.EndZ);
                double length=piece.Length;
                var forward=new Vector3((float)((piece.EndX-piece.StartX)/length),(float)((piece.EndY-piece.StartY)/length),(float)((piece.EndZ-piece.StartZ)/length));
                // 断面の向き: 北（天体座標の +Z）を索に直交させた向きを上にします（索はほぼ赤道の面にあるので北は索に直交に近い）
                Vector3 up=Mathf.Abs(forward.z)<0.9f?Vector3.forward:Vector3.right;
                Mesh mesh=AsteriaMeshes.TetherSection("AsteriaTether"+piece.Part,length,piece.StartWidth,piece.EndWidth,piece.Along,piece.UvStart,0.5*AsteriaTetherModel.PatternWidth);
                this.m_TetherTiles.Add(this.m_NextKey++,cx,cy,cz,Quaternion.LookRotation(forward,up),mesh);
            }
            foreach(AsteriaSlider slider in shape.Sliders){
                AsteriaRingPiece f=slider.Frame;
                var kit=new AsteriaMeshKit{MaxEdge=SliderEdge};
                kit.Box(Vector3.zero,new Vector3((float)slider.Length,(float)slider.Height,(float)slider.Depth),AsteriaPart.Structure);
                Mesh mesh=kit.Build("AsteriaTetherSlider"+slider.Kind,0);
                var forward=new Vector3((float)f.RadialX,(float)f.RadialY,(float)f.RadialZ);
                var up=new Vector3((float)f.NormalX,(float)f.NormalY,(float)f.NormalZ);
                this.m_SliderTiles.Add(this.m_NextKey++,f.X,f.Y,f.Z,Quaternion.LookRotation(forward,up),mesh);
            }
        }

        private void OnDestroy(){
            this.m_TetherTiles?.Clear();
            this.m_SliderTiles?.Clear();
        }
    }
}
