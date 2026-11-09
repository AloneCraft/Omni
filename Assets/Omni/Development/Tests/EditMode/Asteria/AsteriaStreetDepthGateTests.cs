using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの線光源の深度の門（Runtime/Street/AsteriaStreetDepthGate.cs、Shaders/Common/AsteriaStreetDepthGate.hlsl）の契約。
    /// 門は、前段の深度より厳密に奥の fragment（ZTest Equal で必ず捨てられる）だけ線光源を飛ばす。見える fragment（前段と同じ式のビット単位で同じ深度）は飛ばさない。
    /// 判定は製品が使う HLSL の関数そのものを GPU で評価し、C# の参照と比べる。使えない条件（Fail Closed）は C# の純粋な判定を調べる。
    /// </summary>
    public sealed class AsteriaStreetDepthGateTests{
        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaDepthGateContract.compute";

        private static float NextUp(float v)=>BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(v)+(v>=0f?1:-1));
        private static bool IsDenormal(float v)=>v!=0f&&Math.Abs(v)<1.17549435e-38f;
        private static float NextDown(float v)=>v==0f?-float.Epsilon:BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(v)+(v>0f?-1:1));

        /// <summary>深度の代表値（反転 Z の 1 = 近い面、0 = 遠い面、Radial の遠景の小さな値を含む）。</summary>
        private static readonly float[] Depths={0f,1f,0.5f,0.0123f,3.1e-7f,0.99999f,1e-30f};

        /// <summary>C# の参照の表どおり（等しい・1 ulp 奥・1 ulp 手前・大きく奥）: On は奥だけ、Inverse はその逆、Off は常に飛ばさない。</summary>
        [Test]
        public void ReferenceSkipsOnlyStrictlyFartherFragments(){
            foreach(float d in Depths){
                // 反転 Z: 奥 = 小さい
                Assert.IsFalse(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.On,d,d,true),"等しい深度は飛ばさない（見える fragment） d="+d);
                Assert.IsFalse(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.On,d,d,false),"等しい深度は飛ばさない（非反転） d="+d);
                Assert.IsTrue(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.On,NextDown(d),d,true),"1 ulp 奥は飛ばす（反転 Z） d="+d);
                Assert.IsFalse(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.On,NextUp(d),d,true),"手前は飛ばさない（反転 Z） d="+d);
                Assert.IsTrue(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.On,NextUp(d),d,false),"1 ulp 奥は飛ばす（非反転） d="+d);
                Assert.IsTrue(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.Inverse,d,d,true),"Inverse は見える fragment を飛ばす d="+d);
                Assert.IsFalse(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.Inverse,NextDown(d),d,true),"Inverse は隠れる fragment を計算する d="+d);
                Assert.IsFalse(AsteriaStreetDepthGate.SkipsLineLights(AsteriaStreetDepthGate.GateMode.Off,NextDown(d),d,true),"Off は飛ばさない d="+d);
            }
        }

        /// <summary>HLSL の判定（AsteriaDepthGateSkipsLineLights）が、全部の組（動作 3 × 反転 2 × 深度の代表値 × 等しい・1 ulp の前後・大きな差）で C# の参照と一致する。</summary>
        [Test]
        public void ShaderGateMatchesTheReferenceBitForBit(){
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            var cases=new List<Vector4>();
            var expected=new List<bool>();
            foreach(AsteriaStreetDepthGate.GateMode mode in new[]{AsteriaStreetDepthGate.GateMode.Off,AsteriaStreetDepthGate.GateMode.On,AsteriaStreetDepthGate.GateMode.Inverse}){
                foreach(bool reversed in new[]{true,false}){
                    foreach(float gate in Depths){
                        foreach(float fragment in new[]{gate,NextUp(gate),NextDown(gate),gate*0.5f,gate+0.25f}){
                            // 非正規化数（0 の 1 ulp の隣など）は GPU が 0 に潰してよいので比べない（潰れても等しい側 = 飛ばさない側に倒れる）
                            if(IsDenormal(fragment)||IsDenormal(gate)){continue;}
                            cases.Add(new Vector4((float)(int)mode,fragment,gate,reversed?1f:0f));
                            expected.Add(AsteriaStreetDepthGate.SkipsLineLights(mode,fragment,gate,reversed));
                        }
                    }
                }
            }
            var results=new uint[cases.Count];
            using(var input=new ComputeBuffer(cases.Count,16))
            using(var output=new ComputeBuffer(cases.Count,4)){
                input.SetData(cases);
                int kernel=shader.FindKernel("Evaluate");
                shader.SetBuffer(kernel,"_Cases",input);
                shader.SetBuffer(kernel,"_Results",output);
                shader.SetInt("_Count",cases.Count);
                shader.Dispatch(kernel,(cases.Count+63)/64,1,1);
                output.GetData(results);
            }
            int skipped=0;
            for(int i=0;i<cases.Count;i++){
                Vector4 c=cases[i];
                Assert.AreEqual(expected[i],results[i]==1u,FormattableString.Invariant($"mode={c.x} fragment={c.y:R} gate={c.z:R} reversed={c.w}"));
                if(expected[i]){skipped++;}
            }
            Assert.Greater(skipped,0,"飛ばす組を含む（判定の検証が空振りしない）");
        }

        /// <summary>使える条件: Depth Priming・MSAA なし・浮動小数 32 bit の深度（Stencil 付きも）・画像として読める深度・R32 を描ける。</summary>
        [TestCase(GraphicsFormat.D32_SFloat)]
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt)]
        public void GateIsAvailableWithDepthPrimingAndFloatDepth(GraphicsFormat depth){
            Assert.IsNull(AsteriaStreetDepthGate.UnavailableReason(true,depth,MSAASamples.None,false,true));
        }

        /// <summary>
        /// 使えない条件では門を使わない（Fail Closed = 全部を計算する、門の無い結果）: Depth Priming が無い・読めない（WebGPU・WebGL では URP が無効にする）、
        /// 量子化された深度（D24・D16。写した値が見える fragment の深度と等しくならない）、MSAA、back buffer の深度、R32 を描けない。
        /// </summary>
        [Test]
        public void GateFailsClosedWithoutTheExactPrimedDepth(){
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(false,GraphicsFormat.D32_SFloat_S8_UInt,MSAASamples.None,false,true),"Depth Priming なし");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(null,GraphicsFormat.D32_SFloat_S8_UInt,MSAASamples.None,false,true),"Depth Priming を読めない");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(true,GraphicsFormat.D24_UNorm_S8_UInt,MSAASamples.None,false,true),"D24");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(true,GraphicsFormat.D16_UNorm,MSAASamples.None,false,true),"D16");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(true,GraphicsFormat.D32_SFloat_S8_UInt,MSAASamples.MSAA4x,false,true),"MSAA");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(true,GraphicsFormat.D32_SFloat_S8_UInt,MSAASamples.None,true,true),"back buffer");
            Assert.IsNotNull(AsteriaStreetDepthGate.UnavailableReason(true,GraphicsFormat.D32_SFloat_S8_UInt,MSAASamples.None,false,false),"R32 を描けない");
        }

        /// <summary>既定は有効（On）。</summary>
        [Test]
        public void GateIsOnByDefault(){
            Assert.AreEqual(AsteriaStreetDepthGate.GateMode.On,new AsteriaStreetDepthGate().Mode);
        }
    }
}
