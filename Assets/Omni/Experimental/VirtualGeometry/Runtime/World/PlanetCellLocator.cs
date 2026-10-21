using System;
using System.Collections.Generic;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 接地の領域。惑星のローカル座標の点 <see cref="Point"/>(Logical)のまわり半径 <see cref="Radius"/>(m)に掛かる Cell を、
    /// 描くときにちょうど階層 <see cref="Level"/> にする(<see cref="PlanetLayerSource.SetContactRegions"/>)。
    /// </summary>
    public readonly struct PlanetContactRegion{
        public readonly LogicalVector3 Point;
        public readonly float Radius;
        public readonly int Level;
        public PlanetContactRegion(in LogicalVector3 point,float radius,int level){
            if(!(radius>0)||float.IsInfinity(radius)){throw new ArgumentOutOfRangeException(nameof(radius));}
            if(level<0||level>PlanetCellFrame.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            this.Point=point;this.Radius=radius;this.Level=level;
        }
    }

    /// <summary>方向から Cell を探す(double の精度。階層 50 程度まで区別できる)。</summary>
    public static class PlanetCellLocator{
        /// <summary>単位方向(惑星のローカル座標)を含む、階層 level の Cell。面の境界ではどちらか一方。</summary>
        public static PlanetCellKey KeyAt(double x,double y,double z,int level){
            if(level<0||level>62){throw new ArgumentOutOfRangeException(nameof(level));}
            int face=0;double best=double.NegativeInfinity;
            for(int candidate=0;candidate<CubeSphere.FaceCount;candidate++){
                Vector3Int n=CubeSphere.Normal(candidate);
                double dot=x*n.x+y*n.y+z*n.z;
                if(dot>best){best=dot;face=candidate;}
            }
            Vector3Int u=CubeSphere.U(face);Vector3Int v=CubeSphere.V(face);
            double a=(x*u.x+y*u.y+z*u.z)/best;
            double b=(x*v.x+y*v.y+z*v.z)/best;
            // 等角写像の逆: s = (atan(a)/(π/4)+1)/2。
            double s=(Math.Atan(a)/(Math.PI*0.25)+1.0)*0.5;
            double t=(Math.Atan(b)/(Math.PI*0.25)+1.0)*0.5;
            double cells=Math.Pow(2.0,level);
            ulong last=(1UL<<level)-1UL;
            ulong cx=(ulong)Math.Clamp(Math.Floor(s*cells),0.0,(double)last);
            ulong cy=(ulong)Math.Clamp(Math.Floor(t*cells),0.0,(double)last);
            return new PlanetCellKey(face,level,new PlanetCellCoordinate(cx,0),new PlanetCellCoordinate(cy,0));
        }

        /// <summary>
        /// key まで細分化して降りる道（root から key の親まで）の Cell と、その各 Cell の子 4 つ。選択は子 4 つが揃ってから細分化するので、
        /// これらが揃っていれば、画面に入った時点で key の階層まで 1 frame で降りられる。key 自身は含む（親の子として）。
        /// </summary>
        public static void AddDescentPath(in PlanetCellKey key,HashSet<PlanetCellKey> keys){
            if(keys==null){throw new ArgumentNullException(nameof(keys));}
            PlanetCellKey ancestor=key;
            while(ancestor.Level>0){
                ancestor=ancestor.Parent();
                for(int child=0;child<4;child++){keys.Add(ancestor.Child(child));}
            }
        }

        /// <summary>
        /// 点 point(惑星のローカル座標、Logical)のまわり半径 radius の円板(点の方向の接平面)に掛かる、階層 level の Cell の集まり(と、その外側 1 周)。
        /// 円板を Cell の大きさの半分の間隔で標本して Cell を集めるので、取りこぼさない。sphereRadius は惑星の半径(Cell の大きさの見積もり)。
        /// </summary>
        public static HashSet<PlanetCellKey> KeysAround(in LogicalVector3 point,float radius,int level,float sphereRadius){
            var keys=new HashSet<PlanetCellKey>();
            if(!point.X.TryToDouble(out double px)||!point.Y.TryToDouble(out double py)||!point.Z.TryToDouble(out double pz)){return keys;}
            double length=Math.Sqrt(px*px+py*py+pz*pz);
            if(!(length>0)){return keys;}
            double nx=px/length,ny=py/length,nz=pz/length;
            // 接平面の基底。
            double rx=Math.Abs(nx)<0.6?1:0,ry=Math.Abs(nx)<0.6?0:1,rz=0;
            double ex=ny*rz-nz*ry,ey=nz*rx-nx*rz,ez=nx*ry-ny*rx;
            double el=Math.Sqrt(ex*ex+ey*ey+ez*ez);ex/=el;ey/=el;ez/=el;
            double fx=ny*ez-nz*ey,fy=nz*ex-nx*ez,fz=nx*ey-ny*ex;
            // Cell の一辺の最小(等角写像の面の角で中央の約 0.7 倍)。
            double cell=sphereRadius*(Math.PI*0.5)*Math.Pow(2.0,-level)*0.7;
            double step=Math.Max(cell*0.5,1e-9);
            double reach=radius+cell;
            int count=(int)Math.Ceiling(reach/step);
            for(int j=-count;j<=count;j++){
                for(int i=-count;i<=count;i++){
                    double a=i*step,b=j*step;
                    if(a*a+b*b>reach*reach){continue;}
                    double qx=nx*length+ex*a+fx*b,qy=ny*length+ey*a+fy*b,qz=nz*length+ez*a+fz*b;
                    double ql=Math.Sqrt(qx*qx+qy*qy+qz*qz);
                    keys.Add(KeyAt(qx/ql,qy/ql,qz/ql,level));
                }
            }
            return keys;
        }
    }
}
