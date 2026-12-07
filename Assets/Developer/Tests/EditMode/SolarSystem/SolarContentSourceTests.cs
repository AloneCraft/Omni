using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Omni.SolarSystem.Surface;
using Omni.Streaming;

namespace Omni.SolarSystem.Tests{
    /// <summary>content.json の登録、境界 read、cache 再利用、欠落と破損、準備中の取消を公開 IByteSource 経由で確かめる。</summary>
    public sealed class SolarContentSourceTests{
        private string m_Root;
        private string m_Manifest;
        private string m_First;
        private string m_Second;

        [SetUp] public void SetUp(){
            m_Root=Path.Combine(Path.GetTempPath(),"omni-solar-content-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(m_Root,"chunks"));
            m_Manifest=Path.Combine(m_Root,"content.json");
            m_First=Path.Combine(m_Root,"chunks","first.bin");
            m_Second=Path.Combine(m_Root,"chunks","second.bin");
            File.WriteAllBytes(m_First,Encoding.ASCII.GetBytes("abcd"));
            File.WriteAllBytes(m_Second,Encoding.ASCII.GetBytes("efgh"));
            WriteManifest("Moon/moon-height-f0.otp",false);
        }

        [TearDown] public void TearDown(){if(Directory.Exists(m_Root)){Directory.Delete(m_Root,true);}}

        private static string Hash(byte[] data){using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(data)).Replace("-",string.Empty).ToLowerInvariant();}}
        private void WriteManifest(string path,bool corruptHash){
            string first=Hash(Encoding.ASCII.GetBytes("abcd"));
            string second=corruptHash?new string('0',64):Hash(Encoding.ASCII.GetBytes("efgh"));
            string json="{\"version\":1,\"chunkBytes\":4,\"chunks\":["+
                "{\"path\":\"chunks/first.bin\",\"bytes\":4,\"sha256\":\""+first+"\"},"+
                "{\"path\":\"chunks/second.bin\",\"bytes\":4,\"sha256\":\""+second+"\"}],"+
                "\"files\":[{\"path\":\""+path+"\",\"bytes\":8,\"chunks\":[0,1]}]}";
            File.WriteAllText(m_Manifest,json);
        }

        private static void Complete(IByteRequest request){
            var timer=Stopwatch.StartNew();
            while(!request.IsDone&&timer.ElapsedMilliseconds<5000){Thread.Sleep(1);}
            Assert.That(request.IsDone,Is.True,"manifest/chunk request did not settle");
        }

        [Test] public void RegistersManifestAndReadsAcrossChunkBoundaryFromCache(){
            using(var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"})){
                var pool=new ArrayBufferPool(0);
                IByteRequest first=source.Begin(new ByteLocation(0,2,4),pool);
                Assert.That(first.IsDone,Is.False,"初回 poll は manifest のファイル読込を開始するだけ");
                Complete(first);Assert.That(first.IsSuccess,Is.True,first.Error);
                PooledBuffer bytes=first.TakeResult();
                Assert.That(Encoding.ASCII.GetString(bytes.ReadOnlyMemory.ToArray()),Is.EqualTo("cdef"));bytes.Release();
                File.Delete(m_First);File.Delete(m_Second);
                IByteRequest reused=source.Begin(new ByteLocation(0,2,4),pool);
                Complete(reused);Assert.That(reused.IsSuccess,Is.True,reused.Error);
                bytes=reused.TakeResult();
                Assert.That(Encoding.ASCII.GetString(bytes.ReadOnlyMemory.ToArray()),Is.EqualTo("cdef"));bytes.Release();
            }
        }

        [Test] public void MissingLogicalPackFailsInsteadOfUsingAnotherFile(){
            WriteManifest("Mars/mars-height-f0.otp",false);
            using(var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"})){
                IByteRequest request=source.Begin(new ByteLocation(0,0,1),new ArrayBufferPool(0));
                Complete(request);Assert.That(request.IsSuccess,Is.False);
                StringAssert.Contains("Missing pack",request.Error);
                request.Cancel();
            }
        }

        [Test] public void CorruptChunkHashNeverReturnsBytes(){
            WriteManifest("Moon/moon-height-f0.otp",true);
            using(var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"})){
                IByteRequest request=source.Begin(new ByteLocation(0,2,4),new ArrayBufferPool(0));
                Complete(request);Assert.That(request.IsSuccess,Is.False);
                StringAssert.Contains("SHA256 mismatch",request.Error);
                request.Cancel();
            }
        }

        [Test] public void CancelAndDisposeBeforeFirstPollSettleThePendingRequest(){
            var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"});
            IByteRequest canceled=source.Begin(new ByteLocation(0,0,1),new ArrayBufferPool(0));
            canceled.Cancel();Assert.That(canceled.IsDone,Is.True);Assert.That(canceled.IsSuccess,Is.False);
            IByteRequest disposed=source.Begin(new ByteLocation(0,0,1),new ArrayBufferPool(0));
            source.Dispose();Assert.That(disposed.IsDone,Is.True);Assert.That(disposed.IsSuccess,Is.False);
        }

        [TestCase("../escape.bin")]
        [TestCase("chunks/\t../escape.bin")]
        [TestCase("chunks/.. /escape.bin")]
        [TestCase("chunks/end./escape.bin")]
        public void RejectsPathsThatUriOrWindowsCouldNormalize(string path){
            Assert.Throws<ArgumentException>(()=>new SolarContentSource(m_Manifest,new[]{path}));
        }

        // 呼出元の JIT に request の局所参照を残さず、公開要求の managed lifetime を検査する。
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference FailedRequest(SolarContentSource source){
            IByteRequest request=source.Begin(new ByteLocation(0,2,4),new ArrayBufferPool(0));
            Complete(request);Assert.That(request.IsSuccess,Is.False);
            return new WeakReference(request);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TerminalFailureDoesNotRetainAbandonedRequest(bool corruptChunk){
            WriteManifest(corruptChunk?"Moon/moon-height-f0.otp":"Mars/mars-height-f0.otp",corruptChunk);
            using(var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"})){
                WeakReference request=FailedRequest(source);
                GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                Assert.That(request.IsAlive,Is.False,"失敗後に consumer が捨てた要求を source が保持している");
                GC.KeepAlive(source);
            }
        }

        [Test] public void ReturnedBytesRemainOwnedByCallerAfterSourceDisposal(){
            PooledBuffer bytes=null;
            try{
                using(var source=new SolarContentSource(m_Manifest,new[]{"Moon/moon-height-f0.otp"})){
                    IByteRequest request=source.Begin(new ByteLocation(0,2,4),new ArrayBufferPool(0));
                    Complete(request);Assert.That(request.IsSuccess,Is.True,request.Error);
                    bytes=request.TakeResult();
                    source.Dispose();request.Cancel();
                    Assert.That(bytes.ReferenceCount,Is.EqualTo(1));
                    Assert.That(Encoding.ASCII.GetString(bytes.ReadOnlyMemory.ToArray()),Is.EqualTo("cdef"));
                }
            }finally{bytes?.Release();}
        }
    }
}
