using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 交点方式(面と視線の交点)へ渡す「描画の中心を物体座標で表した値」が、Logical で求めた値と一致することを確かめます
    /// (<see cref="Omni.Rendering.Radial.FacePlaneEyeObject"/>)。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md(段階 A)。
    /// </summary>
    public sealed class FacePlaneEyeObjectTests{
        [Test]
        public void Gpu_PreparedEyeMatchesProductBits()
        {
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            int kernel=shader.FindKernel("EyeFromRelative");
            var inputs=new System.Collections.Generic.List<(Omni.Logical.Matrix3x3 basis,Omni.Logical.Vector3 relative)>();
            foreach (double length in new[]{1e3,1e9,1e18,1e27})
            foreach (double angle in new[]{0d,30d,77d})
            foreach (double side in new[]{1d,16d})
            {
                var basis=Basis(2,length,3,angle);
                var local=new Omni.Logical.Vector3(S(-0.5-side/2),S(-0.3),S(-0.1));
                Assert.That(Omni.Logical.Matrix3x3.TryMultiplyVector(basis,local,out var relative),Is.True);
                inputs.Add((basis,relative));
            }
            int columns=inputs.Count;
            var identity=Omni.Logical.Matrix3x3.Identity;
            var zero=Omni.Logical.Scalar.Zero;
            inputs.Add((identity,Omni.Logical.Vector3.Zero));
            inputs.Add((default,Omni.Logical.Vector3.Zero));
            inputs.Add((identity,new Omni.Logical.Vector3(Omni.Logical.Scalar.MinValue,zero,zero)));
            inputs.Add((Basis(1e-20,1,1,0),new Omni.Logical.Vector3(S(1e24),zero,zero)));
            var quantum=new Omni.Logical.Scalar(new Omni.Logical.IntRaw(1,0,0));
            inputs.Add((Basis(1e27,1e18,1e12,0),new Omni.Logical.Vector3(quantum,quantum,quantum)));
            foreach (int exponent in new[]{24,53,64,96,127,160,190})
            foreach (int n in new[]{-1,0,1})
            foreach (int parity in new[]{0,1})
            {
                var v=(System.Numerics.BigInteger.One<<exponent)+
                    ((2*parity+1)*(System.Numerics.BigInteger.One<<(exponent-24)))+n;
                var value=new Omni.Logical.Scalar(new Omni.Logical.IntRaw((ulong)(v&ulong.MaxValue),
                    (ulong)((v>>64)&ulong.MaxValue),(ulong)(v>>128)));
                Assert.That(Omni.Logical.Scalar.TryNegate(value,out var negative),Is.True);
                inputs.Add((identity,new Omni.Logical.Vector3(value,negative,quantum)));
            }
            var random=new System.Random(801);
            var bytes=new byte[24];
            Omni.Logical.Scalar Next()
            {
                random.NextBytes(bytes);
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(BitConverter.ToUInt64(bytes,0),
                    BitConverter.ToUInt64(bytes,8),BitConverter.ToUInt64(bytes,16)));
            }
            var variants=new[]{ identity, Basis(-3,4,0.25,30), Basis(1e18,1e27,1e9,23),
                Basis(2,1e9,3,77), Basis(1,1,1,45) };
            for (int i=0;i<4096;i++)
                inputs.Add((variants[i%variants.Length],new Omni.Logical.Vector3(Next(),Next(),Next())));
            var matrices=new uint[58*inputs.Count];
            var positions=new uint[21*inputs.Count];
            var expected=new uint[8*inputs.Count];
            void Put(uint[] buffer,int offset,Omni.Logical.Scalar v)
            {
                var raw=v.Raw;
                buffer[offset]=(uint)(raw.Limb0&uint.MaxValue);
                buffer[offset+1]=(uint)(raw.Limb0>>32);
                buffer[offset+2]=(uint)(raw.Limb1&uint.MaxValue);
                buffer[offset+3]=(uint)(raw.Limb1>>32);
                buffer[offset+4]=(uint)(raw.Limb2&uint.MaxValue);
                buffer[offset+5]=(uint)(raw.Limb2>>32);
            }
            int valid=0;
            for (int i=0;i<inputs.Count;i++)
            {
                var (basis,relative)=inputs[i];
                var prepared=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis);
                var m=prepared.Inverse;
                int b=i*58;
                Put(matrices,b,m.M00); Put(matrices,b+6,m.M01); Put(matrices,b+12,m.M02);
                Put(matrices,b+18,m.M10); Put(matrices,b+24,m.M11); Put(matrices,b+30,m.M12);
                Put(matrices,b+36,m.M20); Put(matrices,b+42,m.M21); Put(matrices,b+48,m.M22);
                matrices[b+54]=unchecked((uint)prepared.K0);
                matrices[b+55]=unchecked((uint)prepared.K1);
                matrices[b+56]=unchecked((uint)prepared.K2);
                matrices[b+57]=prepared.Valid?1u:0u;
                Put(positions,i*21,relative.X); Put(positions,i*21+7,relative.Y); Put(positions,i*21+14,relative.Z);
                bool ok=Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in prepared,in relative,out var high,out var low);
                if (i<columns) Assert.That(ok,Is.True);
                if (ok) valid++;
                for (int j=0;j<4;j++)
                {
                    expected[i*8+j]=unchecked((uint)BitConverter.SingleToInt32Bits(high[j]));
                    expected[i*8+4+j]=unchecked((uint)BitConverter.SingleToInt32Bits(low[j]));
                }
            }
            using var preparedBuffer=new ComputeBuffer(matrices.Length,4);
            using var relativeBuffer=new ComputeBuffer(positions.Length,4);
            using var result=new ComputeBuffer(expected.Length,4);
            shader.SetInt("Count",inputs.Count);
            shader.SetBuffer(kernel,"Parents",preparedBuffer);
            shader.SetBuffer(kernel,"Positions",relativeBuffer);
            shader.SetBuffer(kernel,"Differences",result);
            preparedBuffer.SetData(matrices);
            relativeBuffer.SetData(positions);
            shader.Dispatch(kernel,(inputs.Count+63)/64,1,1);
            var actual=new uint[expected.Length];
            result.GetData(actual);
            int errors=0;
            for (int i=0;i<actual.Length;i++)
                if (actual[i]!=expected[i] && ++errors<=6)
                    TestContext.WriteLine($"eye object={i/8} lane={i%8} cpu={expected[i]:X8} gpu={actual[i]:X8}");
            TestContext.WriteLine($"EyeGPU count={inputs.Count} valid={valid} fallback={inputs.Count-valid} errors={errors}");
            Assert.That(errors,Is.Zero);
            // 相対位置に範囲外の印が付いた場合は前の有効値を再利用しない。
            positions[6]=4;
            relativeBuffer.SetData(positions,6,6,1);
            shader.Dispatch(kernel,(inputs.Count+63)/64,1,1);
            result.GetData(actual);
            Array.Clear(expected,0,8);
            Assert.That(actual,Is.EqualTo(expected));
            int sparse=shader.FindKernel("EyeSparse");
            shader.SetBuffer(sparse,"Parents",preparedBuffer);
            shader.SetBuffer(sparse,"Positions",relativeBuffer);
            shader.SetBuffer(sparse,"Differences",result);
            result.SetData(new uint[actual.Length]);
            shader.Dispatch(sparse,(inputs.Count+63)/64,1,1);
            result.GetData(actual);
            Assert.That(actual,Is.EqualTo(expected));
            TestContext.WriteLine($"EyeSparse count={inputs.Count} errors=0");
            // 同じ相対位置全件を単位基底として再計算。先頭は失敗印を残す。
            int fast=shader.FindKernel("EyeIdentity");
            shader.SetBuffer(fast,"Positions",relativeBuffer);
            shader.SetBuffer(fast,"Differences",result);
            shader.Dispatch(fast,(inputs.Count+63)/64,1,1);
            result.GetData(actual);
            var unit=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(identity);
            for (int i=1;i<inputs.Count;i++)
            {
                var delta=inputs[i].relative;
                Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in unit,in delta,out var high,out var low);
                for (int j=0;j<8;j++)
                    expected[i*8+j]=unchecked((uint)BitConverter.SingleToInt32Bits(j<4 ? high[j] : low[j-4]));
            }
            Assert.That(actual,Is.EqualTo(expected));
            TestContext.WriteLine($"EyeIdentity count={inputs.Count} errors=0");
            VerifyCameraSlots(shader,relativeBuffer,result,inputs,preparedBuffer,positions);
        }

        private static void VerifyCameraSlots(ComputeShader shader,ComputeBuffer positions,ComputeBuffer eye,
            System.Collections.Generic.List<(Omni.Logical.Matrix3x3 basis,Omni.Logical.Vector3 relative)> inputs,
            ComputeBuffer prepared,uint[] original)
        {
            int count=inputs.Count, capacity=count+4;
            var layout=Omni.BatchRendering.RadialSceneBatchGpuLayout.Create(capacity);
            Assert.That(layout.Validate(out string reason),Is.True,reason);
            int kernel=shader.FindKernel("WriteCameraSlot"),validate=shader.FindKernel("ValidateCameraSlot");
            int subtract=shader.FindKernel("RelativeFromWorld"), transform=shader.FindKernel("EyeSparse");
            var absolute=new uint[count*84];
            for (int i=0;i<count;i++)
                for (int axis=0;axis<3;axis++)
                    Array.Copy(original,21*i+axis*7,absolute,84*i+axis*6,6);
            absolute[72]=1; // 階層合成の失敗を模擬する。
            using var world=new ComputeBuffer(absolute.Length,4);
            using var camera=new ComputeBuffer(18,4);
            world.SetData(absolute);
            shader.SetInt("CameraIndex",0);
            shader.SetBuffer(subtract,"Parents",world);
            shader.SetBuffer(subtract,"Cameras",camera);
            shader.SetBuffer(subtract,"Differences",positions);
            shader.SetBuffer(transform,"Parents",prepared);
            shader.SetBuffer(transform,"Positions",positions);
            shader.SetBuffer(transform,"Differences",eye);
            using var batch=new GraphicsBuffer(GraphicsBuffer.Target.Raw,layout.TotalByteCount/4,4);
            using var indices=new ComputeBuffer(count,4);
            using var status=new ComputeBuffer(count,4);
            using var failed=new ComputeBuffer(1,4);
            var failures=new uint[1];
            shader.SetBuffer(validate,"Positions",positions);
            shader.SetBuffer(validate,"CellIds",indices);
            shader.SetBuffer(validate,"Differences",status);
            shader.SetBuffer(validate,"RejectedCount",failed);
            shader.SetBuffer(kernel,"RejectedCount",failed);
            var expected=new uint[layout.TotalByteCount/4];
            for (int w=0;w<expected.Length;w++) expected[w]=0xa0130000u^(uint)w;
            batch.SetData(expected);
            shader.SetBuffer(kernel,"Batch",batch);
            shader.SetBuffer(kernel,"CellIds",indices);
            shader.SetBuffer(kernel,"EyeWords",eye);
            shader.SetBuffer(kernel,"Positions",positions);
            shader.SetBuffer(kernel,"Differences",status);
            shader.SetInt("ResidentCapacity",capacity);
            shader.SetInt("BaseExponentOffset",layout.RadialTransformExponentsOffset);
            var ids=new uint[count];
            var flags=new uint[count];
            var rejected=new bool[count];
            var actual=new uint[expected.Length];
            uint Bits(float v)=>unchecked((uint)BitConverter.SingleToInt32Bits(v));
            var cameraWords=new uint[18];
            var zero=Omni.Logical.Scalar.Zero;
            bool recover=false;
            foreach (bool complete in new[]{false,true})
            foreach (ulong x in new ulong[]{0,1,1UL<<32,0})
            {
                if (complete && x==0 && absolute[72]!=0)
                {
                    // 解除は1語だけ。最初の失敗群の後に同じ常駐スロットを復旧させる。
                    absolute[72]=0;
                    world.SetData(absolute,72,72,1);
                }
                var before=complete ? (uint[])expected.Clone() : null;
                int slot=x==1 ? Omni.BatchRendering.RadialSceneBatchGpuLayout.CameraPacketCapacity-1 : 0;
                // 復旧後は以前の成功時とは別の位置へ移し、古い枠の再利用を検出する。
                uint y=recover ? 17u : 0u;
                var center=new Omni.Logical.Vector3(new Omni.Logical.Scalar(new Omni.Logical.IntRaw(0,0,x)),
                    new Omni.Logical.Scalar(new Omni.Logical.IntRaw(0,(ulong)y<<32,0)),zero);
                cameraWords[9]=y;
                cameraWords[4]=unchecked((uint)x);
                cameraWords[5]=(uint)(x>>32);
                camera.SetData(cameraWords);
                bool reverse=slot!=0;
                int[] offsets={layout.GetCameraRelativeTransformRelativeOffset(slot),
                    layout.GetCameraRelativeTransformExponentsOffset(slot),
                    layout.GetFacePlaneEyeObjectHighOffset(slot),layout.GetFacePlaneEyeObjectLowOffset(slot)};
                for (int i=0;i<count;i++)
                {
                    flags[i]=uint.MaxValue;
                    ids[i]=(uint)(reverse ? count-i : i+1);
                    if (reverse && i==1) ids[i]=0;
                    if (reverse && i==2) ids[i]=(uint)capacity;
                    bool ok=Omni.Logical.Vector3.TrySubtract(inputs[i].relative,center,out var relative);
                    rejected[i]=(i==0 && absolute[72]!=0) || ids[i]==0 || ids[i]>=capacity || !ok;
                    if (rejected[i]) continue;
                    int d=4*(int)ids[i];
                    if (!Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(relative,
                        out var m,out float e)) Assert.Fail($"CPU position {i}");
                    int t=offsets[0]/4+d;
                    expected[t]=Bits(m.x); expected[t+1]=Bits(m.y); expected[t+2]=Bits(m.z); expected[t+3]=0;
                    Array.Copy(expected,layout.RadialTransformExponentsOffset/4+d,expected,offsets[1]/4+d,4);
                    expected[offsets[1]/4+d]=Bits(e);
                    Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(inputs[i].basis,relative,out var hi,out var lo);
                    for (int j=0;j<4;j++)
                    {
                        expected[offsets[2]/4+d+j]=Bits(hi[j]);
                        expected[offsets[3]/4+d+j]=Bits(lo[j]);
                    }
                }
                shader.SetInts("SlotOffsets",offsets);
                shader.SetInt("RequireComplete",complete ? 1 : 0);
                failures[0]=0;
                failed.SetData(failures);
                indices.SetData(ids);
                status.SetData(flags);
                shader.Dispatch(subtract,(count*3+63)/64,1,1);
                shader.Dispatch(transform,(count+63)/64,1,1);
                shader.Dispatch(validate,(count+63)/64,1,1);
                shader.Dispatch(kernel,(count+63)/64,1,1);
                failed.GetData(failures);
                int errors=Array.FindAll(rejected,v=>v).Length;
                Assert.That(failures[0],Is.EqualTo((uint)errors));
                if (complete && errors>0) expected=before;
                if (complete && x==(1UL<<32)) recover=true;
                if (y!=0)
                {
                    Assert.That(errors,Is.Zero);
                    Assert.That(expected[offsets[0]/4+5],Is.Not.EqualTo(before[offsets[0]/4+5]));
                }
                status.GetData(flags);
                for (int i=0;i<count;i++)
                    if (flags[i]!=(rejected[i] ? 1u : 0u))
                        Assert.Fail($"slot={slot} index={i} status={flags[i]}");
                batch.GetData(actual);
                for (int w=0;w<expected.Length;w++)
                    if (expected[w]!=actual[w])
                        Assert.Fail($"slot={slot} word={w} offset={offsets[0]/4} cpu={expected[w]:X8} gpu={actual[w]:X8}");
                TestContext.WriteLine($"CameraSlot slot={slot} centerRawHigh={x} y={y} count={count} rejected={errors} complete={complete} bytes={layout.TotalByteCount} errors=0");
            }
        }

        [Test]
        public void AbsoluteOriginAndRelativeDistance_KeepIndependentFaceCoordinates(){
            var basis = Basis(1, 1, 1, 0);
            var one = Omni.Logical.Scalar.One;
            var zero = Omni.Logical.Scalar.Zero;
            // 最大値の 1 m 手前でも、相対差を float に変換する前に取り出せること。
            Assert.That(Omni.Logical.Scalar.TrySubtract(Omni.Logical.Scalar.MaxValue, one, out var limit), Is.True);
            var distances = new[] {
                S(0.001), S(0.01), S(1), S(10), S(100), S(1000), S(1e5), S(1e6),
                S(6371000), S(384400000), S(149597870700), S(1e13), S(9.4607304725808e15),
                S(9.4607304725808e20), limit
            };
            foreach (var distance in distances){
                Assert.That(Omni.Logical.Scalar.TryAdd(distance, one, out var translated), Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(translated, distance, out var delta), Is.True);
                Assert.That(delta, Is.EqualTo(one));
                foreach (var relative in new[] { delta, distance }){
                    var offset = new Omni.Logical.Vector3(zero, zero, relative);
                    Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                        basis, offset, out Vector4 high, out Vector4 low), Is.True);
                    Assert.That(high.w, Is.EqualTo(1f));
                    Assert.That(relative.TryToDouble(out double expected), Is.True);
                    double actual = -((double)high.z + low.z);
                    Assert.That(Math.Abs(actual - expected) / expected, Is.LessThan(1e-12), expected.ToString("R"));
                }
            }
            Assert.That(Omni.Logical.Scalar.TryAdd(Omni.Logical.Scalar.MaxValue, one, out _), Is.False);
        }

        private static Omni.Logical.Scalar S(double value){
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value,out var result),Is.True,value.ToString("R"));
            return result;
        }

        /// <summary>基底 = 回転(z 軸まわり angle 度)× 倍率(width, length, depth)。行優先(matrix * vector)。</summary>
        private static Omni.Logical.Matrix3x3 Basis(double width,double length,double depth,double angle){
            double c=Math.Cos(angle*Math.PI/180.0),s=Math.Sin(angle*Math.PI/180.0);
            return new Omni.Logical.Matrix3x3(
                S(c*width),S(-s*length),S(0.0),
                S(s*width),S(c*length),S(0.0),
                S(0.0),S(0.0),S(depth));
        }

        /// <summary>
        /// 長さ 10³〜10²⁷ m の柱(小さな Mesh × 大きな倍率)の側面の 1〜16 m 横に描画の中心がある場合、
        /// 上位 + 下位が、物体座標の正しい値と一致する。
        /// 軸に沿った柱は 10⁻¹² 以内。30° 傾けた柱は、Logical の逆行列の刻み(2⁻⁹⁶)× 長さの数倍以内
        /// (10¹⁸ m で 10⁻¹¹、10²⁷ m で約 10⁻² の物体座標。側面の近くでの奥行きの誤差の上限になる)。
        /// </summary>
        [Test, Category("Unit")]
        public void TryEncode_柱の側面の近くで物体座標を高い精度で返す(
            [Values(1.0e3,1.0e9,1.0e18,1.0e27)] double length,
            [Values(1.0,16.0)] double sideMeters,
            [Values(0.0,30.0)] double angle){
            const double width=2.0,depth=3.0;
            // 物体座標で見た描画の中心(側面 x = +0.5 の sideMeters 外、長さ方向 0.3、奥行き 0.1)。
            var expected=new double[]{0.5+sideMeters/width,0.3,0.1};
            Omni.Logical.Matrix3x3 basis=Basis(width,length,depth,angle);
            var centerObject=new Omni.Logical.Vector3(S(expected[0]),S(expected[1]),S(expected[2]));
            Assert.That(Omni.Logical.Matrix3x3.TryMultiplyVector(basis,centerObject,out var centerMinusObject),Is.True);
            Assert.That(Omni.Logical.Vector3.TryNegate(centerMinusObject,out var objectMinusCenter),Is.True);

            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                basis,objectMinusCenter,out Vector4 high,out Vector4 low),Is.True);

            Assert.That(high.w,Is.EqualTo(1f));
            double tolerance=angle==0.0?1.0e-12:1.0e-12+length*Math.Pow(2.0,-92);
            for(int axis=0;axis<3;axis++){
                double actual=(double)high[axis]+low[axis];
                Assert.That(Math.Abs(actual-expected[axis]),Is.LessThanOrEqualTo(tolerance),
                    $"axis={axis} actual={actual:R} expected={expected[axis]:R}");
            }
        }

        /// <summary>
        /// 基底の準備(逆行列)を使い回しても、中心ごとに作り直した値とビット単位で同じ。
        /// BRG はカメラが動くたびに全部の物の値を作るので、基底が変わらない間は準備を使い回す(2026-11-21)。
        /// </summary>
        [Test, Category("Unit")]
        public void TryEncode_準備した基底を使い回しても同じ値を返す(
            [Values(1.0e3,1.0e18)] double length,[Values(0.0,30.0)] double angle){
            Omni.Logical.Matrix3x3 basis=Basis(2.0,length,3.0,angle);
            var prepared=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis);
            Assert.That(prepared.Valid,Is.True);
            Assert.That(prepared.Matches(basis),Is.True);
            foreach(double side in new[]{1.0,4.0,16.0,250.0}){
                var objectMinusCenter=new Omni.Logical.Vector3(S(-side),S(0.7*side),S(-0.2));
                Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(basis,objectMinusCenter,out Vector4 freshHigh,out Vector4 freshLow),Is.True);
                Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in prepared,in objectMinusCenter,out Vector4 reusedHigh,out Vector4 reusedLow),Is.True);
                Assert.That(reusedHigh,Is.EqualTo(freshHigh),$"side={side}");
                Assert.That(reusedLow,Is.EqualTo(freshLow),$"side={side}");
            }
            Assert.That(prepared.Matches(Basis(2.0,length*2.0,3.0,angle)),Is.False,"基底が違えば作り直す");
            Assert.That(default(Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis).Matches(basis),Is.False,"まだ準備していない");
        }

        /// <summary>倍率 0 の軸がある(退化した)基底は作れず、両方 0(GPU は最も近い頂点から測る交点方式へ戻る)。</summary>
        [Test, Category("Unit")]
        public void TryEncode_退化した基底は使えない印を返す(){
            Omni.Logical.Matrix3x3 basis=Basis(0.0,1.0e9,1.0,0.0);
            var objectMinusCenter=new Omni.Logical.Vector3(S(1.0),S(2.0),S(3.0));

            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                basis,objectMinusCenter,out Vector4 high,out Vector4 low),Is.False);
            Assert.That(high,Is.EqualTo(Vector4.zero));
            Assert.That(low,Is.EqualTo(Vector4.zero));
            // 準備も「使えない」を覚え、使い回しても同じく両方 0
            var prepared=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis);
            Assert.That(prepared.Valid,Is.False);
            Assert.That(prepared.Matches(basis),Is.True);
            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                in prepared,in objectMinusCenter,out high,out low),Is.False);
            Assert.That(high,Is.EqualTo(Vector4.zero));
            Assert.That(low,Is.EqualTo(Vector4.zero));
        }
    }
}
