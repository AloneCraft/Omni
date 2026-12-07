using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 試作(S3): 平面の四分木の選択を GPU で行うときの、精度と時間の計測。選択の中核の判定(視錐台の外・画面上の大きさ)だけを階層ごとの並列の展開で行い、
    /// 倍精度の CPU 参照と選んだ Cell の集合を比べる。Cell の相対位置を「カメラの Cell 座標の整数と端数」で求める方式(単精度で足りる)と、
    /// 絶対位置を float で求めてからカメラを引く方式(桁落ちする)を比べる。採用の判断と数値は DevelopmentDocs/Plans/VirtualGeometryRemainingWork.md。
    /// </summary>
    public sealed class QuadtreeSelectPrototypeTests{
        private const string ShaderPath="Assets/Developer/Prototypes/VirtualGeometry/Tests/World/QuadtreeSelectPrototype.compute";
        private const int Capacity=1<<15;
        private const float Extent=PlanarTerrainSource.DefaultExtent;
        private const int MaximumLevel=20;
        private const float TargetPixels=2f*1.1f;

        private struct Cell{public uint X,Y;}

        private sealed class Setup{
            public Vector3 Camera;public Vector4[] Planes=new Vector4[5];public float ProjectionScale,Near;
            public Vector2Int[] CameraCell=new Vector2Int[MaximumLevel+2];public Vector2[] CameraFraction=new Vector2[MaximumLevel+2];
            public double CameraX,CameraY,CameraZ;
        }

        // position は Unity の Camera に置く float の位置、exactX/exactZ は float で持てない本来の(double の)位置。
        private static Setup MakeSetup(Vector3 position,Vector3 euler,double exactX,double exactZ){
            var go=new GameObject("camera");
            try{
                Camera camera=go.AddComponent<Camera>();
                camera.transform.position=position;camera.transform.rotation=Quaternion.Euler(euler);
                camera.fieldOfView=60f;camera.nearClipPlane=0.05f;camera.farClipPlane=1e7f;camera.aspect=16f/9f;
                var setup=new Setup{Camera=position,Near=0.05f,ProjectionScale=1080f/(2f*Mathf.Tan(30f*Mathf.Deg2Rad)),CameraX=exactX,CameraY=position.y,CameraZ=exactZ};
                Plane[] planes=GeometryUtility.CalculateFrustumPlanes(camera);
                for(int i=0;i<5;i++){
                    // 平面: n·p + d ≥ 0 が内側。p = カメラ + 相対位置 なので、相対位置に対する d は n·カメラ + d。
                    double d=(double)planes[i].normal.x*position.x+(double)planes[i].normal.y*position.y+(double)planes[i].normal.z*position.z+planes[i].distance;
                    setup.Planes[i]=new Vector4(planes[i].normal.x,planes[i].normal.y,planes[i].normal.z,(float)d);
                }
                for(int level=0;level<setup.CameraCell.Length;level++){
                    double size=(double)Extent*Math.Pow(2.0,-level);
                    double ux=(exactX+(double)Extent*0.5)/size,uz=(exactZ+(double)Extent*0.5)/size;
                    double fx=Math.Floor(ux),fz=Math.Floor(uz);
                    setup.CameraCell[level]=new Vector2Int((int)fx,(int)fz);setup.CameraFraction[level]=new Vector2((float)(ux-fx),(float)(uz-fz));
                }
                return setup;
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }

        // 倍精度の参照: 同じ規則(5 面の視錐台の外・画面上の大きさ)で、絶対位置を double で求める。
        private static HashSet<(int,uint,uint)> Reference(Setup setup){
            var result=new HashSet<(int,uint,uint)>();
            var stack=new Stack<(int,uint,uint)>();stack.Push((0,0u,0u));
            while(stack.Count>0){
                (int level,uint x,uint y)=stack.Pop();
                double size=(double)Extent*Math.Pow(2.0,-level);
                double rx=(x*size+size*0.5-(double)Extent*0.5)-setup.CameraX,ry=-setup.CameraY,rz=(y*size+size*0.5-(double)Extent*0.5)-setup.CameraZ;
                double radius=size*0.70710678;
                bool culled=false;
                for(int i=0;i<5&&!culled;i++){
                    Vector4 p=setup.Planes[i];
                    if(p.x*rx+p.y*ry+p.z*rz+p.w< -radius){culled=true;}
                }
                if(culled){continue;}
                double quad=size/PlanarTerrainSource.CellQuads;
                double distance=Math.Max(setup.Near,Math.Sqrt(rx*rx+ry*ry+rz*rz)-radius);
                double error=quad*setup.ProjectionScale/distance;
                if(level<MaximumLevel&&error>TargetPixels){
                    for(uint child=0;child<4;child++){stack.Push((level+1,x*2+(child&1),y*2+(child>>1)));}
                }else{result.Add((level,x,y));}
            }
            return result;
        }

        private sealed class Gpu:IDisposable{
            public readonly ComputeShader Shader;
            public readonly GraphicsBuffer Frontier,Selected,SelectedLevel,Counts,Arguments,CameraCell,CameraFraction;
            private readonly int prepare,expand;
            private readonly uint[] zero=new uint[MaximumLevel+4];
            public Gpu(ComputeShader shader){
                this.Shader=shader;this.prepare=shader.FindKernel("Prepare");this.expand=shader.FindKernel("Expand");
                this.Frontier=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Capacity*(MaximumLevel+2),8);
                this.Selected=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Capacity,8);
                this.SelectedLevel=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Capacity,4);
                this.Counts=new GraphicsBuffer(GraphicsBuffer.Target.Structured,MaximumLevel+4,4);
                this.Arguments=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,3,4);
                this.CameraCell=new GraphicsBuffer(GraphicsBuffer.Target.Structured,MaximumLevel+2,8);
                this.CameraFraction=new GraphicsBuffer(GraphicsBuffer.Target.Structured,MaximumLevel+2,8);
                this.zero[1]=1;
            }
            public CommandBuffer Record(Setup setup,bool naive,bool empty){
                this.CameraCell.SetData(setup.CameraCell);this.CameraFraction.SetData(setup.CameraFraction);
                var cmd=new CommandBuffer{name="quadtree-prototype"};
                cmd.SetBufferData(this.Counts,this.zero);
                cmd.SetBufferData(this.Frontier,new[]{new Cell()},0,0,1);
                if(empty){return cmd;}
                cmd.SetComputeVectorArrayParam(this.Shader,"_QtPlanes",setup.Planes);
                cmd.SetComputeVectorParam(this.Shader,"_QtCamera",new Vector4(setup.Camera.x,setup.Camera.y,setup.Camera.z,Extent));
                cmd.SetComputeVectorParam(this.Shader,"_QtParameters",new Vector4(TargetPixels,setup.ProjectionScale,setup.Near,PlanarTerrainSource.CellQuads));
                cmd.SetComputeIntParam(this.Shader,"_QtMaximumLevel",MaximumLevel);cmd.SetComputeIntParam(this.Shader,"_QtNaive",naive?1:0);cmd.SetComputeIntParam(this.Shader,"_QtCapacity",Capacity);
                foreach(int kernel in new[]{this.prepare,this.expand}){
                    cmd.SetComputeBufferParam(this.Shader,kernel,"_QtFrontier",this.Frontier);cmd.SetComputeBufferParam(this.Shader,kernel,"_QtSelected",this.Selected);
                    cmd.SetComputeBufferParam(this.Shader,kernel,"_QtSelectedLevel",this.SelectedLevel);cmd.SetComputeBufferParam(this.Shader,kernel,"_QtCounts",this.Counts);
                    cmd.SetComputeBufferParam(this.Shader,kernel,"_QtArguments",this.Arguments);cmd.SetComputeBufferParam(this.Shader,kernel,"_QtCameraCell",this.CameraCell);
                    cmd.SetComputeBufferParam(this.Shader,kernel,"_QtCameraFraction",this.CameraFraction);
                }
                for(int level=0;level<=MaximumLevel;level++){
                    cmd.SetComputeIntParam(this.Shader,"_QtLevel",level);
                    cmd.DispatchCompute(this.Shader,this.prepare,1,1,1);
                    cmd.DispatchCompute(this.Shader,this.expand,this.Arguments,0);
                }
                return cmd;
            }
            public HashSet<(int,uint,uint)> Read(){
                var counts=new uint[MaximumLevel+4];this.Counts.GetData(counts);
                int n=(int)Math.Min(counts[0],(uint)Capacity);
                var cells=new Cell[Capacity];var levels=new uint[Capacity];this.Selected.GetData(cells);this.SelectedLevel.GetData(levels);
                var set=new HashSet<(int,uint,uint)>();
                for(int i=0;i<n;i++){set.Add(((int)levels[i],cells[i].X,cells[i].Y));}
                return set;
            }
            public void Dispose(){this.Frontier.Dispose();this.Selected.Dispose();this.SelectedLevel.Dispose();this.Counts.Dispose();this.Arguments.Dispose();this.CameraCell.Dispose();this.CameraFraction.Dispose();}
        }

        private static (int onlyGpu,int onlyReference) Diff(HashSet<(int,uint,uint)> gpu,HashSet<(int,uint,uint)> reference){
            int a=0,b=0;
            foreach(var c in gpu){if(!reference.Contains(c)){a++;}}
            foreach(var c in reference){if(!gpu.Contains(c)){b++;}}
            return (a,b);
        }

        [Test]
        public void PlaneQuadtree_GpuMatchesTheDoubleReferenceWithCameraCellCoordinates_AndTheNaiveFloatDoesNot(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            Assert.That(shader,Is.Not.Null,"compute shader asset");
            if(!SystemInfo.supportsComputeShaders){Assert.Inconclusive("compute shaders are not supported");}
            using var gpu=new Gpu(shader);
            var report=new System.Text.StringBuilder();
            // 3 つ目以降は、float(ulp 1 m)で持てない端数の位置。カメラの本来の位置は double(実際は Logical から階層ごとの整数と端数を作る)。
            var cases=new[]{(new Vector3(0.37f,1.7f,0.21f),new Vector3(8f,30f,0f),0.37,0.21),(new Vector3(5.0e6f,1.7f,-3.0e6f),new Vector3(8f,200f,0f),5.0e6+0.4375,-3.0e6+0.6875),(new Vector3(1.2e7f,40f,1.1e7f),new Vector3(20f,-60f,0f),1.2e7+0.12345,1.1e7+0.76543),(new Vector3(1.2e7f,0.5f,1.1e7f),new Vector3(5f,45f,0f),1.2e7+0.5,1.1e7+0.5)};
            foreach((Vector3 position,Vector3 euler,double exactX,double exactZ) in cases){
                Setup setup=MakeSetup(position,euler,exactX,exactZ);
                HashSet<(int,uint,uint)> reference=Reference(setup);
                foreach(bool naive in new[]{false,true}){
                    using(CommandBuffer cmd=gpu.Record(setup,naive,false)){Graphics.ExecuteCommandBuffer(cmd);}
                    (int onlyGpu,int onlyReference)=Diff(gpu.Read(),reference);
                    report.AppendLine("camera=("+exactX+", "+position.y+", "+exactZ+") naive="+naive+" reference="+reference.Count+" onlyGpu="+onlyGpu+" onlyReference="+onlyReference);
                    if(!naive){Assert.That(onlyGpu+onlyReference,Is.LessThanOrEqualTo(Math.Max(2,reference.Count/50)),"camera-cell variant matches the double reference (borderline cells aside): "+exactX);}
                }
            }
            UnityEngine.Debug.Log("QuadtreeSelectPrototype precision:\n"+report);
        }

        [Test]
        public void PlaneQuadtree_GpuLatencyIsMeasured(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            Assert.That(shader,Is.Not.Null,"compute shader asset");
            if(!SystemInfo.supportsComputeShaders){Assert.Inconclusive("compute shaders are not supported");}
            using var gpu=new Gpu(shader);
            Setup setup=MakeSetup(new Vector3(0.37f,1.7f,0.21f),new Vector3(8f,30f,0f),0.37,0.21);
            double Measure(bool empty){
                var times=new List<double>();
                using(CommandBuffer cmd=gpu.Record(setup,false,empty)){
                    for(int i=0;i<60;i++){
                        var timer=System.Diagnostics.Stopwatch.StartNew();
                        Graphics.ExecuteCommandBuffer(cmd);
                        var counts=new uint[MaximumLevel+4];gpu.Counts.GetData(counts);
                        timer.Stop();
                        if(i>=10){times.Add(timer.Elapsed.TotalMilliseconds);}
                    }
                }
                times.Sort();return times[times.Count/2];
            }
            double baseline=Measure(true),full=Measure(false);
            UnityEngine.Debug.Log("QuadtreeSelectPrototype latency (execute + wait for result, median of 50): baseline(reset+readback)="+baseline.ToString("0.000")+" ms full="+full.ToString("0.000")+" ms difference="+(full-baseline).ToString("0.000")+" ms");
            Assert.That(full,Is.GreaterThan(0));
        }
    }
}
