using NUnit.Framework;
using UnityEngine;

namespace VirtualizedGeometry.Tests{
    /// <summary>ビルド済みmeshの頂点を GPU へ上げるときの圧縮(位置 21 bit、法線は八面体 16 bit、UV は範囲が狭ければ 16 bit ずつ・そうでなければ float)が、描画に影響しない精度で元へ戻ること。</summary>
    public sealed class VirtualGeometryVertexCompressionTests{
        [Test]
        public void Position_RoundTripsWithinOneQuantizationStep(){
            var bounds=new Bounds(new Vector3(120,-40,7),new Vector3(300,80,0.5f));
            VirtualGeometryVertexCompression.GetPositionRange(bounds,out Vector3 minimum,out Vector3 extent);
            var random=new System.Random(12345);
            for(int i=0;i<2000;i++){
                var position=new Vector3(
                    bounds.min.x+(float)random.NextDouble()*bounds.size.x,bounds.min.y+(float)random.NextDouble()*bounds.size.y,bounds.min.z+(float)random.NextDouble()*bounds.size.z);
                var vertex=new VirtualGeometryPackedVertex(position,Vector3.up,Vector2.zero);
                VirtualGeometryCompressedVertex packed=VirtualGeometryVertexCompression.Encode(in vertex,minimum,extent);
                Vector3 restored=VirtualGeometryVertexCompression.DecodePosition(in packed,minimum,extent);
                // 1 目盛り = 幅 / (2^21-1)。float の丸めを少し足す。
                Assert.That(Mathf.Abs(restored.x-position.x),Is.LessThanOrEqualTo(extent.x/2097151f+bounds.size.x*1e-6f));
                Assert.That(Mathf.Abs(restored.y-position.y),Is.LessThanOrEqualTo(extent.y/2097151f+bounds.size.y*1e-6f));
                Assert.That(Mathf.Abs(restored.z-position.z),Is.LessThanOrEqualTo(extent.z/2097151f+1e-6f));
            }
        }

        [Test]
        public void Uv_PackedInTheAssetRange_RoundTripsWithinOneStep(){
            var vertices=new VirtualGeometryPackedVertex[2000];
            var random=new System.Random(777);
            for(int i=0;i<vertices.Length;i++){
                vertices[i]=new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(0.25f+(float)random.NextDouble()*0.75f,-0.5f+(float)random.NextDouble()*0.5f));
            }
            VirtualGeometryVertexCompression.GetUvRange(vertices,out Vector2 uvMinimum,out float uvExtent);
            Assert.That(VirtualGeometryVertexCompression.CanPackUv(uvExtent),Is.True);
            var words=new uint[vertices.Length*VirtualGeometryVertexCompression.VertexWords(true)];
            VirtualGeometryVertexCompression.EncodeWords(vertices,0,vertices.Length,Vector3.zero,Vector3.one,true,uvMinimum,uvExtent,words);
            Assert.That(VirtualGeometryVertexCompression.VertexBytes(true),Is.EqualTo(16));
            for(int i=0;i<vertices.Length;i++){
                Vector2 restored=VirtualGeometryVertexCompression.DecodeUv(words[i*4+3],uvMinimum,uvExtent);
                float step=uvExtent/65535f;
                Assert.That(Mathf.Abs(restored.x-vertices[i].UV.x),Is.LessThanOrEqualTo(step*0.5f+1e-6f));
                Assert.That(Mathf.Abs(restored.y-vertices[i].UV.y),Is.LessThanOrEqualTo(step*0.5f+1e-6f));
            }
        }

        [Test]
        public void Uv_OutOfPackableRange_StaysFloat(){
            // 範囲の幅が上限を超える(タイルした UV)、幅が 0、非有限のときは詰めず、float のビット列のまま 5 word にする。
            var wide=new[]{new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(0f,0f)),new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(8.5f,3f))};
            VirtualGeometryVertexCompression.GetUvRange(wide,out Vector2 minimum,out float extent);
            Assert.That(VirtualGeometryVertexCompression.CanPackUv(extent),Is.False);
            var words=new uint[10];
            VirtualGeometryVertexCompression.EncodeWords(wide,0,2,Vector3.zero,Vector3.one,false,Vector2.zero,0f,words);
            Assert.That(VirtualGeometryVertexCompression.VertexBytes(false),Is.EqualTo(20));
            Assert.That(System.BitConverter.Int32BitsToSingle(unchecked((int)words[8])),Is.EqualTo(8.5f));
            Assert.That(System.BitConverter.Int32BitsToSingle(unchecked((int)words[9])),Is.EqualTo(3f));
            var flat=new[]{new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(0.5f,0.5f))};
            VirtualGeometryVertexCompression.GetUvRange(flat,out _,out float flatExtent);
            Assert.That(VirtualGeometryVertexCompression.CanPackUv(flatExtent),Is.False,"a zero-width range is the 'no range' marker");
            var invalid=new[]{new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(float.NaN,0f)),new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(1f,1f))};
            VirtualGeometryVertexCompression.GetUvRange(invalid,out _,out float invalidExtent);
            Assert.That(VirtualGeometryVertexCompression.CanPackUv(invalidExtent),Is.False);
        }

        [Test]
        public void SamePosition_AlwaysEncodesToTheSameBits(){
            // 簡略化は元の頂点を選ぶだけなので、同じ頂点はどの段の cluster でも同じ位置になる(段の境目で割れない)。
            var bounds=new Bounds(Vector3.zero,new Vector3(10,10,10));
            VirtualGeometryVertexCompression.GetPositionRange(bounds,out Vector3 minimum,out Vector3 extent);
            var vertex=new VirtualGeometryPackedVertex(new Vector3(1.234567f,-4.5f,2.25f),Vector3.forward,new Vector2(3.5f,-2.25f));
            VirtualGeometryCompressedVertex first=VirtualGeometryVertexCompression.Encode(in vertex,minimum,extent);
            VirtualGeometryCompressedVertex second=VirtualGeometryVertexCompression.Encode(in vertex,minimum,extent);
            Assert.That(second.PositionLow,Is.EqualTo(first.PositionLow));Assert.That(second.PositionHigh,Is.EqualTo(first.PositionHigh));
        }

        [Test]
        public void BoundsCorners_StayInsideTheRangeAfterQuantization(){
            var bounds=new Bounds(new Vector3(5,5,5),new Vector3(2,4,6));
            VirtualGeometryVertexCompression.GetPositionRange(bounds,out Vector3 minimum,out Vector3 extent);
            foreach(Vector3 corner in new[]{bounds.min,bounds.max}){
                var vertex=new VirtualGeometryPackedVertex(corner,Vector3.up,Vector2.zero);
                VirtualGeometryCompressedVertex packed=VirtualGeometryVertexCompression.Encode(in vertex,minimum,extent);
                Vector3 restored=VirtualGeometryVertexCompression.DecodePosition(in packed,minimum,extent);
                Assert.That((restored-corner).magnitude,Is.LessThan(1e-4f));
            }
        }

        [Test]
        public void Normal_RoundTripsInEveryHemisphere(){
            var random=new System.Random(777);
            for(int i=0;i<4000;i++){
                var normal=new Vector3((float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1);
                if(normal.sqrMagnitude<1e-4f){continue;}
                normal.Normalize();
                var vertex=new VirtualGeometryPackedVertex(Vector3.zero,normal,Vector2.zero);
                VirtualGeometryCompressedVertex packed=VirtualGeometryVertexCompression.Encode(in vertex,Vector3.zero,Vector3.one);
                Vector3 restored=VirtualGeometryVertexCompression.DecodeNormal(packed.Normal);
                Assert.That(Vector3.Angle(restored,normal),Is.LessThan(0.05f),"normal "+normal);
            }
            foreach(Vector3 axis in new[]{Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back}){
                var vertex=new VirtualGeometryPackedVertex(Vector3.zero,axis,Vector2.zero);
                VirtualGeometryCompressedVertex packed=VirtualGeometryVertexCompression.Encode(in vertex,Vector3.zero,Vector3.one);
                Assert.That(Vector3.Angle(VirtualGeometryVertexCompression.DecodeNormal(packed.Normal),axis),Is.LessThan(0.05f),"axis "+axis);
            }
        }

        [Test]
        public void Uv_IsStoredWithoutLoss(){
            var vertex=new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,new Vector2(1234.5678f,-0.000123f));
            VirtualGeometryCompressedVertex packed=VirtualGeometryVertexCompression.Encode(in vertex,Vector3.zero,Vector3.one);
            Assert.That(System.BitConverter.Int32BitsToSingle(unchecked((int)packed.UvX)),Is.EqualTo(1234.5678f));
            Assert.That(System.BitConverter.Int32BitsToSingle(unchecked((int)packed.UvY)),Is.EqualTo(-0.000123f));
        }

        [Test]
        public void VertexStrides_MatchTheShaderStructs(){
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<VirtualGeometryCompressedVertex>(),Is.EqualTo(VirtualGeometryCompressedVertex.Stride));
            Assert.That(VirtualGeometryCompressedVertex.Stride,Is.LessThan(VirtualGeometryPackedVertex.Stride));
        }
    }
}
