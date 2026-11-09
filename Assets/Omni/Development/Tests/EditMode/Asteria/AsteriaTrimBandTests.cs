using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの段 0 の箱の色が使う「トリムシートの帯の平均」（Shaders/Common/AsteriaStreetTrimBand.hlsl）の契約。
    /// トリムシートは取り込みの最大サイズで大きさが変わる（Editor・2gb ティア 4096、1gb 2048、web 1024。AsteriaKitTierScope）。
    /// どの大きさでも、帯 k の値は「その帯の画素の平均」でなければならない（隣の帯が混ざらない）。製品が使う HLSL の関数そのものを GPU で評価する。
    /// </summary>
    public sealed class AsteriaTrimBandTests{
        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaTrimBandContract.compute";
        private const int Bands=8;
        /// <summary>HLSL の AsteriaTrimBandNoCap と同じ（上限なし）。</summary>
        private const float NoCap=1.0e30f;

        /// <summary>帯 k の基準の色。帯どうしが十分に違う（隣の帯が混ざると誤差が 0.1 を超える）。</summary>
        private static Color BandColor(int band)=>new Color((band+1)/9f,1f-(band+1)/9f,((band*3)%8+1)/9f,1f);

        /// <summary>
        /// 帯ごとに色が違い、帯の中は横に 4 画素ごとに明暗（1.0 倍・0.5 倍）が交互の、リニアのシート（mip あり）。帯の平均 = 基準の色 × 0.75。
        /// </summary>
        private static Texture2D CreateSheet(int size){
            var sheet=new Texture2D(size,size,TextureFormat.RGBA32,true,true){wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[size*size];
            int bandHeight=size/Bands;
            for(int y=0;y<size;y++){
                Color band=BandColor(y/bandHeight);
                for(int x=0;x<size;x++){
                    float shade=(x/4)%2==0?1f:0.5f;
                    pixels[y*size+x]=new Color(band.r*shade,band.g*shade,band.b*shade,1f);
                }
            }
            sheet.SetPixels32(pixels);
            sheet.Apply(true,true);
            return sheet;
        }

        private static Vector4[] EvaluateBands(ComputeShader shader,Texture2D sheet,float rgbCap){
            int kernel=shader.FindKernel("Evaluate");
            var results=new Vector4[Bands];
            using(var output=new ComputeBuffer(Bands,16)){
                shader.SetTexture(kernel,"_Sheet",sheet);
                shader.SetBuffer(kernel,"_Results",output);
                shader.SetFloat("_RgbCap",rgbCap);
                shader.Dispatch(kernel,1,1,1);
                output.GetData(results);
            }
            return results;
        }

        private static ComputeShader Load(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            return shader;
        }

        /// <summary>シートの大きさ（4096・2048・1024・512）に依らず、帯 k の平均は帯 k の画素の平均（基準の色 × 0.75）。固定の mip の段だと 4096 以外で隣の帯が混ざる。</summary>
        [TestCase(4096)]
        [TestCase(2048)]
        [TestCase(1024)]
        [TestCase(512)]
        public void EachBandAveragesOnlyItsOwnPixelsAtAnySheetSize(int size){
            ComputeShader shader=Load();
            Texture2D sheet=CreateSheet(size);
            try{
                Vector4[] result=EvaluateBands(shader,sheet,NoCap);
                for(int band=0;band<Bands;band++){
                    Color expected=BandColor(band)*0.75f;
                    string label="シート "+size+" px の帯 "+band;
                    Assert.AreEqual(expected.r,result[band].x,0.01f,label+" の r");
                    Assert.AreEqual(expected.g,result[band].y,0.01f,label+" の g");
                    Assert.AreEqual(expected.b,result[band].z,0.01f,label+" の b");
                }
            }finally{Object.DestroyImmediate(sheet);}
        }

        /// <summary>rgb は上限で切り詰める（反射率の上限）: 上限 0.4 なら、各帯の平均 min(基準の色 × 0.75, 0.4)。上限なしと有りで、上限を超える帯だけが変わる。</summary>
        [Test]
        public void CapLimitsOnlyTheBandsAboveIt(){
            ComputeShader shader=Load();
            Texture2D sheet=CreateSheet(1024);
            try{
                Vector4[] result=EvaluateBands(shader,sheet,0.4f);
                int capped=0;
                for(int band=0;band<Bands;band++){
                    Color c=BandColor(band);
                    float Expected(float v)=>Mathf.Min(v*0.75f,0.4f);
                    if(c.r*0.75f>0.4f||c.g*0.75f>0.4f||c.b*0.75f>0.4f){capped++;}
                    string label="帯 "+band;
                    Assert.AreEqual(Expected(c.r),result[band].x,0.01f,label+" の r");
                    Assert.AreEqual(Expected(c.g),result[band].y,0.01f,label+" の g");
                    Assert.AreEqual(Expected(c.b),result[band].z,0.01f,label+" の b");
                }
                Assert.Greater(capped,0,"上限を超える帯を含む（切り詰めの検証が空振りしない）");
            }finally{Object.DestroyImmediate(sheet);}
        }
    }
}
