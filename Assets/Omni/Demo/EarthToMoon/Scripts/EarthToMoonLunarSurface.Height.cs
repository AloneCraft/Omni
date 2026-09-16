using System;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    public sealed partial class EarthToMoonLunarSurface{
        private IProceduralSurfaceHeightSource m_HeightSource;
        /// <summary>描画・岩・接地が共有する同一の地形です。基礎データ資産はこのコンポーネントが保持します。</summary>
        public IProceduralSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_RegionalHeight,this.m_RegionalDataHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>NASAの読み取り専用ビューを使用し、全球66MB・局所0.47MBの配列複製を作りません。</summary>
        public static IProceduralSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,
            TextAsset regionalHeight,string regionalDataHash){
            if(definition==null||definition.BaseHeight==null||regionalHeight==null||string.IsNullOrWhiteSpace(regionalDataHash)){
                throw new ArgumentException("月面の定義・全球標高・局所標高・hashが必要です。");
            }
            int width=definition.HeightWidth,rows=definition.HeightHeight;
            var global=definition.BaseHeight.GetData<float>();
            var regional=regionalHeight.GetData<float>();
            if(global.Length!=(long)width*rows||regional.Length!=344*344){throw new ArgumentException("NASA標高寸法が不正です。");}
            double radius=definition.RadiusMeters;
            var grid=new SphericalHeightGrid(width,rows,(x,y)=>global[y*width+x],20000);
            var natural=new ConstrainedSurfaceEvaluator(grid,radius,definition.Generation);
            double Regional(double x,double z){
                double column=171.5+x/radius*180/Math.PI*512,row=171.5-z/radius*180/Math.PI*512;
                column=Math.Clamp(column,0,343);row=Math.Clamp(row,0,343);
                int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row),x1=Math.Min(x0+1,343),y1=Math.Min(y0+1,343);
                double u=column-x0,v=row-y0;
                double a=regional[y0*344+x0]*(1-u)+regional[y0*344+x1]*u;
                double b=regional[y1*344+x0]*(1-u)+regional[y1*344+x1]*u;
                return a*(1-v)+b*v;
            }
            // 局所SLDEMは低周波の実測値だけを置換します。施設造成だけが最後に細部も平坦化します。
            return new LayeredSurfaceHeightSource(natural,new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                    256,256,64,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false)
                },new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                    55,45,20,(x,z)=>EarthToMoonRideModel.MoonAnchorElevation,20000,
                    FormattableString.Invariant($"arrival-grade-v1|{EarthToMoonRideModel.MoonAnchorElevation:R}"),true)});
        }

        /// <summary>EarthToMoonの共通Logical親空間のカメラ位置を、回転した月面の標高で拘束します。</summary>
        public L.Vector3 ClampParentSpacePosition(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            SurfaceVector point=this.ToLocalSurfacePosition(position,pose);
            if(point.Length==0){return position;}
            var constrained=SurfaceHeightContact.ClampRadius(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            if(constrained.Length<=point.Length){return position;}
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(constrained.Length/point.Length)));
        }

        /// <summary>描画・岩・接地と同じ地形正本から、親空間位置の地表クリアランスをメートルで返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            SurfaceVector point=this.ToLocalSurfacePosition(position,this.GetComponent<L.Transform>());
            if(point.Length==0){throw new InvalidOperationException("月中心では地表クリアランスを定義できません。");}
            return SurfaceHeightContact.GetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters);
        }

        /// <summary>方向を維持し、描画と同じ地表から指定距離の親空間位置へ投影します。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            SurfaceVector point=this.ToLocalSurfacePosition(position,pose);
            if(point.Length==0){throw new InvalidOperationException("月中心では地表位置へ投影できません。");}
            SurfaceVector projected=SurfaceHeightContact.SetClearanceMeters(
                point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,
                EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(projected.Length/point.Length)));
        }

        private SurfaceVector ToLocalSurfacePosition(L.Vector3 position,L.Transform pose){
            if(pose==null){throw new InvalidOperationException("月中心のLogical Transformが必要です。");}
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            if(!L.Quaternion.TryConjugate(pose.LocalRotation,out var inverse)||
                !L.Quaternion.TryRotate(inverse,delta,out var local)){
                throw new InvalidOperationException("月ローカル座標へ変換できません。");
            }
            return new SurfaceVector(EarthToMoonMath.Read(local.X),EarthToMoonMath.Read(local.Y),EarthToMoonMath.Read(local.Z));
        }
    }
}
