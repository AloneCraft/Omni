using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの床の画面空間の反射（実験 E2。Docs/Plans/AsteriaNightStreet.md「E2 の結果」、Shaders/AsteriaStreetSsr.shader）の契約。
    /// (1) 光線を画面上の等間隔で進むときの位置の式（透視の補正）: 描画が使う HLSL の関数（AsteriaStreetSsrMath.hlsl）を GPU で評価し、投影の定義と C# の参照モデルの両方と比べる。
    /// (2) 無効・カメラ無し・線光源の診断・床の印を書かない材質のとき、パスを足さず forward が床の鏡面を足し続けること（Fail Closed）。
    /// (3) 床と壁の材質が、床の画素の印（Stencil）を書く設定であること。
    /// Shader の見た目（床の画素の印で導線の帯を除く・反射の当たり）は Game View の実画像（street:dump、street:debug、street:ssr:debug:12）と GPU 時間で確かめる。
    /// </summary>
    public sealed class AsteriaStreetSsrTests{
        private static readonly int SsrId=Shader.PropertyToID("_AsteriaStreetSsr");
        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaStreetSsrContract.compute";
        private const string ShaderPath="Assets/Omni/Development/Asteria/Shaders/AsteriaStreetSsr.shader";
        private const string FloorMaterialPath="Assets/Omni/Development/Asteria/Materials/AsteriaStreetFloor.mat";
        private const string WallMaterialPath="Assets/Omni/Development/Asteria/Materials/AsteriaStreetWall.mat";

        /// <summary>視点（原点）から +Z を見る焦点距離 1 の針穴の画面位置。</summary>
        private static Vector2 Project(Vector3 p)=>new Vector2(p.x/p.z,p.y/p.z);

        private static readonly (Vector3 start,Vector3 direction,float length)[] RayCases={
            (new Vector3(0.3f,-1.7f,4f),new Vector3(0.1f,0.2f,0.97f).normalized,60f),   // 奥へ（壁・空へ）
            (new Vector3(-2f,-1.7f,10f),new Vector3(-0.3f,0.1f,0.9f).normalized,30f),
            (new Vector3(1f,-1.7f,30f),new Vector3(0.02f,0.05f,-0.99f).normalized,20f), // 手前へ（視点へ近づく）
        };

        /// <summary>
        /// 参照モデル（C#）: 画面上で等間隔に進んだ点の 3 次元の位置が、光線の上にあり、投影が画面上の線形の補間と一致する（透視の補正が正しい）。
        /// これは式の正しさ（参照モデル）の確認で、描画の Shader の式の確認ではない（Shader は <see cref="ShaderRayParameterMatchesTheProjection"/>）。
        /// </summary>
        [Test]
        public void ReferenceModelStepsMatchTheProjectionOfTheRay(){
            foreach(var c in RayCases){
                Vector3 end=c.start+c.direction*c.length;
                Assert.Greater(end.z,0.1f,"終点は視点の前");
                Vector2 uv0=Project(c.start),uv1=Project(end);
                for(int i=0;i<=10;i++){
                    float s=i/10f;
                    float t=AsteriaStreetSsr.RayParameter(c.start.z,end.z,c.length,s);
                    Vector2 projected=Project(c.start+c.direction*t);
                    Vector2 expected=Vector2.Lerp(uv0,uv1,s);
                    Assert.AreEqual(expected.x,projected.x,1e-3f,"x  s="+s);
                    Assert.AreEqual(expected.y,projected.y,1e-3f,"y  s="+s);
                }
            }
        }

        [Test]
        public void ReferenceModelCoversTheWholeRayAndHandlesRaysParallelToTheImagePlane(){
            Assert.AreEqual(0f,AsteriaStreetSsr.RayParameter(5f,40f,60f,0f),1e-4f);
            Assert.AreEqual(60f,AsteriaStreetSsr.RayParameter(5f,40f,60f,1f),1e-3f);
            // 奥行きが変わらない光線（画像の平面と平行）は、画面上の線形の動きと 3 次元の線形の動きが一致する
            Assert.AreEqual(15f,AsteriaStreetSsr.RayParameter(8f,8f,60f,0.25f),1e-4f);
            // 遠ざかる光線は、画面上の等間隔では手前側が細かい（t は s より小さい）
            Assert.Less(AsteriaStreetSsr.RayParameter(5f,40f,60f,0.5f),30f);
        }

        /// <summary>
        /// 実際の Shader の式: 描画が include する HLSL の関数（AsteriaStreetSsrMath.hlsl の AsteriaStreetSsrRayT）を GPU で評価し、
        /// (a) 画面上で等間隔の s に対する点の投影が、画面上の線形の補間と一致すること（投影の定義。C# の写しに依らない）、(b) C# の参照モデルと一致することを確かめる。
        /// 平行な光線（奥行き一定）と、手前へ向かう光線を含む。Shader の式を誤ると（例: 1/w の補間を画面上の線形へ戻す）(a) が外れる。
        /// </summary>
        [Test]
        public void ShaderRayParameterMatchesTheProjection(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            var inputs=new System.Collections.Generic.List<Vector4>();
            var rays=new System.Collections.Generic.List<(Vector3 start,Vector3 direction,float length,float s)>();
            foreach(var c in RayCases){
                Vector3 end=c.start+c.direction*c.length;
                for(int i=0;i<=10;i++){
                    float s=i/10f;
                    inputs.Add(new Vector4(c.start.z,end.z,c.length,s));
                    rays.Add((c.start,c.direction,c.length,s));
                }
            }
            // 奥行きが変わらない光線（画像の平面と平行。分岐 |dw| < 1e-4）
            var parallelStart=new Vector3(-3f,-1.7f,8f);
            var parallelDirection=new Vector3(0.96f,0.28f,0f);
            for(int i=0;i<=4;i++){
                float s=i/4f;
                inputs.Add(new Vector4(8f,8f,20f,s));
                rays.Add((parallelStart,parallelDirection,20f,s));
            }
            int kernel=shader.FindKernel("RayT");
            Vector4[] results;
            using(var input=new ComputeBuffer(inputs.Count,16))
            using(var output=new ComputeBuffer(inputs.Count,16)){
                input.SetData(inputs);
                shader.SetBuffer(kernel,"_Inputs",input);
                shader.SetBuffer(kernel,"_Results",output);
                shader.SetInt("_Count",inputs.Count);
                shader.Dispatch(kernel,(inputs.Count+63)/64,1,1);
                results=new Vector4[inputs.Count];
                output.GetData(results);
            }
            for(int i=0;i<inputs.Count;i++){
                (Vector3 start,Vector3 direction,float length,float s)=rays[i];
                float gpuT=results[i].x;
                Vector3 end=start+direction*length;
                Vector2 expected=Vector2.Lerp(Project(start),Project(end),s);
                Vector2 projected=Project(start+direction*gpuT);
                string label="case "+i+" s="+s+" t(GPU)="+gpuT;
                Assert.AreEqual(expected.x,projected.x,2e-3f,"投影 x  "+label);
                Assert.AreEqual(expected.y,projected.y,2e-3f,"投影 y  "+label);
                float reference=AsteriaStreetSsr.RayParameter(inputs[i].x,inputs[i].y,length,s);
                Assert.AreEqual(reference,gpuT,1e-3f*Mathf.Max(1f,length),"参照モデルとの差  "+label);
            }
        }

        /// <summary>
        /// 光線の深度の近道（AsteriaStreetSsrMappedEgocentric。1 段ごとに目の写像と指数の加算を求めない）は、自己中心の Radial（目の差分 0、state.z = 0）で、Radial の正本
        /// OmniRadialScreenToMappedCameraRelative と同じ値になる（View Scale の大小・近距離から 80 m・方向を振って確かめる）。
        /// 対照: 目の差分が 0 でないと両者は違う値になる（この近道は自己中心のときだけ使い、光線の結果もそのときだけ使うことの根拠）。
        /// </summary>
        [Test]
        public void EgocentricMappedPositionShortcutEqualsTheRadialMapping(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath);
            var points=new System.Collections.Generic.List<Vector4>();
            var random=new System.Random(5);
            foreach(float d in new[]{0.3f,1.7f,6f,25f,80f}){
                for(int k=0;k<6;k++){
                    Vector3 v=new Vector3((float)random.NextDouble()*2f-1f,(float)random.NextDouble()*2f-1f,(float)random.NextDouble()*2f-1f).normalized*d;
                    points.Add(new Vector4(v.x,v.y,v.z,0f));
                }
            }
            int kernel=shader.FindKernel("MappedEgocentric");
            Vector4[] Run(float log2ViewScale,Vector4 eyeRelative){
                var results=new Vector4[points.Count*2];
                using(var input=new ComputeBuffer(points.Count,16))
                using(var output=new ComputeBuffer(results.Length,16)){
                    input.SetData(points);
                    shader.SetBuffer(kernel,"_Inputs",input);
                    shader.SetBuffer(kernel,"_Results",output);
                    shader.SetInt("_Count",points.Count);
                    shader.SetVector("_OmniRadialCamera_State",new Vector4(1f,0f,0f,0f));
                    shader.SetVector("_OmniRadialCamera_Curve",new Vector4(1f,0f,10f,log2ViewScale));
                    shader.SetVector("_OmniRadialCamera_EyeRelative",eyeRelative);
                    shader.Dispatch(kernel,(points.Count+63)/64,1,1);
                    output.GetData(results);
                }
                return results;
            }
            foreach(float log2ViewScale in new[]{-3f,0f,6f,24f}){
                Vector4[] r=Run(log2ViewScale,Vector4.zero);
                for(int i=0;i<points.Count;i++){
                    Vector3 truth=r[i*2],shortcut=r[i*2+1];
                    Assert.Greater(truth.magnitude,0f,"写像後の位置は 0 でない");
                    Assert.AreEqual(0f,(truth-shortcut).magnitude,1e-5f*Mathf.Max(1f,truth.magnitude),"log2 View Scale "+log2ViewScale+" 点 "+i+" の近道と Radial の正本");
                }
            }
            Vector4[] eye=Run(6f,new Vector4(2f,0f,0f,0f));
            int differing=0;
            for(int i=0;i<points.Count;i++){if(((Vector3)eye[i*2]-(Vector3)eye[i*2+1]).magnitude>1e-3f){differing++;}}
            Assert.Greater(differing,points.Count/2,"対照: 目の差分があると近道は正本と違う（自己中心のときだけ使う）");
        }

        /// <summary>試験が検証する関数を、描画の Shader が実際に使っていること（Shader が別の式を持つと、GPU の試験は通っても描画の式は検証されない）。</summary>
        [Test]
        public void SsrShaderUsesTheVerifiedRayParameterFunction(){
            string text=File.ReadAllText(ShaderPath);
            StringAssert.Contains("Common/AsteriaStreetSsrMath.hlsl",text,"式を include していない");
            StringAssert.Contains("AsteriaStreetSsrRayT(",text,"式を呼んでいない");
            StringAssert.DoesNotContain("rcp(invW)",text,"Shader の中に式の写しが残っている");
            StringAssert.Contains("AsteriaStreetSsrMappedEgocentric(",text,"試験が検証する近道を使っていない");
        }

        /// <summary>無効・カメラが取れない・片付けのどれでも、forward が床の線光源の鏡面を足す（_AsteriaStreetSsr.x = 0）。床の粗さのむらの印（y）は SSR と独立。</summary>
        [Test]
        public void ForwardKeepsTheFloorSpecularWhenTheEffectCannotRun(){
            Vector4 before=Shader.GetGlobalVector(SsrId);
            try{
                var ssr=new AsteriaStreetSsr();
                Assert.IsFalse(ssr.Enabled,"既定は無効");
                Assert.IsFalse(ssr.WetVariation,"粗さのむらも既定は無効");
                Shader.SetGlobalVector(SsrId,new Vector4(1f,0f,0f,0f));
                ssr.BeginCamera(null,false,12f,60f,0.05f,true);
                Assert.AreEqual(0f,Shader.GetGlobalVector(SsrId).x,"無効: forward が足す");
                ssr.Enabled=true;ssr.WetVariation=true;
                int enqueued=AsteriaStreetSsr.EnqueuedCount;
                Shader.SetGlobalVector(SsrId,new Vector4(1f,0f,0f,0f));
                ssr.BeginCamera(null,false,12f,60f,0.05f,true);
                Vector4 global=Shader.GetGlobalVector(SsrId);
                Assert.AreEqual(0f,global.x,"カメラが無い: パスを足さず、forward が足す");
                Assert.AreEqual(1f,global.y,"粗さのむらの印");
                Assert.AreEqual(enqueued,AsteriaStreetSsr.EnqueuedCount,"パスを足していない");
                Shader.SetGlobalVector(SsrId,new Vector4(1f,1f,0f,0f));
                ssr.Release();
                Assert.AreEqual(Vector4.zero,Shader.GetGlobalVector(SsrId),"片付けで forward へ返す");
            }finally{
                Shader.SetGlobalVector(SsrId,before);
            }
        }

        /// <summary>
        /// 線光源の診断（street:debug:1〜8）の間は、パスを足さない（診断は forward だけの結果。検査値へ鏡面を足さない）。床の印を書かない材質でも足さない。
        /// 診断が 0・材質が印を書くときは足す（この試験が、足す条件を取り違えていないことの対照）。
        /// </summary>
        [Test]
        public void PassIsNotAddedForLineLightDiagnosticsOrUnmarkedMaterials(){
            if(UniversalRenderPipeline.asset==null){Assert.Ignore("URP の資産が現在の描画方式でない。");}
            Vector4 before=Shader.GetGlobalVector(SsrId);
            int debugBefore=AsteriaLineLights.DebugMode;
            var go=new GameObject("AsteriaStreetSsrTestCamera"){hideFlags=HideFlags.HideAndDontSave};
            var ssr=new AsteriaStreetSsr{Enabled=true};
            try{
                Camera camera=go.AddComponent<Camera>();
                Assert.That(camera.cameraType,Is.EqualTo(CameraType.Game));
                if(!ssr.Available){Assert.Fail("SSR の Shader / Material を作れない: "+AsteriaStreetSsr.LastSkip);}
                Assert.That(camera.GetUniversalAdditionalCameraData().scriptableRenderer,Is.Not.Null);

                AsteriaLineLights.DebugMode=0;
                int count=AsteriaStreetSsr.EnqueuedCount;
                ssr.BeginCamera(camera,true,12f,60f,0.05f,true);
                Assert.AreEqual(count+1,AsteriaStreetSsr.EnqueuedCount,"対照: 診断なし・印あり = パスを足す");

                foreach(int mode in new[]{1,2,3,4,5,6,7,8}){
                    AsteriaLineLights.DebugMode=mode;
                    count=AsteriaStreetSsr.EnqueuedCount;
                    Shader.SetGlobalVector(SsrId,new Vector4(1f,0f,0f,0f));
                    ssr.BeginCamera(camera,true,12f,60f,0.05f,true);
                    Assert.AreEqual(count,AsteriaStreetSsr.EnqueuedCount,"診断 "+mode+": パスを足さない");
                    Assert.AreEqual(0f,Shader.GetGlobalVector(SsrId).x,"診断 "+mode+": forward が床の鏡面を足す");
                }

                AsteriaLineLights.DebugMode=0;
                count=AsteriaStreetSsr.EnqueuedCount;
                Shader.SetGlobalVector(SsrId,new Vector4(1f,0f,0f,0f));
                ssr.BeginCamera(camera,true,12f,60f,0.05f,false);
                Assert.AreEqual(count,AsteriaStreetSsr.EnqueuedCount,"印を書かない材質: パスを足さない");
                Assert.AreEqual(0f,Shader.GetGlobalVector(SsrId).x,"印を書かない材質: forward が床の鏡面を足す");
            }finally{
                AsteriaLineLights.DebugMode=debugBefore;
                ssr.Release();
                Object.DestroyImmediate(go);
                Shader.SetGlobalVector(SsrId,before);
            }
        }

        /// <summary>床と壁の材質の資産が、床の画素の印（床が bit を立て、壁と導線の帯が消す）を書く設定であること。古い資産だと SSR はパスを足さない（鏡面は forward だけ）。</summary>
        [Test]
        public void StreetMaterialAssetsWriteTheFloorStencilMark(){
            var floor=AssetDatabase.LoadAssetAtPath<Material>(FloorMaterialPath);
            var wall=AssetDatabase.LoadAssetAtPath<Material>(WallMaterialPath);
            Assert.That(floor,Is.Not.Null,FloorMaterialPath);
            Assert.That(wall,Is.Not.Null,WallMaterialPath);
            Assert.IsTrue(AsteriaStreetStrip.MarksFloorStencil(floor,wall),"床と壁の材質の _AsteriaStencilRef・_AsteriaStencilWriteMask（AsteriaSceneBuilder が ConfigureFloorStencil で書く）");
        }

        [Test]
        public void FloorStencilMarkRequiresTheFloorToSetAndTheWallToClearTheBit(){
            Shader shader=Shader.Find("Omni/Asteria/AsteriaStructure");
            Assert.That(shader,Is.Not.Null);
            var floor=new Material(shader);
            var wall=new Material(shader);
            try{
                Assert.IsFalse(AsteriaStreetStrip.MarksFloorStencil(floor,wall),"既定（何も書かない）");
                Assert.IsFalse(AsteriaStreetStrip.MarksFloorStencil(null,wall));
                AsteriaStreetStrip.ConfigureFloorStencil(floor,wall);
                Assert.IsTrue(AsteriaStreetStrip.MarksFloorStencil(floor,wall));
                // 壁が bit を消さない（導線の帯が床の印を残す）設定は不可
                wall.SetFloat(AsteriaStreetStrip.StencilWriteMaskProperty,0f);
                Assert.IsFalse(AsteriaStreetStrip.MarksFloorStencil(floor,wall),"壁が消さない");
                AsteriaStreetStrip.ConfigureFloorStencil(floor,wall);
                floor.SetFloat(AsteriaStreetStrip.StencilWriteMaskProperty,0f);
                Assert.IsFalse(AsteriaStreetStrip.MarksFloorStencil(floor,wall),"床が立てない");
                // 印の設定を持たない Shader の材質
                var plain=new Material(Shader.Find("Hidden/Omni/Asteria/StreetSsr"));
                try{Assert.IsFalse(AsteriaStreetStrip.MarksFloorStencil(plain,wall),"印の設定を持たない");}finally{Object.DestroyImmediate(plain);}
            }finally{
                Object.DestroyImmediate(floor);Object.DestroyImmediate(wall);
            }
        }
    }
}
