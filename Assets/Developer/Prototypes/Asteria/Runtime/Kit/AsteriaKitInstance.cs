using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// キットの instance の型（リングの区画・スパイア・副塔。実物の 1/100 で作った FBX）のメッシュを、実物の大きさへ拡大して置くためのメッシュを作る。
    /// 各軸の倍率で拡大 → 向き（Y 軸まわり）→ 位置 → 惑星の丸み（kit.Build と同じ y −= 水平距離² / 2R）の順に頂点へ焼く。
    /// Radial の対数圧縮は頂点ごとなので、長い辺は途中で形がずれる。拡大したあとの辺が maxEdge 以下になるまで、最も長い辺の中点で三角形を割る。
    /// 材質の頂点属性（UV1 = 部位・Tag、UV2 = 付加、接線）は AsteriaStructure が読むので、種別 3（キットの材質）が期待する値を入れる（部位 0、Tag は点灯）。
    /// 元のメッシュは読み書き可能であること（AsteriaKitImport が instance の FBX だけ isReadable にする）。
    /// </summary>
    public static class AsteriaKitInstance{
        /// <summary>軌道の構造物（リング）の Tag。AsteriaStructurePass の kitFacade のしきい値（|Tag| > 0.4）より小さく、軌道の照明（惑星の影・星明かりの環境光）で描かれる。</summary>
        public const float OrbitTag=0.25f;
        /// <summary>地表の構造物（副塔）の Tag。|Tag| > 0.4 なので都市の外装と同じ地表の照明で描かれ、世代の素材の明るさは 0.7（都市の名所の壁と同じ 1 倍）。</summary>
        public const float SurfaceTag=0.7f;
        /// <summary>1 つのメッシュの三角形の上限（割りすぎの暴走を止める）。</summary>
        public const int MaximumTriangles=2000000;

        /// <summary>
        /// 拡大して焼いたメッシュ。scale は各軸の倍率（正）、yawDegrees は Y 軸まわりの回転、offset は位置（局所座標）、curvatureRadius が正なら惑星の丸み。
        /// </summary>
        public static Mesh Scaled(Mesh source,Vector3 scale,float maxEdge,string name,float yawDegrees=0f,Vector3 offset=default,double curvatureRadius=0,float tag=OrbitTag){
            if(source==null){throw new ArgumentNullException(nameof(source));}
            if(!source.isReadable){throw new InvalidOperationException("メッシュが読み書き可能ではありません: "+source.name+"（instance の FBX は isReadable にします）");}
            if(!(scale.x>0&&scale.y>0&&scale.z>0)){throw new ArgumentOutOfRangeException(nameof(scale),"倍率は正です。");}
            if(!(maxEdge>0)){throw new ArgumentOutOfRangeException(nameof(maxEdge));}
            Vector3[] sourceVertices=source.vertices;
            Vector3[] sourceNormals=source.normals;
            Vector2[] sourceUv=source.uv;
            int[] sourceTriangles=source.triangles;
            if(sourceNormals.Length!=sourceVertices.Length||sourceUv.Length!=sourceVertices.Length){throw new InvalidOperationException("法線か UV がありません: "+source.name);}
            // 接線（法線マップの向き）。FBX の取り込みが Mikk で作る。無いメッシュは長さ 0 のまま（シェーダーは法線マップを使わない）。
            Vector4[] sourceTangents=source.tangents;
            bool hasTangents=sourceTangents.Length==sourceVertices.Length;
            var positions=new List<Vector3>(sourceVertices.Length*2);
            var normals=new List<Vector3>(sourceVertices.Length*2);
            var uvs=new List<Vector2>(sourceVertices.Length*2);
            var tangentList=new List<Vector4>(sourceVertices.Length*2);
            for(int i=0;i<sourceVertices.Length;i++){
                positions.Add(Vector3.Scale(sourceVertices[i],scale));
                // 不均一な拡大の法線は、逆数の倍率（逆転置）で変える
                normals.Add(new Vector3(sourceNormals[i].x/scale.x,sourceNormals[i].y/scale.y,sourceNormals[i].z/scale.z).normalized);
                uvs.Add(sourceUv[i]);
                // 接線は面の中の向きなので位置と同じ倍率で変える（正の倍率なので向きの符号 w は変わらない）
                tangentList.Add(hasTangents?Tangent(Vector3.Scale(sourceTangents[i],scale),sourceTangents[i].w):Vector4.zero);
            }
            var triangles=new List<int>(sourceTriangles.Length*2);
            var work=new Stack<(int a,int b,int c)>();
            for(int t=0;t<sourceTriangles.Length;t+=3){
                work.Push((sourceTriangles[t],sourceTriangles[t+1],sourceTriangles[t+2]));
                while(work.Count>0){
                    (int a,int b,int c)=work.Pop();
                    float ab=(positions[a]-positions[b]).sqrMagnitude,bc=(positions[b]-positions[c]).sqrMagnitude,ca=(positions[c]-positions[a]).sqrMagnitude;
                    float longest=Mathf.Max(ab,Mathf.Max(bc,ca));
                    if(longest<=maxEdge*maxEdge){triangles.Add(a);triangles.Add(b);triangles.Add(c);continue;}
                    if(triangles.Count/3+work.Count>MaximumTriangles){throw new InvalidOperationException("三角形が多すぎます（"+MaximumTriangles+" 超）: "+source.name+"。maxEdge を大きくするか、倍率を見直してください。");}
                    // 最も長い辺 (i, j)、向かいの頂点 k。向き（巻き）は保つ: (i, j, k) → (i, m, k) と (m, j, k)
                    int i0,j0,k0;
                    if(longest==ab){i0=a;j0=b;k0=c;}
                    else if(longest==bc){i0=b;j0=c;k0=a;}
                    else{i0=c;j0=a;k0=b;}
                    int m=positions.Count;
                    positions.Add((positions[i0]+positions[j0])*0.5f);
                    Vector3 n=normals[i0]+normals[j0];
                    normals.Add(n.sqrMagnitude>1e-12f?n.normalized:normals[i0]);
                    uvs.Add((uvs[i0]+uvs[j0])*0.5f);
                    tangentList.Add(hasTangents?Tangent((Vector3)tangentList[i0]+(Vector3)tangentList[j0],tangentList[i0].w):Vector4.zero);
                    work.Push((i0,m,k0));
                    work.Push((m,j0,k0));
                }
            }
            // 向き → 位置 → 丸み
            Quaternion yaw=Quaternion.Euler(0f,yawDegrees,0f);
            var outPositions=new List<Vector3>(positions.Count);
            var outNormals=new List<Vector3>(positions.Count);
            var tangents=new List<Vector4>(positions.Count);
            for(int i=0;i<positions.Count;i++){
                Vector3 p=yaw*positions[i]+offset;
                if(curvatureRadius>0){
                    double d2=(double)p.x*p.x+(double)p.z*p.z;
                    p=new Vector3(p.x,(float)(p.y-d2/(2*curvatureRadius)),p.z);
                }
                outPositions.Add(p);
                outNormals.Add(yaw*normals[i]);
                Vector4 t=tangentList[i];
                tangents.Add(t.w!=0f?Tangent(yaw*(Vector3)t,t.w):Vector4.zero);
            }
            var parts=new List<Vector2>(positions.Count);
            var extras=new List<Vector4>(positions.Count);
            for(int i=0;i<positions.Count;i++){
                parts.Add(new Vector2((float)AsteriaPart.Structure,tag));    // 部位 0、Tag > 0（灯りの点いた地区と同じ扱い）。|Tag| > 0.4 は地表の照明（OrbitTag・SurfaceTag）
                extras.Add(Vector4.zero);
            }
            var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(outPositions);
            mesh.SetNormals(outNormals);
            mesh.SetUVs(0,uvs);
            mesh.SetUVs(1,parts);
            mesh.SetUVs(2,extras);
            mesh.SetTangents(tangents);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>向き direction（正規化する）と符号 w の接線。向きが潰れていれば長さ 0（法線マップを使わない）。</summary>
        private static Vector4 Tangent(Vector3 direction,float w){
            if(direction.sqrMagnitude<1e-12f||w==0f){return Vector4.zero;}
            direction.Normalize();
            return new Vector4(direction.x,direction.y,direction.z,w<0f?-1f:1f);
        }

        /// <summary>
        /// 実物の大きさ real（x, y, z。カタログの変種の RefSize の軸と同じ）から、各軸の倍率を求める。実物の各軸 ÷ 基準の寸法。
        /// </summary>
        public static Vector3 ScaleFor(Vector3 real,Vector3 reference){
            if(!(reference.x>0&&reference.y>0&&reference.z>0)){throw new ArgumentException("基準の寸法が不正です。",nameof(reference));}
            return new Vector3(real.x/reference.x,real.y/reference.y,real.z/reference.z);
        }
    }
}
