using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Streaming;

namespace Omni.Streaming.Tests{
    public sealed class FileStoreTests{
        private string directory;

        [SetUp]
        public void SetUp(){this.directory=Path.Combine(Path.GetTempPath(),"omni-streaming-tests-"+Guid.NewGuid().ToString("N"));}

        [TearDown]
        public void TearDown(){if(Directory.Exists(this.directory)){Directory.Delete(this.directory,true);}}

        private static PooledBuffer Make(BufferPool pool,byte[] data){
            PooledBuffer buffer=pool.Rent(data.Length);
            data.CopyTo(buffer.Memory);
            return buffer;
        }

        [Test]
        public void ContentSurvivesRestartAndIsReadBackExactly(){
            var pool=new ArrayBufferPool();
            byte[] data=Enumerable.Range(0,1000).Select(i=>(byte)(i*7)).ToArray();
            ContentId id=ContentId.Compute(data);
            var store=new FileStore(this.directory,1<<20,pool);
            PooledBuffer put=Make(pool,data);
            store.Put(id,put);put.Release();
            Assert.IsTrue(store.Contains(id));
            var again=new FileStore(this.directory,1<<20,pool);
            Assert.AreEqual(1,again.Count);
            Assert.AreEqual(1000,again.UsedBytes);
            Assert.IsTrue(again.TryGet(id,out PooledBuffer got));
            CollectionAssert.AreEqual(data,got.Memory.ToArray());
            got.Release();
            Assert.IsTrue(again.RequiresVerification);
        }

        [Test]
        public void ClearRemovesEveryFileAndResetsTheCounts(){
            var pool=new ArrayBufferPool();
            int changes=0;
            var store=new FileStore(this.directory,1<<20,pool,()=>changes++);
            var ids=new ContentId[3];
            for(int i=0;i<3;i++){
                byte[] data=Enumerable.Range(0,100+i).Select(n=>(byte)(n+i)).ToArray();
                ids[i]=ContentId.Compute(data);
                PooledBuffer put=Make(pool,data);store.Put(ids[i],put);put.Release();
            }
            int before=changes;
            Assert.AreEqual(3,store.Clear());
            Assert.AreEqual(0,store.Count);Assert.AreEqual(0,store.UsedBytes);
            Assert.IsFalse(store.Contains(ids[0]));
            Assert.AreEqual(0,Directory.GetFiles(this.directory,"*",SearchOption.AllDirectories).Length,"the files are gone from the disk");
            Assert.AreEqual(before+1,changes,"one change notification for the whole clear");
            Assert.AreEqual(0,store.Clear(),"clearing an empty store does nothing");
            Assert.AreEqual(0,new FileStore(this.directory,1<<20,pool).Count,"a restart finds nothing");
        }

        [Test]
        public void OldestFilesAreEvictedWhenOverBudget(){
            var pool=new ArrayBufferPool();
            var store=new FileStore(this.directory,2500,pool);
            var ids=new ContentId[5];
            for(int i=0;i<5;i++){
                byte[] data=Enumerable.Repeat((byte)i,1000).ToArray();
                ids[i]=ContentId.Compute(data);
                PooledBuffer b=Make(pool,data);store.Put(ids[i],b);b.Release();
                if(i==1){Assert.IsTrue(store.TryGet(ids[0],out PooledBuffer touched));touched.Release();}
            }
            Assert.LessOrEqual(store.UsedBytes,2500);
            Assert.IsTrue(store.Contains(ids[4]));
            Assert.IsTrue(store.Contains(ids[3]));
            Assert.IsFalse(store.Contains(ids[2]));
            Assert.IsFalse(store.Contains(ids[1]));
            Assert.Greater(store.Evictions,0);
            Assert.AreEqual(store.Count,Directory.GetFiles(this.directory,"*.bin",SearchOption.AllDirectories).Length);
        }

        [Test]
        public void TruncatedFilesAreDroppedNotReturned(){
            var pool=new ArrayBufferPool();
            var store=new FileStore(this.directory,1<<20,pool);
            byte[] data=new byte[500];new Random(1).NextBytes(data);
            ContentId id=ContentId.Compute(data);
            PooledBuffer b=Make(pool,data);store.Put(id,b);b.Release();
            string file=Directory.GetFiles(this.directory,"*.bin",SearchOption.AllDirectories).Single();
            File.WriteAllBytes(file,data.Take(100).ToArray());
            Assert.IsFalse(store.TryGet(id,out _));
            Assert.IsFalse(store.Contains(id));
            Assert.AreEqual(0,store.UsedBytes);
        }

        [Test]
        public void LeftoverTemporaryFilesAreCleanedAtStartup(){
            Directory.CreateDirectory(Path.Combine(this.directory,"ab"));
            string temp=Path.Combine(this.directory,"ab",new string('a',32)+".bin.tmp");
            File.WriteAllBytes(temp,new byte[10]);
            var store=new FileStore(this.directory,1<<20,new ArrayBufferPool());
            Assert.IsFalse(File.Exists(temp));
            Assert.AreEqual(0,store.Count);
        }

        [Test]
        public void ChangeNotificationFiresOnWritesAndRemovals(){
            var pool=new ArrayBufferPool();
            int calls=0;
            var store=new FileStore(this.directory,1<<20,pool,()=>calls++);
            byte[] data={1,2,3};ContentId id=ContentId.Compute(data);
            PooledBuffer b=Make(pool,data);store.Put(id,b);store.Put(id,b);b.Release();
            Assert.AreEqual(1,calls,"a repeated put changes nothing");
            store.Remove(id);
            Assert.AreEqual(2,calls);
        }

        private StreamingHost HostWith(TestWorld world,FileStore store){
            var config=new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Store=store,Clock=world.Clock};
            config.Decoders.Add(world.Decoder);
            return new StreamingHost(config);
        }

        private static void Run(TestWorld world,StreamingHost host,int ticks){
            for(int i=0;i<ticks;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
        }

        [Test]
        public void HostRefetchesWhenTheDiskFileIsCorrupted(){
            var world=new TestWorld(1,100);
            StreamingHost host=this.HostWith(world,new FileStore(this.directory,1<<20,new ArrayBufferPool()));
            Wanting.Set(host.CreateInterest(),world.Keys);
            Run(world,host,10);
            Assert.AreEqual(PayloadState.Resident,host.GetState(world.Keys[0]));
            Assert.AreEqual(1,world.Source.Log.Count);

            // 新しいセッション: ディスクのファイルを、長さはそのままに壊す。
            string file=Directory.GetFiles(this.directory,"*.bin",SearchOption.AllDirectories).Single();
            byte[] bytes=File.ReadAllBytes(file);bytes[10]^=0xFF;File.WriteAllBytes(file,bytes);
            var world2=new TestWorld(1,100);
            StreamingHost host2=this.HostWith(world2,new FileStore(this.directory,1<<20,new ArrayBufferPool()));
            Wanting.Set(host2.CreateInterest(),world2.Keys);
            Run(world2,host2,10);
            Assert.AreEqual(PayloadState.Resident,host2.GetState(world2.Keys[0]));
            Assert.AreEqual(1,world2.Source.Log.Count,"corrupt file was not used; fetched again");
            Assert.AreEqual(1,host2.GetStats().IntegrityFailures);
            host2.TryAcquire(world2.Keys[0],out PayloadLease lease);
            using(lease){CollectionAssert.AreEqual(world2.Contents[0],((TestPayload)lease.Payload).Bytes);}

            // 3 回目のセッション: ディスクの中身が正しく置き換わっているので、通信なしで使える。
            var world3=new TestWorld(1,100);
            StreamingHost host3=this.HostWith(world3,new FileStore(this.directory,1<<20,new ArrayBufferPool()));
            Wanting.Set(host3.CreateInterest(),world3.Keys);
            Run(world3,host3,5);
            Assert.AreEqual(PayloadState.Resident,host3.GetState(world3.Keys[0]));
            Assert.AreEqual(0,world3.Source.Log.Count);
        }

        [Test]
        public void FailedReadGivesTheRentedBufferBack(){
            Assume.That(Environment.OSVersion.Platform==PlatformID.Win32NT,"the byte-range lock that makes the read fail is Windows-only");
            var pool=new ArrayBufferPool();
            var store=new FileStore(this.directory,1<<20,pool);
            byte[] data=new byte[500];new Random(2).NextBytes(data);
            ContentId id=ContentId.Compute(data);
            PooledBuffer put=Make(pool,data);store.Put(id,put);put.Release();
            string file=Directory.GetFiles(this.directory,"*.bin",SearchOption.AllDirectories).Single();
            using(var locker=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                locker.Lock(0,locker.Length);
                Assert.IsFalse(store.TryGet(id,out _),"the locked range cannot be read, so the get fails");
            }
            Assert.AreEqual(ArrayBufferPool.SizeClass(data.Length),pool.RetainedBytes,"the rented buffer went back to the pool");
        }
    }

    public sealed class FileByteSourceTests{
        [Test]
        public void ReadsRangesAndRejectsOutOfRange(){
            string path=Path.Combine(Path.GetTempPath(),"omni-file-source-"+Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(path,Enumerable.Range(0,100).Select(i=>(byte)i).ToArray());
            try{
                var source=new FileByteSource();
                int container=source.Add(path);
                var pool=new ArrayBufferPool();
                IByteRequest ok=source.Begin(new ByteLocation(container,10,5),pool);
                Assert.IsTrue(ok.IsDone&&ok.IsSuccess);
                PooledBuffer buffer=ok.TakeResult();
                CollectionAssert.AreEqual(new byte[]{10,11,12,13,14},buffer.Memory.ToArray());
                buffer.Release();
                Assert.IsFalse(source.Begin(new ByteLocation(container,98,5),pool).IsSuccess);
                Assert.IsFalse(source.Begin(new ByteLocation(7,0,1),pool).IsSuccess);
                Assert.IsFalse(new FileByteSource().Begin(new ByteLocation(0,0,1),pool).IsSuccess);
                int missing=source.Add(path+".none");
                IByteRequest gone=source.Begin(new ByteLocation(missing,0,1),pool);
                Assert.IsFalse(gone.IsSuccess);
                Assert.IsNotNull(gone.Error);
            }finally{File.Delete(path);}
        }

        [Test]
        public void FailedReadGivesTheRentedBufferBack(){
            Assume.That(Environment.OSVersion.Platform==PlatformID.Win32NT,"the byte-range lock that makes the read fail is Windows-only");
            string path=Path.Combine(Path.GetTempPath(),"omni-file-source-lock-"+Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(path,new byte[500]);
            try{
                var source=new FileByteSource();
                int container=source.Add(path);
                var pool=new ArrayBufferPool();
                using(var locker=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                    locker.Lock(0,locker.Length);
                    Assert.IsFalse(source.Begin(new ByteLocation(container,0,500),pool).IsSuccess,"the locked range cannot be read");
                }
                Assert.AreEqual(ArrayBufferPool.SizeClass(500),pool.RetainedBytes,"the rented buffer went back to the pool");
            }finally{File.Delete(path);}
        }
    }
}
