using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 計測台(<see cref="MeshBench"/>)が使う、手続きで作る高密度メッシュ。外部の資産は使わない。
    /// 球面を多段のノイズで変位させる(平らだと簡略化が自明になり、LODの計測にならない)。同じ引数なら同じメッシュ(決定的)。
    /// </summary>
    public static class MeshBenchGeometry{
        /// <summary>おおよそ <paramref name="targetTriangles"/> 個の三角形を持つ、半径 1 の変位球。三角形数は 2 × rows × columns。</summary>
        /// <param name="smooth">true なら、細かい凹凸を減らした滑らかな形(有機的な形のメッシュに近い。LODで三角形を大きく減らせる)。</param>
        public static Mesh Create(int targetTriangles,int seed=1,bool smooth=false){
            if(targetTriangles<8){throw new ArgumentOutOfRangeException(nameof(targetTriangles));}
            // 緯度方向 rows、経度方向 2×rows の格子 → 三角形 = 2 × rows × 2rows = 4 rows²
            int rows=Mathf.Max(2,Mathf.RoundToInt(Mathf.Sqrt(targetTriangles/4f)));
            int columns=rows*2;
            int vertexCount=(rows+1)*(columns+1);
            var positions=new Vector3[vertexCount];
            var normals=new Vector3[vertexCount];
            var uvs=new Vector2[vertexCount];
            for(int row=0;row<=rows;row++){
                float v=(float)row/rows;
                float latitude=Mathf.PI*(v-0.5f);
                float cosLatitude=Mathf.Cos(latitude),sinLatitude=Mathf.Sin(latitude);
                for(int column=0;column<=columns;column++){
                    float u=(float)column/columns;
                    float longitude=2f*Mathf.PI*u;
                    var direction=new Vector3(cosLatitude*Mathf.Cos(longitude),sinLatitude,cosLatitude*Mathf.Sin(longitude));
                    int index=row*(columns+1)+column;
                    positions[index]=direction*(1f+Displacement(direction,seed,smooth));
                    uvs[index]=new Vector2(u,v);
                }
            }
            var indices=new int[rows*columns*6];
            int cursor=0;
            for(int row=0;row<rows;row++){
                for(int column=0;column<columns;column++){
                    int a=row*(columns+1)+column,b=a+1,c=a+columns+1,d=c+1;
                    indices[cursor++]=a;indices[cursor++]=c;indices[cursor++]=b;
                    indices[cursor++]=b;indices[cursor++]=c;indices[cursor++]=d;
                }
            }
            var mesh=new Mesh{name="MeshBench "+targetTriangles,indexFormat=IndexFormat.UInt32};
            mesh.vertices=positions;mesh.uv=uvs;
            mesh.SetIndices(indices,MeshTopology.Triangles,0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>三角形数(2 × rows × 2 rows)。</summary>
        public static int TriangleCount(Mesh mesh){return (int)(mesh.GetIndexCount(0)/3);}

        // 周波数を倍々にした 5 段の sin の和(格子点に依らず、方向だけで決まる)。振幅は半径に対して最大で約 0.06。
        private static float Displacement(Vector3 direction,int seed,bool smooth){
            float sum=0,amplitude=smooth?0.06f:0.035f,frequency=smooth?2f:3f;
            int octaves=smooth?3:5;
            for(int octave=0;octave<octaves;octave++){
                float phase=seed*1.7f+octave*2.3f;
                sum+=amplitude*Mathf.Sin(frequency*direction.x*3.1f+phase)*Mathf.Cos(frequency*direction.y*2.7f-phase)*Mathf.Sin(frequency*direction.z*3.7f+phase*0.5f);
                amplitude*=0.5f;frequency*=2f;
            }
            return sum;
        }
    }
}
