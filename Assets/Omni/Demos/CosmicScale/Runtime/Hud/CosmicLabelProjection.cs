using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>1点分のラベル配置（画素座標は左上原点、y は下向き）。</summary>
    public struct CosmicLabelPlacement{
        public bool Visible;
        public float X,Y;
        /// <summary>画面上の円板の半径（画素、天体の半径で）。</summary>
        public float RadiusPixels;
        public double Distance;
    }

    /// <summary>
    /// ラベルの画面位置。カメラと対象の差を Logical で求めてから倍精度にし、カメラの回転の逆で視点座標へ移して透視投影します
    /// （SolarSystemLabelProjection と同じ方式の複製）。Game View の Radial（自己中心）は視線の方向を保つ写像なので、方向から求めた画面位置は
    /// 描画された天体の位置と一致します。手前の不透明な天体（岩石・ガス惑星・恒星）の円板に隠れるものは非表示にします。
    /// 体積（星雲・銀河・構造）とブラックホールは隠す側に入れません（入れ子の構造が天の川のラベルを消さないため）。
    /// </summary>
    public static class CosmicLabelProjection{
        public static CosmicLabelPlacement Project(L.Vector3 cameraPosition,Q inverseRotation,double tanHalf,float width,float height,L.Vector3 target,double radius,
            out CosmicVector direction,out double angularRadius){
            CosmicVector world=CosmicMath.Difference(target,cameraPosition);
            double distance=world.Length;
            direction=world.Normalized;
            // 距離の下限は Logical の刻み（以前の 1 nm は、カメラが 15 nm より近づかなかった Q95.32 のころの前提で、原子へ 0.37 nm まで近づくと原子が小さく見積もられた）。
            angularRadius=Math.Asin(Math.Min(1,radius/Math.Max(distance,CosmicMath.Resolution)));
            CosmicVector view=CosmicVector.Rotate(inverseRotation,direction);
            var placement=new CosmicLabelPlacement{Distance=distance};
            if(view.Z>1e-9){
                double aspect=width/Math.Max(1.0,height);
                double ndcX=view.X/view.Z/(tanHalf*aspect),ndcY=view.Y/view.Z/tanHalf;
                placement.X=(float)((ndcX*0.5+0.5)*width);
                placement.Y=(float)((0.5-ndcY*0.5)*height);
                placement.RadiusPixels=(float)(Math.Min(Math.Tan(angularRadius),1e6)/tanHalf*height*0.5);
                placement.Visible=placement.X>=-40&&placement.X<=width+40&&placement.Y>=-40&&placement.Y<=height+40;
            }
            return placement;
        }

        /// <summary>全段のラベル配置。fade が 0.5 未満の段は非表示、手前の不透明な円板の内側に入る段も非表示にします。</summary>
        public static void ProjectAll(CosmicLayout layout,L.Vector3 cameraPosition,Q cameraRotation,double verticalFovDegrees,float width,float height,float[] fade,CosmicLabelPlacement[] result,CosmicShotState state=null){
            int count=CosmicCatalog.Count;
            if(result==null||result.Length<count){throw new ArgumentException("結果の配列が短すぎます。",nameof(result));}
            Q inverse=Q.Inverse(cameraRotation);
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0);
            var directions=new CosmicVector[count];var angular=new double[count];
            for(int i=0;i<count;i++){
                result[i]=Project(cameraPosition,inverse,tanHalf,width,height,state!=null?state.CenterOf(layout,i):layout[i].Center,layout[i].Radius,out directions[i],out angular[i]);
                if(fade!=null&&fade[i]<0.5f){result[i].Visible=false;}
            }
            for(int i=0;i<count;i++){
                if(!result[i].Visible){continue;}
                for(int j=0;j<count;j++){
                    if(j==i||!CosmicCatalog.All[j].IsOpaque||result[j].Distance>=result[i].Distance){continue;}
                    double separation=Math.Acos(Math.Clamp(CosmicVector.Dot(directions[i],directions[j]),-1,1));
                    if(separation<angular[j]){result[i].Visible=false;break;}
                }
            }
        }
    }
}
