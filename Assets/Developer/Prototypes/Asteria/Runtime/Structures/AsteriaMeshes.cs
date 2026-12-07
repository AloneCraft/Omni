using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 構造物の実行時のメッシュ（保存しない）。長さはメートル、UV0 は面の上の長さ（m）で、AsteriaStructure シェーダーが模様に使います。
    /// 三角形の表は、Unity の約束（表から見て時計回り = cross(b−a, c−a) が表を向く）に合わせて、外向きの法線から並べ替えます。
    /// </summary>
    public static class AsteriaMeshes{
        private sealed class Builder{
            public readonly List<Vector3> Vertices=new();
            public readonly List<Vector3> Normals=new();
            public readonly List<Vector2> Uvs=new();
            public readonly List<int> Triangles=new();

            /// <summary>格子（rows × columns の頂点）を面として加えます。outward は面の外向き（三角形の表の向きの判定に使う）。</summary>
            public void Grid(Vector3[,] p,Vector3[,] n,Vector2[,] uv,Vector3 outward){
                int rows=p.GetLength(0),columns=p.GetLength(1),start=this.Vertices.Count;
                for(int r=0;r<rows;r++){
                    for(int c=0;c<columns;c++){this.Vertices.Add(p[r,c]);this.Normals.Add(n[r,c]);this.Uvs.Add(uv[r,c]);}
                }
                for(int r=0;r+1<rows;r++){
                    for(int c=0;c+1<columns;c++){
                        int a=start+r*columns+c,b=a+1,d=a+columns,e=d+1;
                        Vector3 face=Vector3.Cross(this.Vertices[b]-this.Vertices[a],this.Vertices[d]-this.Vertices[a]);
                        bool keep=Vector3.Dot(face,outward)>=0;
                        // 外向きの判定は格子全体で同じ（平面か、外向きが場所で大きく変わらない面だけを渡す）
                        if(keep){this.Triangles.AddRange(new[]{a,b,d,b,e,d});}
                        else{this.Triangles.AddRange(new[]{a,d,b,b,d,e});}
                    }
                }
            }

            public Mesh Build(string name){
                var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave};
                mesh.SetVertices(this.Vertices);
                mesh.SetNormals(this.Normals);
                mesh.SetUVs(0,this.Uvs);
                mesh.SetTriangles(this.Triangles,0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        /// <summary>
        /// 輪の扇形の区間（断面は幅 width × 厚さ thickness の長方形）。原点は中心線（半径 radius）の区間の中央、
        /// 局所 X = 接線、Y = 輪の面の法線、Z = 中心から外向き。角度 angle（ラジアン）を along 分割、幅を across 分割します。
        /// UV0: 上面・下面は（中心線の弧長、中心線からの距離）、内外の壁は（弧長、高さ）、端面は（中心線からの距離、高さ）。
        /// </summary>
        public static Mesh RingSector(string name,double radius,double width,double thickness,double angle,int along,int across){
            var b=new Builder();
            float half=(float)(thickness*0.5);
            double inner=radius-width*0.5,outer=radius+width*0.5;
            Vector3 Point(double rho,double phi,float y)=>new Vector3((float)(rho*System.Math.Sin(phi)),y,(float)(rho*System.Math.Cos(phi)-radius));
            // 上面と下面
            foreach(float y in new[]{half,-half}){
                var p=new Vector3[along+1,across+1];var n=new Vector3[along+1,across+1];var uv=new Vector2[along+1,across+1];
                for(int i=0;i<=along;i++){
                    double phi=-angle*0.5+angle*i/along;
                    for(int j=0;j<=across;j++){
                        double rho=inner+(outer-inner)*j/across;
                        p[i,j]=Point(rho,phi,y);n[i,j]=new Vector3(0,Mathf.Sign(y),0);uv[i,j]=new Vector2((float)(radius*phi),(float)(rho-radius));
                    }
                }
                b.Grid(p,n,uv,new Vector3(0,Mathf.Sign(y),0));
            }
            // 外と内の壁（法線は場所ごとの半径方向。三角形の向きは区間の中央の外向きで判定する）
            foreach(bool isOuter in new[]{true,false}){
                double rho=isOuter?outer:inner;
                float sign=isOuter?1:-1;
                var p=new Vector3[along+1,2];var n=new Vector3[along+1,2];var uv=new Vector2[along+1,2];
                for(int i=0;i<=along;i++){
                    double phi=-angle*0.5+angle*i/along;
                    var radial=new Vector3((float)System.Math.Sin(phi),0,(float)System.Math.Cos(phi));
                    for(int k=0;k<2;k++){
                        float y=k==0?-half:half;
                        p[i,k]=Point(rho,phi,y);n[i,k]=radial*sign;uv[i,k]=new Vector2((float)(radius*phi),y);
                    }
                }
                b.Grid(p,n,uv,new Vector3(0,0,sign));
            }
            // 端面（欠けた区間の縁で見える）
            foreach(float side in new[]{1f,-1f}){
                double phi=side*angle*0.5;
                var normal=new Vector3((float)System.Math.Cos(phi),0,(float)-System.Math.Sin(phi))*side;
                var p=new Vector3[2,2];var n=new Vector3[2,2];var uv=new Vector2[2,2];
                for(int j=0;j<2;j++){
                    double rho=j==0?inner:outer;
                    for(int k=0;k<2;k++){
                        float y=k==0?-half:half;
                        p[j,k]=Point(rho,phi,y);n[j,k]=normal;uv[j,k]=new Vector2((float)(rho-radius),y);
                    }
                }
                b.Grid(p,n,uv,normal);
            }
            return b.Build(name);
        }

        /// <summary>
        /// 索の 1 区間（四角い断面の角柱。両端は開いたまま。区間は端でつながって並ぶ）。原点は区間の中央、局所 Z = 長さの向き（−length/2 → +length/2）、
        /// 断面の幅は −Z の端で startWidth、+Z の端で endWidth（直線で細る）。長さの向きを along 分割します。
        /// UV0: x = uvStart + 区間の始まりからの長さ（m。トラスの区切りの模様が区間の境で続く）、y = 面の幅の向きの位置を ±patternHalfWidth に正規化した値
        /// （AsteriaStructure の種類 0 の弦材の模様は材質の幅で決まるので、索が細っても弦材の本数は変わらない）。
        /// </summary>
        public static Mesh TetherSection(string name,double length,double startWidth,double endWidth,int along,double uvStart,double patternHalfWidth){
            if(!(length>0)||!(startWidth>0)||!(endWidth>0)||along<1){throw new System.ArgumentOutOfRangeException(nameof(length));}
            var b=new Builder();
            // 4 つの側面: 外向きの軸（X か Y）と、面の上の幅の向きの軸
            var faces=new (Vector3 Out,Vector3 Across)[]{(Vector3.right,Vector3.up),(Vector3.left,Vector3.down),(Vector3.up,Vector3.left),(Vector3.down,Vector3.right)};
            foreach((Vector3 outward,Vector3 across) in faces){
                var p=new Vector3[along+1,2];var n=new Vector3[along+1,2];var uv=new Vector2[along+1,2];
                for(int i=0;i<=along;i++){
                    double f=(double)i/along;
                    float z=(float)(-length*0.5+length*f);
                    float half=(float)(0.5*(startWidth+(endWidth-startWidth)*f));
                    for(int k=0;k<2;k++){
                        float s=k==0?-1:1;
                        p[i,k]=outward*half+across*(half*s)+new Vector3(0,0,z);
                        n[i,k]=outward;
                        uv[i,k]=new Vector2((float)(uvStart+length*f),(float)(patternHalfWidth*s));
                    }
                }
                b.Grid(p,n,uv,outward);
            }
            return b.Build(name);
        }
    }
}
