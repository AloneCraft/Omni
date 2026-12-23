using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace Omni.Logical
{
    /// <summary>Domain Reloadを無効にした実Play往復で、階層通知の到達と重複を確認します。</summary>
    public sealed class LogicalHierarchyLifetimeTests
    {
        private readonly List<Object> m_OwnedObjects = new List<Object>();
        private bool m_SettingsCaptured;
        private bool m_PreviousOptionsEnabled;
        private EnterPlayModeOptions m_PreviousOptions;
        private SceneAsset m_PreviousStartScene;
        private RadialSceneBatchBackendMode m_PreviousBackendMode;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            // UTFが通常Sceneを退避し、untitled bootstrapへ切り替えた後だけ実行します。
            // fixture自身は通常Sceneを閉じたり保存したりしません。
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(SceneManager.GetActiveScene().path, Is.Empty,
                "UTFのuntitled bootstrap以外からPlayを開始してはいけません。");

            m_PreviousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            m_PreviousOptions = EditorSettings.enterPlayModeOptions;
            m_PreviousStartScene = EditorSceneManager.playModeStartScene;
            m_PreviousBackendMode = RadialBatchRendererRegistry.Mode;
            m_SettingsCaptured = true;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // 一時Materialを製品BRG manifestへ渡さず、Globalの通常Renderer通知だけを検証します。
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            EditorSceneManager.playModeStartScene = null;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            AssertOwnedEmptyEntryScene();
        }

        /// <summary>実Playを2往復し、各同期変更で通知・世代・一覧・vetoが一度だけ更新されることを確認します。</summary>
        [UnityTest]
        public IEnumerator DomainReloadDisabled_TwoPlayRoundTrips_PreserveHierarchyInvalidation()
        {
            for (int round = 1; round <= 2; round++)
            {
                AssertOwnedEmptyEntryScene();
                // falseは「Domain Reloadを期待しない」の指定で、設定変更ではありません。
                // UTFはnested IEnumerator内のEnter/Exitを許可しないため本体で直接yieldします。
                yield return new EnterPlayMode(expectDomainReload: false);
                Assert.That(Application.isPlaying, Is.True);
                Assert.That(RadialBatchRendererRegistry.Mode,
                    Is.EqualTo(RadialSceneBatchBackendMode.Legacy));
                Assert.That(EditorSettings.enterPlayModeOptionsEnabled, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptions,
                    Is.EqualTo(EnterPlayModeOptions.DisableDomainReload));
                Assert.That(SceneManager.GetActiveScene().path, Is.Empty);

                VerifyHierarchyMutations(round);
                RequestOwnedObjectDestruction();
                // Destroyの正規の完了境界だけを待ち、通知検証の途中ではyieldしません。
                yield return null;
                Assert.That(m_OwnedObjects.TrueForAll(item => item == null), Is.True,
                    "試験所有物を残したままEdit Modeへ戻してはいけません。");
                m_OwnedObjects.Clear();

                yield return new ExitPlayMode();
                Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
                AssertOwnedEmptyEntryScene();
                TestContext.WriteLine($"Domain Reload disabled round trip {round}: completed.");
            }
        }

        [UnityTest]
        public IEnumerator PlayChanges_PhysicsAnimationAndExplicitCapture()
        {
            yield return new EnterPlayMode(expectDomainReload: false);
            var go = new GameObject("Explicit import");
            m_OwnedObjects.Add(go);
            var logical = Transform.AddTo(go);
            logical.SyncUnityTransform();
            var start = logical.LocalPosition;
            go.transform.Translate(UnityEngine.Vector3.right);
            yield return null;
            Assert.That(logical.LocalPosition, Is.EqualTo(start));
            Assert.That(go.transform.localPosition.x, Is.EqualTo(1f));
            Assert.That(logical.CaptureFromTransform(go.transform), Is.True);
            Assert.That(logical.LocalPosition, Is.Not.EqualTo(start));
            var imported = logical.LocalPosition;
            go.transform.localPosition = UnityEngine.Vector3.zero;
            logical.SyncUnityTransform();

            // 独立した物理シーンで、通常の物理ループを進めず複数ステップを観測する。
            var scene = SceneManager.CreateScene("Dirty physics", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var bodyObject = new GameObject("Native body");
            m_OwnedObjects.Add(bodyObject);
            SceneManager.MoveGameObjectToScene(bodyObject, scene);
            var body = bodyObject.AddComponent<Rigidbody>();
            var follower = new GameObject("Static follower") { isStatic = true };
            SceneManager.MoveGameObjectToScene(follower, scene);
            follower.transform.SetParent(body.transform, false);
            follower.transform.localPosition = UnityEngine.Vector3.forward;
            var followerStart = follower.transform.position;
            body.useGravity = false;
            body.linearVelocity = UnityEngine.Vector3.right;
            body.angularVelocity = UnityEngine.Vector3.up;
            body.AddForce(UnityEngine.Vector3.right, ForceMode.VelocityChange);
            Assert.That(body.position.x, Is.Zero);
            var physics = scene.GetPhysicsScene();
            physics.Simulate(0.02f);
            float first = body.position.x;
            Assert.That(first, Is.GreaterThan(0f));
            physics.Simulate(0.02f);
            Assert.That(body.position.x, Is.GreaterThan(first));
            Assert.That(body.transform.position.x, Is.EqualTo(body.position.x).Within(1e-5f));
            Assert.That(body.transform.rotation.y, Is.Not.EqualTo(0f));
            TestContext.WriteLine($"Physics first={first} second={body.position.x} visible={body.transform.position.x}");
            Assert.That(follower.transform.position.x, Is.GreaterThan(followerStart.x));
            Assert.That(follower.transform.localPosition, Is.EqualTo(UnityEngine.Vector3.forward));
            body.interpolation = RigidbodyInterpolation.Interpolate;
            physics.ResetInterpolationPoses();
            physics.Simulate(0.02f);
            physics.Simulate(0.02f);
            float simulated = body.position.x;
            float beforeInterpolation = body.transform.position.x;
            physics.InterpolateBodies();
            Assert.That(body.position.x, Is.EqualTo(simulated));
            Assert.That(float.IsFinite(follower.transform.position.x), Is.True);
            TestContext.WriteLine($"Interpolated simulated={simulated} before={beforeInterpolation} after={body.transform.position.x}");
            body.interpolation = RigidbodyInterpolation.None;
            body.position = UnityEngine.Vector3.forward * 7;
            Assert.That(body.position.z, Is.EqualTo(7f));
            yield return SceneManager.UnloadSceneAsync(scene);

            var clip = new AnimationClip { legacy = true };
            m_OwnedObjects.Add(clip);
            clip.SetCurve("", typeof(UnityEngine.Transform), "localPosition.x", AnimationCurve.Linear(0, 1, 1, 5));
            clip.SampleAnimation(go, 0.5f);
            yield return null;
            Assert.That(go.transform.localPosition.x, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(logical.LocalPosition, Is.EqualTo(imported));
            go.transform.localPosition = UnityEngine.Vector3.right;
            VerifyAnimatorWrites();
            RequestOwnedObjectDestruction();
            yield return null;
            m_OwnedObjects.Clear();
            yield return new ExitPlayMode();
        }

        private void VerifyAnimatorWrites()
        {
            var root = new GameObject("Animator parent");
            m_OwnedObjects.Add(root);
            var child = new GameObject("Tracked");
            child.transform.SetParent(root.transform, false);
            var logical = Transform.AddTo(child);
            var raw = logical.LocalPosition;
            var clip = new AnimationClip();
            m_OwnedObjects.Add(clip);
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Tracked", typeof(UnityEngine.Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0, 0, 1, 4));
            var animator = root.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var graph = PlayableGraph.Create("Observe Animator writes");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var playable = AnimationClipPlayable.Create(graph, clip);
                AnimationPlayableOutput.Create(graph, "Tracked output", animator).SetSourcePlayable(playable);
                graph.Play();
                playable.SetTime(0.5);
                graph.Evaluate(0f);
                Assert.That(child.transform.localPosition.x, Is.EqualTo(2f).Within(1e-5f));
                Assert.That(logical.LocalPosition, Is.EqualTo(raw));
                TestContext.WriteLine($"Animator localX={child.transform.localPosition.x} logical={logical.LocalPosition}");
            }
            finally
            {
                graph.Destroy();
                child.transform.localPosition = UnityEngine.Vector3.zero;
            }
        }

        /// <summary>
        /// Animatorの自動再生、Root Motion、Rigidbodyの自動補間が動かすのはUnityの姿勢だけで、
        /// 論理姿勢は明示して取り込むまで変わらないことを確かめます。
        /// </summary>
        [UnityTest]
        public IEnumerator PlayChanges_AutomaticAnimatorRootMotionAndInterpolation()
        {
            yield return new EnterPlayMode(expectDomainReload: false);
            float previousCapture = Time.captureDeltaTime;
            try
            {
                // 固定更新（20 ms）より短い間隔で進め、補間の途中の姿勢が見えるようにします。
                Time.captureDeltaTime = 0.008f;
                var animated = CreateAnimated("Auto Animator", "Tracked", false, out var animator);
                var child = new GameObject("Tracked").transform;
                child.SetParent(animated.transform, false);
                var logical = Transform.AddTo(child.gameObject);
                animator.Rebind();
                var raw = logical.LocalPosition;
                var moving = CreateAnimated("Root Motion", string.Empty, true, out var moved);
                var body = new GameObject("Interpolated").AddComponent<Rigidbody>();
                m_OwnedObjects.Add(body.gameObject);
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.linearVelocity = UnityEngine.Vector3.right * 10f;

                int childFrames = 0, rootFrames = 0, bodyFrames = 0, between = 0;
                float childX = child.localPosition.x, rootX = moving.transform.position.x, bodyX = body.transform.position.x;
                for (int frame = 0; frame < 60; frame++)
                {
                    yield return null;
                    if (child.localPosition.x != childX) childFrames++;
                    if (moving.transform.position.x != rootX) rootFrames++;
                    if (body.transform.position.x != bodyX) bodyFrames++;
                    if (body.transform.position.x != body.position.x) between++;
                    childX = child.localPosition.x;
                    rootX = moving.transform.position.x;
                    bodyX = body.transform.position.x;
                    Assert.That(logical.LocalPosition, Is.EqualTo(raw), $"frame {frame}");
                }
                TestContext.WriteLine($"H2_AUTO child={childFrames}/{childX} root={rootFrames}/{rootX} rootMotion={moved.hasRootMotion} " +
                    $"body={bodyFrames}/{bodyX} physics={body.position.x} between={between}");
                Assert.That(childFrames, Is.GreaterThan(30));
                Assert.That(rootFrames, Is.GreaterThan(30));
                Assert.That(bodyFrames, Is.GreaterThan(30));
                Assert.That(between, Is.GreaterThan(10));

                animator.enabled = false;
                logical.CaptureFromTransform(child);
                Assert.That(logical.LocalPosition, Is.Not.EqualTo(raw));
            }
            finally { Time.captureDeltaTime = previousCapture; }
            RequestOwnedObjectDestruction();
            yield return null;
            m_OwnedObjects.Clear();
            yield return new ExitPlayMode();
        }

        private GameObject CreateAnimated(string name, string path, bool rootMotion, out Animator animator)
        {
            var target = new GameObject(name);
            m_OwnedObjects.Add(target);
            var clip = new AnimationClip();
            m_OwnedObjects.Add(clip);
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve(path, typeof(UnityEngine.Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0, 0, 10, 40));
            var controller = new UnityEditor.Animations.AnimatorController();
            m_OwnedObjects.Add(controller);
            controller.AddLayer("Base");
            controller.AddMotion(clip);
            animator = target.AddComponent<Animator>();
            animator.applyRootMotion = rootMotion;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.runtimeAnimatorController = controller;
            return target;
        }

        /// <summary>親子合成とカメラ相対位置の発行フレーム別GPU時間を計測します。</summary>
        [UnityTest, Explicit("GPU常駐姿勢の計測専用"), Timeout(900000)]
        public IEnumerator MeasureWorldCache()
        {
            yield return new EnterPlayMode(expectDomainReload: false);
            Assert.That(SystemInfo.supportsGpuRecorder, Is.True);
            // バッチ実行でも描画フレームを確定させる。空の描画は全マーカーの外に置く。
            var host = new GameObject("World cache frame boundary");
            m_OwnedObjects.Add(host);
            var boundary = host.AddComponent<Camera>();
            boundary.enabled = false;
            boundary.cullingMask = 0;
            boundary.clearFlags = CameraClearFlags.SolidColor;
            var target = new RenderTexture(64,64,24);
            m_OwnedObjects.Add(target);
            boundary.targetTexture = target;
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            string[] names = { "ComposeHierarchy", "StoreWorld", "RelativeFromWorld" };
            int[] kernels = Array.ConvertAll(names, shader.FindKernel);
            const int samples = 48, window = 12, rounds = 3;
            var markers = new UnityEngine.Profiling.CustomSampler[names.Length * samples * rounds];
            var sentinel = UnityEngine.Profiling.CustomSampler.Create("Omni.WorldCache.Boundary",true);
            var warmup = sentinel.GetRecorder();
            var recorders = new UnityEngine.Profiling.Recorder[markers.Length];
            var issued = new int[samples];
            var elapsed = new long[markers.Length];
            var blocks = new int[markers.Length];
            var ages = new int[markers.Length];
            var issueTicks = new long[markers.Length];
            var alloc = new long[markers.Length];
            var args = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(args, "-brgDirtyCount");
            bool fence = Array.IndexOf(args,"-cacheWait")>=0;
            bool withEye=Array.IndexOf(args,"-eyeTiming")>=0;
            bool identity=Array.IndexOf(args,"-eyeIdentity")>=0;
            bool paired=Array.IndexOf(args,"-eyePair")>=0;
            Assert.That(!(identity && paired) && (!(identity || paired) || withEye),Is.True);
            int layoutIndex=Array.IndexOf(args,"-eyeLayout");
            string layout=layoutIndex<0 ? null : args[layoutIndex+1];
            bool sparse=layout!=null;
            if (sparse)
            {
                Assert.That(paired,Is.True);
                CollectionAssert.Contains(new[]{"diagonal","dense","mixed","grouped"},layout);
                TestContext.WriteLine($"WorldLayout {layout}");
            }
            var labels=sparse ? new[]{"RelativeAndEye","RelativeAndSparse","RelativeFromWorld"} :
                paired ? new[]{"RelativeAndEye","RelativeAndIdentity","RelativeFromWorld"} :
                identity ? new[]{"EyeIdentity","RelativeAndIdentity","RelativeFromWorld"} :
                withEye ? new[]{"EyeFromRelative","RelativeAndEye","RelativeFromWorld"} : names;
            int eyeKernel=withEye ? shader.FindKernel(identity ? "EyeIdentity" : "EyeFromRelative") : -1;
            int otherKernel=paired ? shader.FindKernel(sparse ? "EyeSparse" : "EyeIdentity") : -1;
            var word = new uint[1];
            var waits = new long[samples];
            int count = option < 0 ? 1000 : int.Parse(args[option+1]);
            Assert.That(count, Is.InRange(95,100000));
            // 親は1個。Q95.96 の単位基底、X は 2^64。子はそれぞれ異なる位置を持つ。
            var parent = new uint[84];
            parent[5] = 1;
            for (int j=0;j<3;j++) parent[18+24*j+3]=1;
            var local = new uint[count*72];
            Scalar Number(double v)
            {
                if (!Scalar.TryFromDouble(v,out var s)) throw new ArgumentOutOfRangeException();
                return s;
            }
            // 右下が4だと余因子にゼロが1つ生じる。実際に使う逆基底で検査する。
            bool eight=Array.IndexOf(args,"-eyeEight")>=0;
            var diagonal=new Matrix3x3(Number(-3),Scalar.Zero,Scalar.Zero,Scalar.Zero,Number(5),Scalar.Zero,
                Scalar.Zero,Scalar.Zero,Number(0.25));
            var dense=new Matrix3x3(Number(-3),Number(1),Number(2),Number(2),Number(5),Number(-1),
                Number(1),Number(2),Number(eight ? 4 : 5));
            var basisA=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(sparse ? diagonal : Matrix3x3.Identity);
            var basisB=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(dense);
            if (sparse)
            {
                int Nonzero(Matrix3x3 m)=>Array.FindAll(new[]{m.M00,m.M01,m.M02,m.M10,m.M11,m.M12,
                    m.M20,m.M21,m.M22},x=>!x.IsZero).Length;
                Assert.That(basisA.Valid && basisB.Valid,Is.True);
                Assert.That(Nonzero(basisA.Inverse),Is.EqualTo(3));
                Assert.That(Nonzero(basisB.Inverse),Is.EqualTo(eight ? 8 : 9));
                TestContext.WriteLine($"WorldCoefficients {Nonzero(basisA.Inverse)} {Nonzero(basisB.Inverse)}");
            }
            bool Dense(int i)=>layout=="dense" || (layout=="mixed" && (i&1)==1) || (layout=="grouped" && i>=count/2);
            void Pack(uint[] a,int p,Matrix3x3 m)
            {
                void Put(int offset,Scalar s)
                {
                    var raw=s.Raw;
                    int t=p+offset;
                    a[t]=unchecked((uint)raw.Limb0); a[t+1]=(uint)(raw.Limb0>>32);
                    a[t+2]=unchecked((uint)raw.Limb1); a[t+3]=(uint)(raw.Limb1>>32);
                    a[t+4]=unchecked((uint)raw.Limb2); a[t+5]=(uint)(raw.Limb2>>32);
                }
                Put(0,m.M00); Put(6,m.M01); Put(12,m.M02);
                Put(18,m.M10); Put(24,m.M11); Put(30,m.M12);
                Put(36,m.M20); Put(42,m.M21); Put(48,m.M22);
            }
            for (int i=0;i<count;i++)
            {
                local[i*72+3]=(uint)i;
                local[i*72+6+2]=(uint)(i*1234567L & uint.MaxValue);
                local[i*72+12+3]=50000;
                // 子の入力は列優先、準備済みの逆基底は行優先。
                var m=Dense(i) ? basisB.Basis : basisA.Basis;
                Pack(local,i*72+18,new Matrix3x3(m.M00,m.M10,m.M20,m.M01,m.M11,m.M21,m.M02,m.M12,m.M22));
            }
            var camera = new uint[18];
            camera[5]=1;
            using (var owners=new ComputeBuffer(84,4))
            using (var children=new ComputeBuffer(count*72,4))
            using (var ids=new ComputeBuffer(count,4))
            using (var view=new ComputeBuffer(18,4))
            using (var world=new ComputeBuffer(count*84,4))
            using (var direct=new ComputeBuffer(count*84,4))
            using (var positions=new ComputeBuffer(count*21,4))
            using (var matrices=withEye && !identity ? new ComputeBuffer(count*58,4) : null)
            using (var eye=withEye ? new ComputeBuffer(count*8,4) : null)
            using (var other=paired ? new ComputeBuffer(count*8,4) : null)
            using (var command=new UnityEngine.Rendering.CommandBuffer())
            try
            {
                owners.SetData(parent);
                children.SetData(local);
                ids.SetData(new uint[count]);
                view.SetData(camera);
                shader.SetInt("Count",count);
                shader.SetInt("FirstChild",0);
                shader.SetInt("ChildStride",1);
                shader.SetInt("CameraIndex",0);
                for (int m=0;m<names.Length;m++)
                {
                    int k=kernels[m];
                    shader.SetBuffer(k,"Parents",m==2 ? world : owners);
                    if (m!=1) shader.SetBuffer(k,"Cameras",view);
                    if (m!=2)
                    {
                        shader.SetBuffer(k,"Positions",children);
                        shader.SetBuffer(k,"CellIds",ids);
                    }
                    shader.SetBuffer(k,"Differences",m==0 ? direct : m==1 ? world : positions);
                }
                shader.Dispatch(kernels[1],(count*12+63)/64,1,1);
                if (matrices!=null)
                {
                    var data=new uint[count*58];
                    for (int i=0;i<count;i++)
                    {
                        int p=i*58;
                        var prepared=Dense(i) ? basisB : basisA;
                        Pack(data,p,prepared.Inverse);
                        data[p+54]=unchecked((uint)prepared.K0);
                        data[p+55]=unchecked((uint)prepared.K1);
                        data[p+56]=unchecked((uint)prepared.K2);
                        data[p+57]=prepared.Valid ? 1u : 0u;
                    }
                    matrices.SetData(data);
                    shader.SetBuffer(eyeKernel,"Parents",matrices);
                    if (sparse) shader.SetBuffer(otherKernel,"Parents",matrices);
                }
                if (withEye)
                {
                    shader.SetBuffer(eyeKernel,"Positions",positions);
                    shader.SetBuffer(eyeKernel,"Differences",eye);
                }
                if (paired)
                {
                    shader.SetBuffer(otherKernel,"Positions",positions);
                    shader.SetBuffer(otherKernel,"Differences",other);
                }
                for (int j=0;j<markers.Length;j++)
                {
                    markers[j]=UnityEngine.Profiling.CustomSampler.Create("Omni.WorldCache."+j,true);
                    recorders[j]=markers[j].GetRecorder();
                    Assert.That(recorders[j].isValid,Is.True);
                    recorders[j].enabled=true;
                }
                TestContext.WriteLine($"WorldTiming count={count} hz={System.Diagnostics.Stopwatch.Frequency} samples={samples} rounds={rounds}");
                int last=Time.frameCount;
                // GPU の計時が開始する前はブロックが1件でも時刻が0になる。
                // 連続した正の観測が得られるまで本計測を始めない。
                warmup.enabled=true;
                int ready=0, attempts=0;
                // 起動直後の一時的な正値の後も、発行147フレーム目までは時刻0を観測した。
                // 3巡分のフレーム数だけ相対位置カーネルを予熱してから記録する。
                int preflight=rounds*(samples+2*window);
                while ((attempts<preflight || ready<window) && attempts<2*preflight)
                {
                    while (Time.frameCount==last) yield return null;
                    last=Time.frameCount;
                    ready=warmup.gpuSampleBlockCount==1 && warmup.gpuElapsedNanoseconds>0 ? ready+1 : 0;
                    command.Clear();
                    command.BeginSample(sentinel);
                    command.DispatchCompute(shader,kernels[2],(count*3+63)/64,1,1);
                    command.EndSample(sentinel);
                    Graphics.ExecuteCommandBuffer(command);
                    if (fence) positions.GetData(word,0,0,1);
                    boundary.Render();
                    attempts++;
                }
                TestContext.WriteLine($"WorldReady frames={attempts} consecutive={ready} fence={fence}");
                Assert.That(ready,Is.GreaterThanOrEqualTo(window));
                for (int round=0;round<rounds;round++)
                {
                    int offset=round*samples*names.Length;
                    Array.Clear(blocks,0,blocks.Length);
                    Array.Clear(ages,0,ages.Length);
                    Array.Clear(elapsed,0,elapsed.Length);
                    for (int f=-window;f<samples+window;f++)
                    {
                        while (Time.frameCount==last) yield return null;
                        last=Time.frameCount;
                        for (int q=System.Math.Max(0,f-window);q<System.Math.Min(f,samples);q++)
                        for (int m=0;m<names.Length;m++)
                        {
                            int j=q*names.Length+m;
                            var rec=recorders[offset+j];
                            int n=rec.gpuSampleBlockCount;
                            if (n<=0) continue;
                            if (blocks[j]==0) ages[j]=last-issued[q];
                            blocks[j]+=n;
                            elapsed[j]=blocks[j]==1 ? rec.gpuElapsedNanoseconds : -1;
                        }
                        if (f>=samples)
                        {
                            command.Clear();
                            command.BeginSample(sentinel);
                            command.DispatchCompute(shader,kernels[2],(count*3+63)/64,1,1);
                            command.EndSample(sentinel);
                            Graphics.ExecuteCommandBuffer(command);
                            if (fence) positions.GetData(word,0,0,1);
                            boundary.Render();
                            continue;
                        }
                        if (f>=0) issued[f]=last;
                        camera[2]=(uint)(f+window+1);
                        view.SetData(camera);
                        if (withEye && !paired && round==0) shader.Dispatch(kernels[2],(count*3+63)/64,1,1);
                        bool reverse=paired && (f&1)!=0;
                        for (int order=0;order<names.Length;order++)
                        {
                            int m=((reverse ? 2-order : order)+round)%names.Length;
                            int j=System.Math.Max(f,0)*names.Length+m;
                            command.Clear();
                            var marker=f>=0 ? markers[offset+j] : sentinel;
                            command.BeginSample(marker);
                            if (withEye && m<2)
                            {
                                if (paired || m==1) command.DispatchCompute(shader,kernels[2],(count*3+63)/64,1,1);
                                command.DispatchCompute(shader,paired && m==1 ? otherKernel : eyeKernel,(count+63)/64,1,1);
                            }
                            else command.DispatchCompute(shader,kernels[m],(count*(m==2 ? 3 : 12)+63)/64,1,1);
                            command.EndSample(marker);
                            long before=GC.GetAllocatedBytesForCurrentThread();
                            long start=System.Diagnostics.Stopwatch.GetTimestamp();
                            Graphics.ExecuteCommandBuffer(command);
                            issueTicks[j]=System.Diagnostics.Stopwatch.GetTimestamp()-start;
                            alloc[j]=GC.GetAllocatedBytesForCurrentThread()-before;
                        }
                        if (fence)
                        {
                            long start=System.Diagnostics.Stopwatch.GetTimestamp();
                            // 最後に書いたバッファから1語読み、時刻取得の遅れを切り分ける。
                            int tail=(round+(reverse ? 0 : 2))%3;
                            var lastOutput=tail==2 ? positions : paired && tail==1 ? other :
                                withEye ? eye : tail==0 ? direct : world;
                            lastOutput.GetData(word,0,0,1);
                            if (f>=0) waits[f]=System.Diagnostics.Stopwatch.GetTimestamp()-start;
                        }
                        boundary.Render();
                    }
                    if (fence) TestContext.WriteLine($"WorldWait {round} {string.Join(",",waits)}");
                    for (int j=0;j<samples*names.Length;j++)
                        TestContext.WriteLine($"WorldSample {round} {labels[j%names.Length]} {issued[j/names.Length]} {ages[j]} {blocks[j]} {elapsed[j]} {issueTicks[j]} {alloc[j]}");
                    // 読戻しをGPUサンプルの外に置く。最終フレームの全件の相対位置を照合する。
                    var a=new uint[count*84];
                    var b=new uint[count*21];
                    if (withEye) shader.Dispatch(kernels[0],(count*12+63)/64,1,1);
                    direct.GetData(a);
                    positions.GetData(b);
                    if (withEye)
                    {
                        var bits=new uint[count*8];
                        eye.GetData(bits);
                        if (paired)
                        {
                            var second=new uint[bits.Length];
                            other.GetData(second);
                            for (int k=0;k<bits.Length;k++)
                                if (bits[k]!=second[k]) Assert.Fail($"paired mismatch {k/8}/{k%8}");
                            TestContext.WriteLine($"WorldPair {round} {count}");
                        }
                        ulong Pair(int p)=>b[p]|((ulong)b[p+1]<<32);
                        Scalar Coord(int p)=>new Scalar(new IntRaw(Pair(p),Pair(p+2),Pair(p+4)));
                        for (int i=0;i<count;i++)
                        {
                            int p=i*21;
                            var delta=new Omni.Logical.Vector3(Coord(p),Coord(p+7),Coord(p+14));
                            var basis=Dense(i) ? basisB : basisA;
                            if (!Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in basis,in delta,out var hi,out var lo))
                                Assert.Fail($"invalid reference {i}");
                            for (int j=0;j<8;j++)
                                if (bits[i*8+j]!=unchecked((uint)BitConverter.SingleToInt32Bits(j<4 ? hi[j] : lo[j-4])))
                                    Assert.Fail($"eye mismatch {i}/{j}");
                        }
                        TestContext.WriteLine($"WorldEye {round} {count}");
                    }
                    for (int i=0;i<count;i++)
                    {
                        for (int w=0;w<21;w++)
                            if (a[i*84+w]!=b[i*21+w]) Assert.Fail($"different result {i}/{w}");
                        int p=i*21;
                        if (b[p+2]!=unchecked(0u-camera[2]) || b[p+3]!=unchecked((uint)i-1u) ||
                            b[p+4]!=(i==0 ? uint.MaxValue : 0u) || b[p+5]!=b[p+4] ||
                            b[p+6]!=0 || b[p+9]!=local[i*72+8] || b[p+13]!=0 || b[p+17]!=50000 || b[p+20]!=0)
                            Assert.Fail($"unexpected result {i}");
                    }
                }
            }
            finally
            {
                foreach (var rec in recorders) if (rec!=null) rec.enabled=false;
                warmup.enabled=false;
                boundary.targetTexture=null;
                target.Release();
            }
            yield return new ExitPlayMode();
        }

        /// <summary>途中失敗時もPlayを終了し、開始Scene指定とEditor設定の元値を復元します。</summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!m_SettingsCaptured)
            {
                yield break;
            }

            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    RequestOwnedObjectDestruction();
                    yield return null;
                    yield return new ExitPlayMode();
                }
            }
            finally
            {
                try
                {
                    if (!EditorApplication.isPlaying)
                    {
                        for (int index = m_OwnedObjects.Count - 1; index >= 0; index--)
                        {
                            if (m_OwnedObjects[index] != null)
                            {
                                Object.DestroyImmediate(m_OwnedObjects[index]);
                            }
                        }
                        m_OwnedObjects.Clear();
                        RadialGlobalRenderSystem.ClearAll();
                    }
                }
                finally
                {
                    if (m_SettingsCaptured)
                    {
                        EditorSettings.enterPlayModeOptions = m_PreviousOptions;
                        EditorSettings.enterPlayModeOptionsEnabled = m_PreviousOptionsEnabled;
                        EditorSceneManager.playModeStartScene = m_PreviousStartScene;
                        RadialBatchRendererRegistry.Mode = m_PreviousBackendMode;
                        m_SettingsCaptured = false;
                    }
                }
            }

            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False,
                "Play Modeからの復帰に失敗しました。");
            // 通常Sceneの復元はUTFのRestoreSceneSetupTaskがfixture終了後に行います。
        }

        private static void AssertOwnedEmptyEntryScene()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            Assert.That(EditorSceneManager.playModeStartScene, Is.Null);
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(scene.path, Is.Empty);
            Assert.That(scene.GetRootGameObjects(), Is.Empty,
                "Playへ入る前の試験Sceneは空である必要があります。");
        }

        private void VerifyHierarchyMutations(int round)
        {
            GameObject control = CreateTarget($"LifetimeControl{round}", mixed: false);
            GameObject target = CreateTarget($"LifetimeMixedTarget{round}", mixed: true);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            var parent = new GameObject($"LifetimeLogicalParent{round}");
            m_OwnedObjects.Add(parent);
            target.transform.SetParent(parent.transform, false);

            // 生成直後のnative Rendererを収集してwarm状態を作るsetupです。
            // この後の検証対象の変更では、dirty通知・再収集・フレーム待機を挟みません。
            RadialGlobalRenderSystem.MarkDirty();
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.TryGetViewportVeto(out string reason), Is.True);
            Assert.That(reason, Does.Contain(target.name));

            AssertOneInvalidation(parent, () => parent.AddComponent<Omni.Logical.Transform>(),
                $"round {round}: add Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);

            AssertOneInvalidation(parent, () => parent.SetActive(false),
                $"round {round}: deactivate Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.Targets,
                Has.Member(control.GetComponent<MeshRenderer>()));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);

            AssertOneInvalidation(parent, () => parent.SetActive(true),
                $"round {round}: reactivate Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
        }

        private static void AssertOneInvalidation(GameObject owner, Action mutation, string label)
        {
            int hierarchyNotifications = 0;
            int vetoInvalidations = 0;
            Action<Omni.Logical.Transform> hierarchyObserver = changed =>
            {
                if (changed != null && changed.gameObject == owner)
                {
                    hierarchyNotifications++;
                }
            };
            Action vetoObserver = () => vetoInvalidations++;
            OmniRenderCacheStamp before = OmniRenderCacheCoherency.Capture();
            Omni.Logical.Transform.RenderHierarchyChanged += hierarchyObserver;
            RadialGlobalRenderSystem.ViewportVetoInvalidated += vetoObserver;
            try
            {
                // observerは数えるだけにし、常駐UI購読者も解除しません。
                // 同期呼出し内の予期しない再入・二重購読は、件数を緩めず失敗として残します。
                mutation();
            }
            finally
            {
                RadialGlobalRenderSystem.ViewportVetoInvalidated -= vetoObserver;
                Omni.Logical.Transform.RenderHierarchyChanged -= hierarchyObserver;
            }

            OmniRenderCacheStamp after = OmniRenderCacheCoherency.Capture();
            Assert.That(hierarchyNotifications, Is.EqualTo(1), label);
            Assert.That(vetoInvalidations, Is.EqualTo(1), label);
            Assert.That(after.RendererCompatibility,
                Is.EqualTo(before.RendererCompatibility + 1UL), label);
            Assert.That(after.RendererState,
                Is.EqualTo(before.RendererState + 1UL), label);
            TestContext.WriteLine(
                $"{label}: hierarchy=1, veto=1, rendererCompatibility=" +
                $"{before.RendererCompatibility}->{after.RendererCompatibility}, " +
                $"rendererState={before.RendererState}->{after.RendererState}");
        }

        private GameObject CreateTarget(string name, bool mixed)
        {
            Shader radial = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(radial, Is.Not.Null);
            var radialMaterial = new Material(radial);
            m_OwnedObjects.Add(radialMaterial);
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = name;
            m_OwnedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            if (mixed)
            {
                Shader plain = Shader.Find("Unlit/Color");
                Assert.That(plain, Is.Not.Null);
                var plainMaterial = new Material(plain);
                m_OwnedObjects.Add(plainMaterial);
                renderer.sharedMaterials = new[] { radialMaterial, plainMaterial };
            }
            else
            {
                renderer.sharedMaterial = radialMaterial;
            }
            return target;
        }

        private void RequestOwnedObjectDestruction()
        {
            for (int index = m_OwnedObjects.Count - 1; index >= 0; index--)
            {
                Object owned = m_OwnedObjects[index];
                if (owned == null)
                {
                    continue;
                }
                if (EditorApplication.isPlaying)
                {
                    Object.Destroy(owned);
                }
                else
                {
                    Object.DestroyImmediate(owned);
                }
            }
        }
    }
}
