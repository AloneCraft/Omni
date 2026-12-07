using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>製品と同じ HLSL の位置・法線変形を GPU で実行し、CPU 参照と比較する。Scene は変更しない。</summary>
    public sealed class PlanetCellMorphGpuTests{
        private const string ShaderPath="Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetCellMorphParity.compute";

        [TestCase(8)]
        [TestCase(64)]
        public void ParentPoolReferencesAndSkirtsMatchTheCpu(int n){
            Assert.That(SystemInfo.supportsComputeShaders,Is.True,"GPU を有効にした Editor で実行する");
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            Assert.That(shader,Is.Not.Null);
            int side=n+1,grid=side*side,count=grid+4*side,parentBase=count,childBase=count*3;
            var vertices=new VirtualGeometryPackedVertex[count*4];
            for(int j=0;j<=n;j++){
                for(int i=0;i<=n;i++){
                    Vector3 normal=new Vector3(-0.2f*Mathf.Cos(i*0.3f),1,0.1f*Mathf.Sin(j*0.7f)).normalized;
                    vertices[parentBase+j*side+i]=Vertex(new Vector3(i*0.25f,Mathf.Sin(i*0.3f)+Mathf.Cos(j*0.7f),j*0.25f),normal,new Vector2(i,j));
                    vertices[childBase+j*side+i]=Vertex(new Vector3(i*0.125f,2f+Mathf.Sin(j*0.4f),j*0.125f),Vector3.up,new Vector2(i/(float)n,j/(float)n));
                }
            }
            for(int edge=0;edge<4;edge++){
                for(int t=0;t<=n;t++){
                    GridPoint(n,grid+edge*side+t,out int i,out int j);
                    var v=vertices[childBase+j*side+i];
                    v.Position-=new Vector3(0,0.5f,0);
                    vertices[childBase+grid+edge*side+t]=v;
                }
            }
            var offset=new Vector3(3,-2,5);
            var coefficients=new[]{Vector4.zero,Vector4.one,new Vector4(0.1f,0.4f,0.7f,1f)};
            using(var input=new ComputeBuffer(vertices.Length,VirtualGeometryPackedVertex.Stride))
            using(var output=new ComputeBuffer(count,VirtualGeometryPackedVertex.Stride)){
                input.SetData(vertices);
                int kernel=shader.FindKernel("VerifyMorph");
                shader.SetBuffer(kernel,"_VGVertices",input);shader.SetBuffer(kernel,"_MorphResults",output);
                shader.SetInt("_MorphVertexBase",childBase);shader.SetInt("_MorphVertexCount",count);
                shader.SetVector("_PlanetMorphOffset",offset);
                var actual=new VirtualGeometryPackedVertex[count];
                for(int quadrant=0;quadrant<4;quadrant++){
                    foreach(var corners in coefficients){
                        shader.SetVector("_PlanetMorphInfo",new Vector4(1,n,count,quadrant+1));
                        shader.SetVector("_PlanetMorph",corners);
                        shader.Dispatch(kernel,(count+63)/64,1,1);output.GetData(actual);
                        float worstPosition=0,worstNormal=0,worstUv=0;
                        for(int index=0;index<count;index++){
                            var own=vertices[childBase+index];
                            GridPoint(n,index,out int i,out int j);
                            float x=i/(float)n,y=j/(float)n;
                            float amount=Mathf.Lerp(Mathf.Lerp(corners.x,corners.y,x),Mathf.Lerp(corners.z,corners.w,x),y);
                            // 子の格子座標を親の座標へ写し、親の三角形の対角線 b-c 上で内挿する。
                            float px=(quadrant&1)*(n/2)+i*0.5f,py=(quadrant>>1)*(n/2)+j*0.5f;
                            int ax=(int)px,ay=(int)py,bx=ax,by=ay;
                            if(px>ax&&py>ay){ax++;by++;}
                            else if(px>ax){bx++;}
                            else if(py>ay){by++;}
                            var a=vertices[parentBase+ay*side+ax];var b=vertices[parentBase+by*side+bx];
                            Vector3 top=vertices[childBase+j*side+i].Position;
                            Vector3 expected=own.Position+amount*((a.Position+b.Position)*0.5f+offset-top);
                            Vector3 normal=Vector3.Lerp(own.Normal,(a.Normal+b.Normal).normalized,amount).normalized;
                            worstPosition=Mathf.Max(worstPosition,Vector3.Distance(actual[index].Position,expected));
                            worstNormal=Mathf.Max(worstNormal,Vector3.Distance(actual[index].Normal,normal));
                            worstUv=Mathf.Max(worstUv,Vector2.Distance(actual[index].UV,own.UV));
                        }
                        Assert.That(worstPosition,Is.LessThan(2e-4f),"位置 n="+n+" 子="+quadrant+" m="+corners);
                        Assert.That(worstNormal,Is.LessThan(2e-5f),"法線 n="+n+" 子="+quadrant);
                        Assert.That(worstUv,Is.Zero,"UV は変えない");
                    }
                }
                // 無効な Layer は、係数が残っていても変形しない。
                shader.SetVector("_PlanetMorphInfo",Vector4.zero);
                shader.Dispatch(kernel,(count+63)/64,1,1);output.GetData(actual);
                for(int i=0;i<count;i++){Assert.That(actual[i].Position,Is.EqualTo(vertices[childBase+i].Position));}
            }
        }

        private static VirtualGeometryPackedVertex Vertex(Vector3 position,Vector3 normal,Vector2 uv){
            return new VirtualGeometryPackedVertex{Position=position,Normal=normal,UV=uv};
        }

        private static void GridPoint(int n,int index,out int i,out int j){
            int side=n+1,grid=side*side;
            if(index<grid){i=index%side;j=index/side;return;}
            int edge=(index-grid)/side,t=(index-grid)%side;
            i=edge==1?n:edge==3?0:t;j=edge==0?0:edge==2?n:t;
        }
    }
}
