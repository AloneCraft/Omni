using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 線光源（夜の通りの導線の発光。DevelopmentDocs/Plans/AsteriaNightStreet.md「光」、Shaders/Common/AsteriaLineLights.hlsl）の契約。
    /// 拡散の閉じた式が細かい点の和の参照に近いこと（線に近い 0.1〜0.5 m を含む）、線分の継ぎ目で拡散・鏡面の和が変わらないこと（ビーズが出ない）、
    /// 範囲・向きの打ち切り、鏡面の筋の位置と粗さでの薄まり、カメラ相対への変換（惑星の大きさの座標でも mm の精度）、上限を超えたときの記録。
    /// 描画が使う HLSL の関数そのものを GPU で評価し、C# の式（AsteriaLineLightMath）と一致することも確かめる。
    /// </summary>
    public sealed class AsteriaLineLightsTests{
        private static readonly Vector3 Radiance=Vector3.one;
        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaLineLightsContract.compute";
        private LineLightSettingsScope settings;

        // 静的な設定（上限・区画・まとめ）を試験の間だけ既定にし、後で元へ戻す（AsteriaLineLightSectorsTests と同じ）
        [SetUp]public void SetUp(){this.settings=new LineLightSettingsScope();}
        [TearDown]public void TearDown(){this.settings?.Dispose();this.settings=null;}

        /// <summary>
        /// 拡散の閉じた式は、4,096 点の参照に近い。線分の長さ 2・7.5・15 m、線から 0.1〜8 m（決まった乱数の向き・法線・線に沿った位置）。
        /// 差の上限は、線から 0.5 m 以内 1.5%、2 m 以内 2.5%、8 m 以内 4%（範囲の窓を 1 回で掛ける近似の分。積分そのものは閉じている。Python の float32 の写しで、
        /// 乱数 1,200 例の最大が 0.8% / 1.3% / 1.9%）。
        /// </summary>
        [Test]
        public void ClosedFormDiffuseMatchesTheFineReferenceNearAndFar(){
            var random=new System.Random(7);
            float Next(float lo,float hi)=>lo+(float)random.NextDouble()*(hi-lo);
            Vector3 Direction()=>new Vector3(Next(-1f,1f),Next(-1f,1f),Next(-1f,1f)).normalized;
            int compared=0;
            foreach(float length in new[]{2f,7.5f,15f}){
                foreach(float distance in new[]{0.1f,0.15f,0.2f,0.3f,0.5f,1f,2f,5f,8f}){
                    for(int k=0;k<12;k++){
                        Vector3 along=Direction();
                        Vector3 side=Vector3.Cross(along,Direction()).normalized;
                        float offset=Next(-length-2f,2f);
                        Vector3 a=side*distance+along*offset,b=a+along*length;
                        Vector3 normal=Direction();
                        float fine=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,normal,4096).x;
                        if(fine<1e-5f){continue;}
                        float closed=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,40f,Radiance,normal).x;
                        Assert.AreEqual(1.0,closed/fine,distance<=0.5f?0.015:distance<=2f?0.025:0.04,"長さ "+length+" m、距離 "+distance+" m、例 "+k+" の閉じた式と参照の比");
                        compared++;
                    }
                }
            }
            Assert.Greater(compared,200,"比べた例の数");
        }

        /// <summary>
        /// 実験の切れ端と同じ並び（7.5 m の線分 8 本、高さ 3.2 m の壁の線、壁から 0.15 m）で、壁の画素の拡散を線に沿って 5 cm ごとに見る（線の上 0.1・0.3・0.5 m）。
        /// 閉じた式は全区間で参照に 1% 以内（継ぎ目も含め、線に沿って滑らか）。対照: 以前の 3 点の和は、同じ画素で参照の 2 倍を超える点（ビーズ）を作る。
        /// </summary>
        [Test]
        public void WallNextToASegmentedLineIsLitWithoutBeads(){
            foreach(float above in new[]{0.1f,0.3f,0.5f}){
                float worstClosed=0f,worstThree=0f;
                for(float z=8f;z<=52f;z+=0.05f){
                    Vector3 normal=Vector3.right;
                    float closed=0f,three=0f,fine=0f;
                    for(int k=0;k<8;k++){
                        // 画素は壁（x = 0）の上の (0, 3.2 + above, z)。線の中心は壁から 0.15 m（x = 0.15）、高さ 3.2 m
                        var a=new Vector3(0.15f,-above,k*7.5f-z);
                        var b=new Vector3(0.15f,-above,(k+1)*7.5f-z);
                        closed+=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,40f,Radiance,normal).x;
                        three+=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,normal,3).x;
                        fine+=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,normal,1024).x;
                    }
                    worstClosed=Mathf.Max(worstClosed,Mathf.Abs(closed/fine-1f));
                    worstThree=Mathf.Max(worstThree,Mathf.Abs(three/fine-1f));
                }
                Assert.Less(worstClosed,0.01f,"線の上 "+above+" m の閉じた式と参照の差の最大");
                if(above<=0.3f){Assert.Greater(worstThree,1f,"対照: 線の上 "+above+" m では 3 点の和が参照から 2 倍以上外れる（この試験が点の和のビーズを検出できる）");}
            }
        }

        /// <summary>
        /// 継ぎ目: 1 本の線分を 2 本に分けても、拡散と鏡面の和は 1 本のときと同じ（鏡面は以前、光線が継ぎ目に当たると 2 倍になった）。
        /// 線分の端（つながっていない端）では、鏡面は鏡像の端を中心にぼけ、ちょうど端で半分。
        /// </summary>
        [Test]
        public void SplittingALineAtASeamDoesNotChangeTheLight(){
            Vector3 ray=new Vector3(-11.85f,3.2f,0f).normalized;
            foreach(float roughness in new[]{0.05f,0.2f}){
                for(float seam=-1f;seam<=1f;seam+=0.01f){
                    // 光線（原点から ray）が線に当たる位置が z = 0。継ぎ目を z = seam に置く
                    var start=new Vector3(-11.85f,3.2f,-7.5f);
                    var joint=new Vector3(-11.85f,3.2f,seam);
                    var end=new Vector3(-11.85f,3.2f,7.5f);
                    float whole=AsteriaLineLightMath.SpecularCoverage(start,end,0.05f,40f,ray,roughness);
                    float halves=AsteriaLineLightMath.SpecularCoverage(start,joint,0.05f,40f,ray,roughness)+AsteriaLineLightMath.SpecularCoverage(joint,end,0.05f,40f,ray,roughness);
                    Assert.Greater(whole,0.01f);
                    Assert.AreEqual(1f,halves/whole,1e-4f,"粗さ "+roughness+"、継ぎ目 "+seam+" m の鏡面の和");
                }
            }
            // つながっていない端: 光線がちょうど端に当たると半分
            float full=AsteriaLineLightMath.SpecularCoverage(new Vector3(-11.85f,3.2f,-7.5f),new Vector3(-11.85f,3.2f,7.5f),0.05f,40f,ray,0.05f);
            float atEnd=AsteriaLineLightMath.SpecularCoverage(new Vector3(-11.85f,3.2f,0f),new Vector3(-11.85f,3.2f,7.5f),0.05f,40f,ray,0.05f);
            Assert.AreEqual(0.5f,atEnd/full,1e-3f,"端の鏡面は半分");
            // 拡散: 床の画素（法線 上）と壁の画素（法線 +X）、線から 0.1〜2 m
            foreach(Vector3 normal in new[]{Vector3.up,Vector3.right}){
                foreach(float distance in new[]{0.1f,0.3f,2f}){
                    var a=new Vector3(distance,0.08f,-6f);
                    var b=new Vector3(distance,0.08f,9f);
                    float whole=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.06f,40f,Radiance,normal).x;
                    for(float seam=-1f;seam<=1f;seam+=0.25f){
                        var joint=new Vector3(distance,0.08f,seam);
                        float halves=AsteriaLineLightMath.DiffuseClosedForm(a,joint,0.06f,40f,Radiance,normal).x+AsteriaLineLightMath.DiffuseClosedForm(joint,b,0.06f,40f,Radiance,normal).x;
                        Assert.AreEqual(1f,halves/whole,2e-3f,"法線 "+normal+"、距離 "+distance+" m、継ぎ目 "+seam+" m の拡散の和");
                    }
                }
            }
        }

        [Test]
        public void ZeroBeyondRangeAndWhenFacingAway(){
            var a=new Vector3(-3f,2f,2f);
            var b=new Vector3(3f,2f,2f);
            Assert.AreEqual(0f,AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,2.5f,Radiance,Vector3.up).x,"最近点より近い range では窓の外");
            Assert.AreEqual(0f,AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,40f,Radiance,Vector3.down).x,"光源と反対を向く面は照らされない");
            // 面の平面を横切る線は、表側の部分だけが照らす（裏側の負の寄与で打ち消さない）
            var crossing=AsteriaLineLightMath.DiffuseClosedForm(new Vector3(-3f,-2f,2f),new Vector3(-3f,2f,2f),0.05f,40f,Radiance,Vector3.up).x;
            var front=AsteriaLineLightMath.DiffuseClosedForm(new Vector3(-3f,0f,2f),new Vector3(-3f,2f,2f),0.05f,40f,Radiance,Vector3.up).x;
            Assert.AreEqual(front,crossing,1e-6f,"裏側の部分は切る");
            Assert.AreEqual(0f,AsteriaLineLightMath.Window(40f,40f),1e-6f);
            Assert.AreEqual(1f,AsteriaLineLightMath.Window(0f,40f),1e-6f);
            Assert.Greater(AsteriaLineLightMath.Window(10f,40f),0.99f);
        }

        [Test]
        public void EnergyScalesWithTheRadianceAndTheCylinderSize(){
            var a=new Vector3(-3.75f,2f,2f);
            var b=new Vector3(3.75f,2f,2f);
            float one=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,40f,Radiance,Vector3.up).x;
            float two=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.05f,40f,Radiance*2f,Vector3.up).x;
            float thick=AsteriaLineLightMath.DiffuseClosedForm(a,b,0.10f,40f,Radiance,Vector3.up).x;
            Assert.AreEqual(2f,two/one,1e-4f,"放射輝度に比例");
            Assert.AreEqual(2f,thick/one,0.02f,"円筒の幅（2r）に比例（遠いので半径の加算は小さい）");
        }

        /// <summary>鏡面: 光線が線分に当たれば 1、外れるほど落ち、粗い面は薄まり、後ろの光源は 0。</summary>
        [Test]
        public void SpecularStreakFollowsTheReflectionRayAndRoughness(){
            Vector3 ray=Vector3.forward;
            // 光線の上にある線分（x 方向に 6 m、z = 5 m）
            var onRay=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,5f),new Vector3(3f,0f,5f),0.05f,40f,ray,0.05f);
            Assert.AreEqual(1f,onRay,0.02f,"滑らかな面で光線が円筒の中心を通る");
            float previous=onRay;
            foreach(float miss in new[]{0.03f,0.06f,0.12f,0.3f}){
                float c=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,miss,5f),new Vector3(3f,miss,5f),0.05f,40f,ray,0.05f);
                Assert.Less(c,previous,"外れ "+miss+" は前より弱い");
                previous=c;
            }
            float rough=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,5f),new Vector3(3f,0f,5f),0.05f,40f,ray,0.6f);
            Assert.Less(rough,onRay*0.1f,"粗い面（0.6）は円錐が広がり、円筒の放射輝度が薄まる");
            Assert.AreEqual(0f,AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,-5f),new Vector3(3f,0f,-5f),0.05f,40f,ray,0.05f),"光線の後ろにある光源は映らない");
            // 線分の外を通る光線は、端からの外れに応じて落ちる（端から 1 m 外は 0）
            Assert.Less(AsteriaLineLightMath.SpecularCoverage(new Vector3(1f,0f,5f),new Vector3(7f,0f,5f),0.05f,40f,ray,0.05f),1e-4f,"端から 1 m 外");
        }

        /// <summary>
        /// 描画の Shader の式: 描画が include する HLSL（AsteriaLineLights.hlsl の AsteriaLineLights）を GPU で評価し、C# の式（拡散の閉じた式・鏡面の割合）と一致すること、
        /// 線分を 2 本に分けても GPU の結果が変わらないこと（継ぎ目のビーズが Shader に無いこと）を確かめる。
        /// </summary>
        [Test]
        public void ShaderLineLightsMatchTheReferenceAndSeamsDoNotChangeTheLight(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            // 光源: 壁の線（z = 0〜15 m、高さ 3.2 m、壁から 0.15 m）。画素の位置はカメラ相対（カメラは原点ではなくてよい。光源と画素の差だけが効く）
            var start=new Vector3(-11.85f,3.2f,0f);
            var end=new Vector3(-11.85f,3.2f,15f);
            var joint=new Vector3(-11.85f,3.2f,7.5f);
            var le=new Vector3(12f,5f,1f);
            var pixels=new List<(Vector3 position,Vector3 normal,Vector3 view,float roughness)>();
            var camera=new Vector3(0f,1.7f,-2f);
            var positions=new List<float>();
            for(float z=5f;z<=10f;z+=0.25f){positions.Add(z);}
            // 継ぎ目（z = 7.5）のすぐ近く（筋の幅は約 ±3 cm）
            foreach(float d in new[]{-0.04f,-0.02f,-0.01f,0.005f,0.01f,0.02f,0.04f}){positions.Add(7.5f+d);}
            foreach(float z in positions){
                // 壁の画素（線の上 0.1・0.3 m）と、床の画素（壁の線の映り込みが継ぎ目 z = 7.5 の付近に来る位置を含む）
                pixels.Add((new Vector3(-12f,3.3f,z),Vector3.right,(camera-new Vector3(-12f,3.3f,z)).normalized,0.55f));
                pixels.Add((new Vector3(-12f,3.5f,z),Vector3.right,(camera-new Vector3(-12f,3.5f,z)).normalized,0.55f));
                // 床の画素 = カメラと、線の床での鏡像 (−11.85, −3.2, z) を結ぶ線が床と交わる点（反射の光線がちょうど線を通る）
                Vector3 floor=new Vector3(-11.85f*1.7f/(1.7f+3.2f),0f,camera.z+(z-camera.z)*1.7f/(1.7f+3.2f));
                pixels.Add((floor,Vector3.up,(camera-floor).normalized,0.05f));
                pixels.Add((floor+new Vector3(0.02f,0f,0f),Vector3.up,(camera-floor).normalized,0.2f));
            }
            Vector4[] one=Evaluate(shader,pixels,new[]{(start,end)},le);
            Vector4[] two=Evaluate(shader,pixels,new[]{(start,joint),(joint,end)},le);
            int specularChecked=0;
            for(int i=0;i<pixels.Count;i++){
                (Vector3 p,Vector3 n,Vector3 v,float roughness)=pixels[i];
                Vector3 diffuse=Vector3.Scale(le,AsteriaLineLightMath.DiffuseClosedForm(start-p,end-p,0.05f,40f,Vector3.one,n));
                float coverage=AsteriaLineLightMath.SpecularCoverage(start-p,end-p,0.05f,40f,Vector3.Reflect(-v,n),roughness);
                Vector3 specular=le*coverage;
                string label="画素 "+i+" "+p+" n="+n;
                Assert.AreEqual(diffuse.x,one[i*2].x,1e-3f*Mathf.Max(1f,diffuse.x),"拡散（GPU と C#） "+label);
                Assert.AreEqual(diffuse.z,one[i*2].z,1e-3f*Mathf.Max(1f,diffuse.z),"拡散の色（GPU と C#） "+label);
                Assert.AreEqual(specular.x,one[i*2+1].x,1e-3f*Mathf.Max(1f,specular.x),"鏡面（GPU と C#） "+label);
                Assert.AreEqual(one[i*2].x,two[i*2].x,2e-3f*Mathf.Max(1f,one[i*2].x),"拡散が継ぎ目で変わらない（GPU） "+label);
                Assert.AreEqual(one[i*2+1].x,two[i*2+1].x,1e-3f*Mathf.Max(1f,one[i*2+1].x),"鏡面が継ぎ目で変わらない（GPU） "+label);
                if(coverage>0.1f){specularChecked++;}
            }
            Assert.Greater(specularChecked,4,"筋の上の画素（鏡面がある画素）を含む");
        }

        /// <summary>
        /// 光源（局所 = カメラ相対。原点 0・回転なし）を区画の一覧にして、描画と同じ HLSL を GPU で評価する。
        /// </summary>
        private static Vector4[] Evaluate(ComputeShader shader,List<(Vector3 position,Vector3 normal,Vector3 view,float roughness)> pixels,(Vector3 a,Vector3 b)[] lights,Vector3 le){
            var list=new List<AsteriaLineLight>();
            foreach(var l in lights){list.Add(new AsteriaLineLight(l.a.x,l.a.y,l.a.z,l.b.x,l.b.y,l.b.z,0.05f,40f,le));}
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(list,0,0,0,Quaternion.identity,AsteriaLineLights.DefaultSectorLength,AsteriaLineLights.DefaultSectorCapacity);
            return EvaluateTable(shader,pixels,table,Vector3.zero,Quaternion.identity,false);
        }

        /// <summary>
        /// 区画の一覧 table を描画と同じ buffer の形で compute に渡し、画素（カメラ相対の位置・法線・視線。天体座標の軸）ごとの (拡散, 鏡面) を返す。
        /// originRel = 通りの原点のカメラ相対の位置、rotation = 通りの局所 → 天体座標、allLights = 全光源を回す（検証の参照）。
        /// </summary>
        internal static Vector4[] EvaluateTable(ComputeShader shader,List<(Vector3 position,Vector3 normal,Vector3 view,float roughness)> pixels,AsteriaLineLightSectorTable table,Vector3 originRel,Quaternion rotation,bool allLights,string kernelName="Evaluate",int outputsPerPixel=2){
            var inputs=new List<Vector4>();
            foreach(var p in pixels){
                inputs.Add(new Vector4(p.position.x,p.position.y,p.position.z,p.roughness));
                inputs.Add(new Vector4(p.normal.x,p.normal.y,p.normal.z,0f));
                inputs.Add(new Vector4(p.view.x,p.view.y,p.view.z,0f));
            }
            Vector4[] lightData=table.PackLightData();
            uint[] sectorData=table.PackSectorData();
            int kernel=shader.FindKernel(kernelName);
            var results=new Vector4[pixels.Count*outputsPerPixel];
            using(var input=new ComputeBuffer(inputs.Count,16))
            using(var output=new ComputeBuffer(results.Length,16))
            using(var lightBuffer=new ComputeBuffer(lightData.Length,16))
            using(var sectorBuffer=new ComputeBuffer(sectorData.Length,4)){
                input.SetData(inputs);
                lightBuffer.SetData(lightData);
                sectorBuffer.SetData(sectorData);
                shader.SetBuffer(kernel,"_Inputs",input);
                shader.SetBuffer(kernel,"_Results",output);
                shader.SetBuffer(kernel,"_AsteriaLineLightData",lightBuffer);
                shader.SetBuffer(kernel,"_AsteriaLineLightSectorData",sectorBuffer);
                shader.SetInt("_Count",pixels.Count);
                shader.SetVector("_AsteriaLineLightSectors",table.SectorParams);
                shader.SetVector("_AsteriaLineLightsParams",new Vector4(table.LightCount,0f,0f,allLights?1f:0f));
                shader.SetVector("_AsteriaStreetOriginRel",originRel);
                shader.SetVector("_AsteriaStreetCol0",rotation*Vector3.right);
                shader.SetVector("_AsteriaStreetCol1",rotation*Vector3.up);
                shader.SetVector("_AsteriaStreetCol2",rotation*Vector3.forward);
                shader.Dispatch(kernel,(pixels.Count+63)/64,1,1);
                output.GetData(results);
            }
            return results;
        }

        /// <summary>
        /// カメラ相対の変換: 惑星の半径の大きさの座標（6.5e6 m）で、光源と通りの原点の差 0.123 m が float の局所の端点にそのまま出て、
        /// 原点とカメラの差（倍精度で引いてから float）も mm を保つ（float で先に引くと 0.5 m 刻みになる）。
        /// </summary>
        [Test]
        public void CameraRelativeUploadKeepsMillimetersAtPlanetScale(){
            var lights=new[]{new AsteriaLineLight(6500000.123,3.0,-4.0,6500000.123,3.0,6.0,0.05f,40f,Vector3.one)};
            try{
                AsteriaLineLights.SetLights(lights,6500000.0,3.0,-4.0,Quaternion.identity);
                AsteriaLineLights.BeginCamera(true,6500000.0-0.456,3.0,-4.0);
                AsteriaLineLightSectorTable table=AsteriaLineLights.Table;
                Assert.AreEqual(1,AsteriaLineLights.Uploaded);
                Assert.AreEqual(0.123f,table.LocalA[0].x,1e-6f,"始点の局所の x");
                Assert.AreEqual(0f,table.LocalA[0].z,1e-6f);
                Assert.AreEqual(10f,table.LocalB[0].z,1e-6f,"終点の局所の z（10 m 先）");
                Assert.AreEqual(40f,table.LocalA[0].w);
                Assert.AreEqual(0.05f,table.LocalB[0].w);
                Vector4 origin=Shader.GetGlobalVector("_AsteriaStreetOriginRel");
                Assert.AreEqual(0.456f,origin.x,1e-6f,"通りの原点のカメラ相対の x");
                Assert.AreEqual(0.579f,origin.x+table.LocalA[0].x,1e-6f,"始点のカメラ相対の x = 原点 + 局所");
            }finally{AsteriaLineLights.Clear();}
        }

        /// <summary>
        /// 区画の上限を超えた光源は黙って減らさず数える（<see cref="AsteriaLineLights.Dropped"/>）。カメラの位置が取れなければ光を足さない（Fail Closed）。
        /// 光源の数そのものには上限が無い（旧方式の配列 64 本の上限は無くなった）。
        /// </summary>
        [Test]
        public void UploadRecordsWhatTheSectorCapacityDroppedAndFailsClosedWithoutACamera(){
            var lights=new List<AsteriaLineLight>();
            for(int i=0;i<70;i++){lights.Add(new AsteriaLineLight(0.1*i,0,0,0.1*i,0,1,0.05f,40f,Vector3.one));}
            int capacityWas=AsteriaLineLights.SectorCapacity;
            try{
                AsteriaLineLights.SectorCapacity=64;
                AsteriaLineLights.SetLights(lights,0,0,0,Quaternion.identity);
                AsteriaLineLights.BeginCamera(true,0,0,0);
                Assert.AreEqual(70,AsteriaLineLights.Uploaded,"光源の数（buffer の本数）は上限で切らない");
                Assert.AreEqual(AsteriaLineLights.Table.SectorCount*6,AsteriaLineLights.Dropped,"どの区画にも 70 本が届き、上限 64 を超えた 6 本を区画ごとに数える");
                Assert.AreEqual(70f,Shader.GetGlobalVector("_AsteriaLineLightsParams").x);
                AsteriaLineLights.BeginCamera(false,0,0,0);
                Assert.AreEqual(0,AsteriaLineLights.Uploaded,"カメラの位置が取れなければ光を足さない（Fail Closed）");
                Assert.AreEqual(0f,Shader.GetGlobalVector("_AsteriaLineLightsParams").x);
                Assert.AreEqual("camera position unavailable",AsteriaLineLights.FailReason);
            }finally{AsteriaLineLights.SectorCapacity=capacityWas;AsteriaLineLights.Clear();}
        }

        /// <summary>
        /// 実験 E3(b): 惑星の座標（6.5e6 m）でカメラを 1 mm ずつ 100 歩動かすと、渡される相対位置（通りの原点のカメラ相対 + 光源の局所の端点）は 1 mm ずつ滑らかに変わる
        /// （段・跳び・止まりが無い）。カメラの座標も光源も float にすると 0.5 m 刻みになり、全歩で同じ値か 0.5 m の跳びになる。
        /// 光源が 10 m 先と 1 km 先（float の刻みが 1 mm の 6% の距離）で、歩ごとの変化が 1 mm から 0.1 mm 以上ずれないことを確かめる。
        /// </summary>
        [Test]
        public void MillimeterCameraStepsMoveTheUploadedEndpointSmoothlyAtPlanetScale(){
            const double planet=6500000.0;
            foreach(double distance in new[]{10.0,1000.0}){
                var lights=new[]{new AsteriaLineLight(planet+distance,3.0,-4.0,planet+distance,3.0,6.0,0.05f,40f,Vector3.one)};
                float previous=float.NaN;
                try{
                    // 通りの原点は光源の近く（光源の局所の端点は小さい）。カメラは原点から distance 離れる
                    AsteriaLineLights.SetLights(lights,planet+distance-2.0,3.0,-4.0,Quaternion.identity);
                    for(int i=0;i<=100;i++){
                        AsteriaLineLights.BeginCamera(true,planet+0.001*i,3.0,-4.0);
                        float x=Shader.GetGlobalVector("_AsteriaStreetOriginRel").x+AsteriaLineLights.Table.LocalA[0].x;
                        if(i>0){
                            Assert.AreEqual(-0.001f,x-previous,distance>100?1e-4f:3e-6f,"距離 "+distance+" m、歩 "+i+" の変化は 1 mm（段・跳びが無い）");
                        }
                        previous=x;
                    }
                    Assert.AreEqual((float)distance-0.1f,previous,distance>100?1e-4f:3e-6f,"100 歩で 10 cm 近づく");
                }finally{AsteriaLineLights.Clear();}
            }
        }

        [Test]
        public void RejectsNonPositiveRadiusAndRange(){
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>new AsteriaLineLight(0,0,0,1,0,0,0f,40f,Vector3.one));
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>new AsteriaLineLight(0,0,0,1,0,0,0.05f,0f,Vector3.one));
        }
    }
}
