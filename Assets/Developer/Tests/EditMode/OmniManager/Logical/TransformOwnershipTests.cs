using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using BigInteger = System.Numerics.BigInteger;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalTransformOwnershipTests")]
    /// <summary>
    /// LogicalTransformとUnity Transformの所有権移譲、および非均一Scaleの回帰テストです。
    /// </summary>
    public sealed class TransformOwnershipTests
    {
        private GameObject m_Root;

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null)
            {
                Object.DestroyImmediate(m_Root);
            }
        }

        [Test]
        public void AddTransform_CapturesSignedNonUniformLocalScale()
        {
            m_Root = new GameObject("Logical ownership test");
            m_Root.transform.localPosition = new global::UnityEngine.Vector3(12.5f, -3.25f, 7.75f);
            m_Root.transform.localRotation = global::UnityEngine.Quaternion.Euler(10f, 20f, 30f);
            m_Root.transform.localScale = new global::UnityEngine.Vector3(-2f, 0f, 4f);

            Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();

            Assert.That(logical.LocalPosition, Is.EqualTo(Vector("12.5", "-3.25", "7.75")));
            Assert.That(logical.LocalScale, Is.EqualTo(Vector("-2", "0", "4")));
        }

        [Test]
        public void Hierarchy_ComposesNonUniformScaleAsAffineBasis()
        {
            m_Root = new GameObject("Logical parent");
            Omni.Logical.Transform parent = m_Root.AddComponent<Omni.Logical.Transform>();
            parent.LocalRotation = Rotation(quaternion.EulerXYZ(math.radians(new float3(0f, 0f, 45f))));
            parent.LocalScale = Vector("2", "1", "1");

            var childObject = new GameObject("Logical child");
            childObject.transform.SetParent(m_Root.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalRotation = Rotation(quaternion.EulerXYZ(math.radians(new float3(0f, 30f, 0f))));
            child.LocalScale = Vector("1", "3", "-1");

            Assert.That(child.TryGetWorldAffine(out _, out Omni.Logical.Matrix3x3 basis), Is.True);
            Assert.That(basis, Is.Not.EqualTo(Omni.Logical.Matrix3x3.Identity));
            Assert.That(child.TryGetWorldTrs(out _, out _, out Omni.Logical.Vector3 _), Is.True);
            Assert.That(parent.TryGetWorldAffine(out _, out var parentBasis), Is.True);
            child.LocalPosition = Vector("1", "0", "0");
            Assert.That(child.TryGetWorldAffine(out var translated, out var after), Is.True);
            Assert.That(translated.Value, Is.EqualTo(new Omni.Logical.Vector3(
                parentBasis.M00, parentBasis.M10, parentBasis.M20)));
            Assert.That(after, Is.EqualTo(basis));
        }

        [Test]
        public void TryDetach_RepresentablePose_BakesAndRemovesComponent()
        {
            m_Root = new GameObject("Detach test");
            Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1000000.25", "-2.5", "3");
            logical.LocalScale = Vector("-2", "0", "4");

            bool detached = logical.TryDetach(out Omni.Logical.DetachResult result);

            Assert.That(detached, Is.True, result.Message);
            Assert.That(m_Root.GetComponent<Omni.Logical.Transform>(), Is.Null);
            Assert.That(m_Root.transform.localScale, Is.EqualTo(new global::UnityEngine.Vector3(-2f, 0f, 4f)));
            Assert.That(float.IsFinite(m_Root.transform.localPosition.x), Is.True);
        }

        [Test]
        public void TryDetach_MaximumFixedValue_ProducesFiniteLossyProxy()
        {
            m_Root = new GameObject("Detach overflow test");
            Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();
            Omni.Logical.Scalar huge = Omni.Logical.Scalar.MaxValue;
            logical.LocalPosition = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);

            bool detached = logical.TryDetach(out Omni.Logical.DetachResult result);

            Assert.That(detached, Is.True, result.Message);
            Assert.That(result.Status, Is.EqualTo(Omni.Logical.DetachStatus.Success));
            Assert.That(m_Root.GetComponent<Omni.Logical.Transform>(), Is.Null);
            Assert.That(float.IsFinite(m_Root.transform.localPosition.x), Is.True);
        }

        [Test]
        public void RadialTransform_HugePositionAndSmallerHugeScale_KeepIndependentExponents()
        {
            m_Root = new GameObject("Radial center");

            var targetObject = new GameObject("Radial target");
            Omni.Logical.Transform target = targetObject.AddComponent<Omni.Logical.Transform>();
            Assert.That(Omni.Logical.Scalar.TryParse(
                "1000000000000000000000000",
                out Omni.Logical.Scalar position), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(
                "1000000000000",
                out Omni.Logical.Scalar scale), Is.True);
            target.LocalPosition =
                new Omni.Logical.Vector3(position, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
            target.LocalScale = new Omni.Logical.Vector3(scale, scale, scale);

            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(m_Root.transform, targetObject.transform, out Omni.Rendering.Radial.DrawTransform radial),
                Is.True);
            Assert.That(radial.PrecisionGuaranteed, Is.True);
            Assert.That(radial.RelativePositionExponent, Is.GreaterThan(radial.BasisExponent));
            Assert.That(radial.RelativePositionMantissa.x, Is.Not.Zero);
            Assert.That(radial.BasisRow0.x, Is.Not.Zero);

            Object.DestroyImmediate(targetObject);
        }

        [Test]
        public void RadialTransform_NonUniformBasis_NormalRowsMatchRenderedFiniteBasis()
        {
            m_Root = new GameObject("Radial normal center");
            var targetObject = new GameObject("Radial normal target");
            try
            {
                targetObject.transform.SetPositionAndRotation(
                    new global::UnityEngine.Vector3(120f, -35f, 7f),
                    global::UnityEngine.Quaternion.Euler(23f, 41f, -17f));
                targetObject.transform.localScale = new global::UnityEngine.Vector3(-2.5f, 0.75f, 4.25f);

                Assert.That(
                    Omni.Rendering.Radial.DrawTransform.TryCreate(
                        m_Root.transform,
                        targetObject.transform,
                        out Omni.Rendering.Radial.DrawTransform radial),
                    Is.True);

                Matrix4x4 expectedNormalMatrix =
                    targetObject.transform.localToWorldMatrix.inverse.transpose;
                global::UnityEngine.Vector3[] normals =
                {
                    global::UnityEngine.Vector3.right,
                    global::UnityEngine.Vector3.up,
                    global::UnityEngine.Vector3.forward,
                    new global::UnityEngine.Vector3(1f, 2f, -3f).normalized,
                };

                foreach (global::UnityEngine.Vector3 normal in normals)
                {
                    global::UnityEngine.Vector3 expected = expectedNormalMatrix.MultiplyVector(normal).normalized;
                    global::UnityEngine.Vector3 actual = new global::UnityEngine.Vector3(
                        global::UnityEngine.Vector3.Dot(
                            new global::UnityEngine.Vector3(
                                radial.NormalRow0.x,
                                radial.NormalRow0.y,
                                radial.NormalRow0.z),
                            normal),
                        global::UnityEngine.Vector3.Dot(
                            new global::UnityEngine.Vector3(
                                radial.NormalRow1.x,
                                radial.NormalRow1.y,
                                radial.NormalRow1.z),
                            normal),
                        global::UnityEngine.Vector3.Dot(
                            new global::UnityEngine.Vector3(
                                radial.NormalRow2.x,
                                radial.NormalRow2.y,
                                radial.NormalRow2.z),
                            normal)).normalized;

                    Assert.That(global::UnityEngine.Vector3.Dot(expected, actual), Is.GreaterThan(0.99999f));
                }
            }
            finally
            {
                Object.DestroyImmediate(targetObject);
            }
        }

        [Test]
        public void TryDetach_PromotesChildWorldPoseWithoutLossyConversion()
        {
            //TryDetachが子を昇格させる経路(TryCaptureDirectLogicalChildren→
            //TryPromoteDirectLogicalChildren)は、以前は損失する数値APIを経由しており、
            //高精度の子ワールド位置が黙って丸められていた。この回帰テストはその修正の
            //直接証拠で、整数は2進で厳密に表現できるため丸めの余地なく往復を証明できる。
            m_Root = new GameObject("Detach parent with child");
            Omni.Logical.Transform parent = m_Root.AddComponent<Omni.Logical.Transform>();

            var childObject = new GameObject("Detach child");
            childObject.transform.SetParent(m_Root.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();

            const string text =
                "1234567890123456789012345678";
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar hugeX), Is.True);
            child.LocalPosition = new Omni.Logical.Vector3(hugeX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);

            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 worldPositionBefore,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _),
                Is.True);

            bool detached = parent.TryDetach(out Omni.Logical.DetachResult result);

            Assert.That(detached, Is.True, result.Message);
            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 worldPositionAfter,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _),
                Is.True);
            Assert.That(worldPositionAfter, Is.EqualTo(worldPositionBefore));

            Object.DestroyImmediate(childObject);
        }

        [Test]
        public void IsPoseNeutralizedForFiniteProxy()
        {
            {
                //安全域内では中立化しないことのテスト
                m_Root = new GameObject("Neutralize inside");
                Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("1234.5", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.False);
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(1234.5f).Within(0.01f));
            }
            {
                //安全域外だがUnityネイティブが表現できる範囲内では、正本ではない扱いに
                //なりつつも、プレースホルダ(0/1)ではなく精度を落とした実値が書かれることのテスト。
                Omni.Logical.Transform logical = m_Root.GetComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("12289.5", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(12289.5f).Within(0.01f));
            }
            {
                //Unityネイティブが実際に破綻する限界を超える場合だけ、プレースホルダ(0/1)が
                //書かれることのテスト。
                Omni.Logical.Transform logical = m_Root.GetComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("5e19", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
                Assert.That(m_Root.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero));
            }
        }

        [Test]
        public void Update()
        {
            {
                //祖先が動いただけでは論理姿勢を取り込まないことのテスト。
                //以前はRecordWrittenPoseがワールドで記録していたため、親の移動を
                //「Scene Viewでドラッグされた」と誤検出し、論理姿勢を上書きしていた。
                m_Root = new GameObject("Ancestor move");
                m_Root.AddComponent<Omni.Logical.Transform>();

                var childObject = new GameObject("Ancestor move child");
                childObject.transform.SetParent(m_Root.transform, false);
                Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();
                child.LocalPosition = Vector("3", "0", "0");
                child.SyncUnityTransform();

                m_Root.transform.position = new global::UnityEngine.Vector3(500f, 250f, 125f);
                InvokeUpdate(child);

                Assert.That(child.LocalPosition, Is.EqualTo(Vector("3", "0", "0")),
                    "祖先の移動で子の論理姿勢が書き換わってはいけません。");
            }
            {
                //プレースホルダ(0/1)になった対象のTransformを外部から書き換えても、
                //論理姿勢が保持され書き戻されることのテスト。中立値(0/1)を取り込むと
                //真の姿勢が消えるため。
                Object.DestroyImmediate(m_Root);
                m_Root = new GameObject("Placeholder write");
                Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("5e19", "0", "0");
                logical.SyncUnityTransform();
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);

                m_Root.transform.localPosition = new global::UnityEngine.Vector3(5f, 6f, 7f);
                InvokeUpdate(logical);

                Assert.That(logical.LocalPosition, Is.EqualTo(Vector("5e19", "0", "0")),
                    "プレースホルダのTransformの値を論理姿勢へ取り込んではいけません。");
                Assert.That(m_Root.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero),
                    "外部の書き換えは論理値から書き戻して打ち消すべきです。");
            }
            {
                //安全域外だが精度を落とした実値が書かれている対象のTransformを外部から
                //書き換えても、論理姿勢が保持され実値へ書き戻されることのテスト
                //（実値であってもドラッグ取り込みを許すと固定小数点の正本が壊れるため）。
                Object.DestroyImmediate(m_Root);
                m_Root = new GameObject("Real value write");
                Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("12289.5", "0", "0");
                logical.SyncUnityTransform();
                Assert.That(logical.IsUnityTransformPlaceholder, Is.False);

                m_Root.transform.localPosition = new global::UnityEngine.Vector3(5f, 6f, 7f);
                InvokeUpdate(logical);

                Assert.That(logical.LocalPosition, Is.EqualTo(Vector("12289.5", "0", "0")),
                    "精度を落とした実値のTransformの値を論理姿勢へ取り込んではいけません。");
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(12289.5f).Within(0.01f),
                    "外部の書き換えは論理値から書き戻して打ち消すべきです。");
            }
        }

        /// <summary>Unityメッセージの<c>Update</c>はEdit Modeテストでは自動で呼ばれないため直接叩きます。</summary>
        [Test]
        public void ChangeDetection_StaticHierarchy()
        {
            m_Root = new GameObject("Parent");
            var parent = Transform.AddTo(m_Root);
            var go = new GameObject("Static child") { isStatic = true };
            go.transform.SetParent(m_Root.transform, false);
            var child = Transform.AddTo(go);
            var start = Vector("1", "0", "0");
            child.LocalPosition = start;
            int changes = 0;
            void Observe(Transform source)
            {
                if (source == child) changes++;
            }
            Transform.RenderPoseChanged += Observe;
            try
            {
                child.LocalPosition = start;
                Assert.That(changes, Is.Zero);
                child.LocalPosition = Vector("2", "0", "0");
                child.LocalPosition = start;
                Assert.That(changes, Is.EqualTo(2));
                AssertWorld("1");
                parent.LocalPosition = Vector("5", "0", "0");
                parent.LocalScale = Vector("2", "1", "1");
                AssertWorld("7");
                Assert.That(child.LocalPosition, Is.EqualTo(start));
                Assert.That(child.TranslateWorld(Vector("4", "0", "0")), Is.True);
                AssertWorld("11");
                go.SetActive(false);
                parent.LocalPosition = Vector("9", "0", "0");
                go.SetActive(true);
                AssertWorld("15");
                var other = new GameObject("New parent");
                other.transform.SetParent(m_Root.transform, false);
                Transform.AddTo(other).LocalPosition = Vector("3", "0", "0");
                go.transform.SetParent(other.transform, false);
                AssertWorld("21");
            }
            finally
            {
                Transform.RenderPoseChanged -= Observe;
            }

            void AssertWorld(string x)
            {
                Assert.That(child.TryGetWorldAffine(out var position, out _), Is.True);
                Assert.That(position.Value, Is.EqualTo(Vector(x, "0", "0")));
            }
        }

        [global::UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator ChangeDetection_EditorWrites()
        {
            m_Root = new GameObject("Editor capture");
            var logical = Transform.AddTo(m_Root);
            var t = m_Root.transform;
            logical.SyncUnityTransform();
            t.position = global::UnityEngine.Vector3.right;
            yield return Tick();
            Check("1");
            t.localPosition = global::UnityEngine.Vector3.right * 2;
            yield return Tick();
            Check("2");
            t.Translate(global::UnityEngine.Vector3.right);
            yield return Tick();
            Check("3");
            t.localScale = global::UnityEngine.Vector3.one * 2;
            yield return Tick();
            Assert.That(logical.LocalScale, Is.EqualTo(Vector("2", "2", "2")));
            var raw = Vector("3.000000000001", "0", "0");
            logical.LocalPosition = raw;
            logical.SyncUnityTransform();
            yield return Tick();
            Assert.That(logical.LocalPosition, Is.EqualTo(raw));
            var before = logical.LocalRotation;
            t.Rotate(0, 30, 0);
            yield return Tick();
            Assert.That(logical.LocalRotation, Is.Not.EqualTo(before));
            Assert.That(logical.LocalPosition, Is.EqualTo(raw), "Rotation must preserve raw position");
            t.localPosition += global::UnityEngine.Vector3.up;
            yield return Tick();
            Assert.That(logical.LocalPosition, Is.EqualTo(Vector("3.000000000001", "1", "0")));
            before = logical.LocalRotation;
            t.rotation = global::UnityEngine.Quaternion.Euler(0, 60, 0);
            yield return Tick();
            Assert.That(logical.LocalRotation, Is.Not.EqualTo(before));
            t.localRotation = global::UnityEngine.Quaternion.identity;
            yield return Tick();
            Assert.That(logical.LocalRotation, Is.EqualTo(Quaternion.Identity));

            void Check(string x) => Assert.That(logical.LocalPosition, Is.EqualTo(Vector(x, "0", "0")));
            static object Tick()
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                return null;
            }
        }

        private sealed class PoseWords
        {
            public readonly uint[] Data=new uint[84];
            void Put(int index, Scalar value)
            {
                var raw=value.Raw;
                Data[index++]=(uint)(raw.Limb0 & uint.MaxValue);
                Data[index++]=(uint)(raw.Limb0>>32);
                Data[index++]=(uint)(raw.Limb1 & uint.MaxValue);
                Data[index++]=(uint)(raw.Limb1>>32);
                Data[index++]=(uint)(raw.Limb2 & uint.MaxValue);
                Data[index]=(uint)(raw.Limb2>>32);
            }
            public void Position(Vector3 v)
            {
                Put(0,v.X); Put(6,v.Y); Put(12,v.Z);
            }
            public void Pack(Matrix3x3 m,bool rows)
            {
                Put(18,m.M00); Put(24,rows ? m.M01 : m.M10); Put(30,rows ? m.M02 : m.M20);
                Put(36,rows ? m.M10 : m.M01); Put(42,m.M11); Put(48,rows ? m.M12 : m.M21);
                Put(54,rows ? m.M20 : m.M02); Put(60,rows ? m.M21 : m.M12); Put(66,m.M22);
            }
        }

        [Test]
        public void ChangeDetection_GpuWorldCache()
        {
            const int count=129;
            m_Root=new GameObject("World cache");
            var root=Omni.Logical.Transform.AddTo(m_Root);
            var branches=new global::UnityEngine.Transform[2];
            var children=new global::UnityEngine.Transform[count];
            var ids=new uint[count];
            var packet=new PoseWords();
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            int store=shader.FindKernel("StoreWorld"), subtract=shader.FindKernel("RelativeFromWorld");
            using var rootBuffer=new ComputeBuffer(84,4);
            using var branchIds=new ComputeBuffer(2,4);
            using var branchLocal=new ComputeBuffer(2*72,4);
            using var branchWorld=new ComputeBuffer(2*84,4);
            using var childIds=new ComputeBuffer(count,4);
            using var childLocal=new ComputeBuffer(count*72,4);
            using var childWorld=new ComputeBuffer(count*84,4);
            using var views=new ComputeBuffer(36,4);
            using var first=new ComputeBuffer(count*21,4);
            using var second=new ComputeBuffer(count*21,4);
            var outputs=new[]{ first, second };
            var centers=new[]{new Position3(Vector("1e20","-1e20","1e20")), Position3.Zero};
            var world=new uint[count*84];
            var relative=new uint[count*21];
            int composed=0, cameraUpdates=0, dispatches=0;
            void Upload(global::UnityEngine.Transform t, ComputeBuffer buffer, int index, bool worldSpace)
            {
                Assert.That(RenderPose.TryResolve(t,out var pose),Is.True);
                packet.Position(pose.Position.Value);
                packet.Pack(pose.Basis,worldSpace);
                int stride=worldSpace ? 84 : 72;
                buffer.SetData(packet.Data,0,index*stride,stride);
            }
            void UpdateLevel(ComputeBuffer parents, ComputeBuffer links, ComputeBuffer local,
                ComputeBuffer target, int start, int step, int length)
            {
                shader.SetBuffer(store,"Parents",parents);
                shader.SetBuffer(store,"CellIds",links);
                shader.SetBuffer(store,"Positions",local);
                shader.SetBuffer(store,"Differences",target);
                shader.SetInt("FirstChild",start);
                shader.SetInt("ChildStride",step);
                shader.SetInt("Count",length);
                shader.Dispatch(store,(length*12+63)/64,1,1);
                composed+=length;
                dispatches++;
            }
            void UpdateView(int camera)
            {
                packet.Position(centers[camera].Value);
                views.SetData(packet.Data,0,camera*18,18);
                cameraUpdates++;
            }
            branchIds.SetData(new uint[2]);
            for (int i=0;i<2;i++)
            {
                branches[i]=new GameObject("Branch").transform;
                branches[i].SetParent(m_Root.transform,false);
            }
            for (int i=0;i<count;i++)
            {
                ids[i]=(uint)(i%2);
                var t=children[i]=new GameObject("Leaf").transform;
                t.SetParent(branches[i%2],false);
                t.localPosition=new global::UnityEngine.Vector3(i*0.25f,-i,0.125f);
                t.localRotation=global::UnityEngine.Quaternion.Euler(3,i,12);
                if (i%3==0) t.localScale=new global::UnityEngine.Vector3(-1,0.5f,2);
                t.gameObject.isStatic=i%2==0;
                Upload(t,childLocal,i,false);
            }
            childIds.SetData(ids);
            for (int i=0;i<2;i++)
            {
                branches[i].localRotation=global::UnityEngine.Quaternion.Euler(22,i*15,-35);
                branches[i].localScale=new global::UnityEngine.Vector3(1.5f,2,-3);
                Upload(branches[i],branchLocal,i,false);
            }
            root.LocalPosition=centers[0].Value;
            root.LocalScale=Vector("1.5","-3","4");
            root.LocalRotation=Rotation(quaternion.EulerXYZ(new float3(0.25f,0.3f,0.1f)));
            Upload(m_Root.transform,rootBuffer,0,true);
            UpdateLevel(rootBuffer,branchIds,branchLocal,branchWorld,0,1,2);
            UpdateLevel(branchWorld,childIds,childLocal,childWorld,0,1,count);
            UpdateView(0);
            UpdateView(1);
            for (int pass=0;pass<10;pass++)
            {
                int previous=composed;
                if (pass==1 || pass==5)
                {
                    centers[1]=pass==1 ? new Position3(Vector("-1e20","1e20","0.00001")) : centers[0];
                    UpdateView(1);
                }
                if (pass==2)
                {
                    branches[0].localPosition=new global::UnityEngine.Vector3(2,-5,3);
                    packet.Position(Vector("2","-5","3"));
                    branchLocal.SetData(packet.Data,0,0,18);
                    UpdateLevel(rootBuffer,branchIds,branchLocal,branchWorld,0,1,1);
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,0,2,65);
                }
                if (pass==3)
                {
                    children[64].SetParent(branches[1],false);
                    ids[64]=1;
                    childIds.SetData(ids,64,64,1);
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,64,1,1);
                }
                if (pass==4)
                {
                    root.LocalPosition=Vector("1e20","-1e20","100000000000000000000.000000000001");
                    Upload(m_Root.transform,rootBuffer,0,true);
                    UpdateLevel(rootBuffer,branchIds,branchLocal,branchWorld,0,1,2);
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,0,1,count);
                }
                if (pass==6)
                {
                    children[128].localPosition=new global::UnityEngine.Vector3(0.5f,1,7);
                    packet.Position(Vector("0.5","1","7"));
                    childLocal.SetData(packet.Data,0,128*72,18);
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,128,1,1);
                }
                if (pass==7 || pass==9)
                {
                    // 片方の枝で基底との積を意図的に範囲外にし、同じスロットで復帰させる。
                    packet.Position(pass==7 ? new Vector3(Scalar.MaxValue,Scalar.Zero,Scalar.Zero) : Vector("2","-5","3"));
                    branchLocal.SetData(packet.Data,0,0,18);
                    UpdateLevel(rootBuffer,branchIds,branchLocal,branchWorld,0,1,1);
                    // 子64は既に別の親。0..62 と 66..128 の偶数だけ更新する。
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,0,2,32);
                    UpdateLevel(branchWorld,childIds,childLocal,childWorld,66,2,32);
                    var branchWords=new uint[168];
                    branchWorld.GetData(branchWords);
                    Assert.That(branchWords[72],Is.EqualTo(pass==7 ? 2u : 0u));
                    Assert.That(branchWords[84+72],Is.Zero);
                }
                if (pass==8 || pass==9)
                {
                    centers[1]=pass==8 ? new Position3(new Vector3(Scalar.MinValue,Scalar.Zero,Scalar.Zero)) : centers[0];
                    UpdateView(1);
                }
                bool cameraOnly=pass==1 || pass==5 || pass==8;
                if (cameraOnly) Assert.That(composed,Is.EqualTo(previous));
                shader.SetInt("Count",count);
                shader.SetBuffer(subtract,"Parents",childWorld);
                shader.SetBuffer(subtract,"Cameras",views);
                for (int order=0;order<2;order++)
                {
                    int camera=order^(pass&1);
                    // 動いていないカメラの前回出力も後で照合する。
                    if (cameraOnly && camera==0) continue;
                    shader.SetInt("CameraIndex",camera);
                    shader.SetBuffer(subtract,"Differences",outputs[camera]);
                    shader.Dispatch(subtract,(count*3+63)/64,1,1);
                    dispatches++;
                }
                childWorld.GetData(world);
                for (int camera=0;camera<2;camera++)
                {
                    outputs[camera].GetData(relative);
                    for (int i=0;i<count;i++)
                    {
                        if ((pass==7 || pass==8) && ids[i]==0)
                        {
                            for (int j=0;j<12;j++) Assert.That(world[i*84+72+j],Is.EqualTo(5u));
                            for (int j=0;j<3;j++) Assert.That(relative[i*21+j*7+6],Is.EqualTo(5u));
                            continue;
                        }
                        Assert.That(RenderPose.TryResolve(children[i],out var pose),Is.True);
                        Assert.That(pose.PrecisionGuaranteed,Is.True);
                        packet.Position(pose.Position.Value);
                        packet.Pack(pose.Basis,true);
                        for (int w=0;w<84;w++)
                            if (world[i*84+w]!=packet.Data[w])
                                Assert.Fail($"world pass={pass} child={i} word={w}");
                        if (pass==8 && camera==1)
                        {
                            Assert.That(pose.TryGetRelative(centers[camera],out _),Is.False);
                            Assert.That(relative[i*21+6],Is.EqualTo(4u));
                            Assert.That(relative[i*21+13],Is.Zero);
                            Assert.That(relative[i*21+20],Is.Zero);
                            continue;
                        }
                        Assert.That(pose.TryGetRelative(centers[camera],out var v),Is.True);
                        packet.Position(v);
                        for (int j=0;j<3;j++)
                        {
                            int p=i*21+j*7;
                            if (relative[p+6]!=0) Assert.Fail($"range {pass}/{camera}/{i}/{j}");
                            for (int w=0;w<6;w++)
                                if (relative[p+w]!=packet.Data[j*6+w])
                                    Assert.Fail($"view {pass}/{camera}/{i}/{j}/{w}");
                        }
                    }
                }
            }
            TestContext.WriteLine($"WorldCache children={count} passes=10 views=2 composed={composed} cameraUpdates={cameraUpdates} dispatches={dispatches}");
        }

        [Test]
        public void ChangeDetection_GpuResidentChildren()
        {
            const int count=129;
            m_Root = new GameObject("GPU hierarchy");
            var root = Omni.Logical.Transform.AddTo(m_Root);
            var parents = new Omni.Logical.Transform[2];
            for (int i=0;i<2;i++)
            {
                var go = new GameObject("Parent");
                go.transform.SetParent(m_Root.transform,false);
                parents[i]=Omni.Logical.Transform.AddTo(go);
            }
            var children=new global::UnityEngine.Transform[count];
            var ids=new uint[count];
            var local=new uint[count*72];
            var outputWords=new uint[count*84];
            var packet=new PoseWords();
            // 親が単位姿勢の間に通常 Transform のローカル値を論理形式に変換して常駐させる。
            for (int i=0;i<count;i++)
            {
                ids[i]=(uint)(i%2);
                var t=children[i]=new GameObject("Resident child").transform;
                t.SetParent(parents[i%2].transform,false);
                t.localPosition=new global::UnityEngine.Vector3(i*0.25f,-i,i%5);
                if (i%3!=0) t.localRotation=global::UnityEngine.Quaternion.Euler(i,-i*0.125f,7);
                if (i%5==0) t.localScale=new global::UnityEngine.Vector3(-2,0.5f,3);
                t.gameObject.isStatic=i%2==0;
                Assert.That(RenderPose.TryResolve(t,out var initial),Is.True);
                packet.Position(initial.Position.Value);
                packet.Pack(initial.Basis,false);
                System.Array.Copy(packet.Data,0,local,i*72,72);
            }
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            var kernel=shader.FindKernel("ComposeHierarchy");
            using var locals=new ComputeBuffer(local.Length,sizeof(uint));
            using var owners=new ComputeBuffer(144,sizeof(uint));
            using var map=new ComputeBuffer(count,sizeof(uint));
            using var view=new ComputeBuffer(18,sizeof(uint));
            using var result=new ComputeBuffer(outputWords.Length,sizeof(uint));
            shader.SetInt("Count",count);
            shader.SetBuffer(kernel,"Positions",locals);
            shader.SetBuffer(kernel,"Parents",owners);
            shader.SetBuffer(kernel,"CellIds",map);
            shader.SetBuffer(kernel,"Cameras",view);
            shader.SetBuffer(kernel,"Differences",result);
            locals.SetData(local);
            map.SetData(ids);
            void UploadParent(int i)
            {
                Assert.That(RenderPose.TryResolve(parents[i].transform,out var pose),Is.True);
                packet.Position(pose.Position.Value);
                packet.Pack(pose.Basis,true);
                owners.SetData(packet.Data,0,i*72,72);
            }
            root.LocalPosition=Vector("1e20","-1e20","1e20");
            parents[1].LocalPosition=Vector("0.000000000001","3","-5");
            UploadParent(0);
            UploadParent(1);
            var camera=new Position3(root.LocalPosition);
            packet.Position(camera.Value);
            view.SetData(packet.Data,0,0,18);
            for (int pass=0;pass<6;pass++)
            {
                if (pass==1)
                {
                    parents[0].LocalRotation=Rotation(quaternion.EulerXYZ(new float3(0.1f,0.2f,-0.4f)));
                    parents[0].LocalScale=Vector("-3","4","0.5");
                    parents[0].LocalPosition=Vector("1.000000000001","-3","0.25");
                    UploadParent(0);
                }
                if (pass==2 || pass==5)
                {
                    camera=pass==2 ? Position3.Zero : new Position3(root.LocalPosition);
                    packet.Position(camera.Value);
                    view.SetData(packet.Data,0,0,18);
                }
                if (pass==3)
                {
                    children[64].localPosition=new global::UnityEngine.Vector3(3,-1,7);
                    packet.Position(Vector("3","-1","7"));
                    locals.SetData(packet.Data,0,64*72,18);
                }
                if (pass==4)
                {
                    children[64].SetParent(parents[1].transform,false);
                    ids[64]=1;
                    map.SetData(ids,64,64,1);
                }
                shader.Dispatch(kernel,(count*12+63)/64,1,1);
                result.GetData(outputWords);
                for (int i=0;i<count;i++)
                {
                    Assert.That(RenderPose.TryResolve(children[i],out var pose),Is.True);
                    Assert.That(pose.PrecisionGuaranteed,Is.True);
                    Assert.That(pose.TryGetRelative(camera,out var relative),Is.True);
                    packet.Position(relative);
                    packet.Pack(pose.Basis,false);
                    for (int j=0;j<12;j++)
                    {
                        int offset=(i*12+j)*7;
                        if (outputWords[offset+6]!=0) Assert.Fail($"range {pass}/{i}/{j}");
                        for (int w=0;w<6;w++)
                            if (outputWords[offset+w]!=packet.Data[6*j+w])
                                Assert.Fail($"GPU resident mismatch pass={pass} child={i} component={j} word={w}");
                    }
                }
            }
            TestContext.WriteLine($"GPU resident children={count} passes=6 components={count*6*12}");
        }

        [Test]
        public void ChangeDetection_GpuHierarchy()
        {
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            Assert.That(shader, Is.Not.Null);
            const int count = 1025, groups = 8;
            var unit = BigInteger.One << 96;
            var bound = BigInteger.One << 191;
            var wide = BigInteger.One << 383;
            var far = unit * BigInteger.Pow(10, 20);
            var random = new System.Random(9025);
            BigInteger Next(int bytes)
            {
                var data = new byte[bytes];
                random.NextBytes(data);
                return new BigInteger(data);
            }
            uint[] Words(BigInteger[] values)
            {
                var data = new uint[values.Length * 6];
                for (int i=0;i<values.Length;i++)
                    for (int w=0;w<6;w++)
                        data[i*6+w]=(uint)((values[i]>>(32*w))&uint.MaxValue);
                return data;
            }
            Scalar Raw(BigInteger v) => new Scalar(new IntRaw(
                (ulong)(v & ulong.MaxValue), (ulong)((v>>64)&ulong.MaxValue), (ulong)((v>>128)&ulong.MaxValue)));
            Vector3 V(BigInteger[] values, int index) =>
                new Vector3(Raw(values[index]), Raw(values[index+1]), Raw(values[index+2]));
            var parents = new BigInteger[groups*12];
            var children = new BigInteger[count*12];
            var ids = new uint[count];
            var camera = new BigInteger[3];
            for (int i=0;i<count;i++)
            {
                int g=i%groups;
                ids[i]=(uint)g;
                for (int j=0;j<12;j++)
                    children[i*12+j]=g switch
                    {
                        1 => ((i+j)%4)*2-3,
                        2 => j%3==2 ? bound-1 : -bound,
                        3 => Next(24),
                        4 => j%3==0 ? unit : 0,
                        5 => j%3==0 ? -unit : 0,
                        6 => Next(24),
                        _ => Next(13)
                    };
            }
            using var locals = new ComputeBuffer(children.Length*6, sizeof(uint));
            using var owners = new ComputeBuffer(groups*72, sizeof(uint));
            using var map = new ComputeBuffer(count, sizeof(uint));
            using var view = new ComputeBuffer(18, sizeof(uint));
            var result = new uint[count*12*7];
            using var output = new ComputeBuffer(result.Length, sizeof(uint));
            var kernel = shader.FindKernel("ComposeHierarchy");
            shader.SetInt("Count", count);
            shader.SetBuffer(kernel,"Parents",owners);
            shader.SetBuffer(kernel,"Positions",locals);
            shader.SetBuffer(kernel,"CellIds",map);
            shader.SetBuffer(kernel,"Cameras",view);
            shader.SetBuffer(kernel,"Differences",output);
            locals.SetData(Words(children));
            map.SetData(ids);
            var states = new int[5];
            for (int pass=0;pass<4;pass++)
            {
                if (pass!=1)
                {
                    for (int g=0;g<groups;g++)
                    {
                        int p=g*12;
                        parents[p]=g==4 ? bound-1 : g==5 ? -bound+unit : far+pass;
                        parents[p+1]=-far;
                        parents[p+2]=pass;
                        for (int j=0;j<9;j++)
                            parents[p+3+j]=g switch
                            {
                                1 => j%4==0 ? unit/2+(pass<2 ? 0 : pass==2 ? -1 : 1) : 0,
                                2 => -bound,
                                3 => Next(24),
                                6 => Next(12),
                                7 => Next(13),
                                _ => j%4==0 ? unit : 0
                            };
                    }
                    owners.SetData(Words(parents));
                }
                camera[0]=pass==3 ? bound-1 : far+pass;
                camera[1]=pass==2 ? -bound : -far;
                camera[2]=pass==1 ? -1 : 0;
                view.SetData(Words(camera));
                shader.Dispatch(kernel,(count*12+63)/64,1,1);
                output.GetData(result);
                for (int i=0;i<count;i++)
                {
                    int p=(int)ids[i]*12;
                    var basis = new Matrix3x3(Raw(parents[p+3]),Raw(parents[p+4]),Raw(parents[p+5]),
                        Raw(parents[p+6]),Raw(parents[p+7]),Raw(parents[p+8]),
                        Raw(parents[p+9]),Raw(parents[p+10]),Raw(parents[p+11]));
                    for (int col=0;col<4;col++)
                    {
                        int b=i*12+3*col;
                        bool valid=Matrix3x3.TryMultiplyVector(basis,V(children,b),out var expected);
                        if (valid && col==0)
                            valid=Position3.TryAdd(new Position3(V(parents,p)),expected,out var world) &&
                                Position3.TryDifference(world,new Position3(V(camera,0)),out expected);
                        bool all=true;
                        for (int row=0;row<3;row++)
                        {
                            int index=(b+row)*7;
                            BigInteger sum=0;
                            int state=0;
                            for (int t=0;t<3;t++)
                            {
                                sum+=parents[p+3+row*3+t]*children[b+t];
                                if (sum < -wide || sum >= wide) state=1;
                            }
                            BigInteger value=sum>>96, rem=sum-(value<<96);
                            if (rem*2>unit || (rem*2==unit && !value.IsEven)) value++;
                            if (state==0 && (value < -bound || value>=bound)) state=2;
                            if (col==0)
                            {
                                value+=parents[p+row];
                                if (state==0 && (value < -bound || value>=bound)) state=3;
                                value-=camera[row];
                                if (state==0 && (value < -bound || value>=bound)) state=4;
                            }
                            states[state]++;
                            if (result[index+6]!=state)
                                Assert.Fail($"pass={pass} child={i} col={col} row={row} expected status {state}, got {result[index+6]}");
                            all &= state==0;
                            if (state!=0) continue;
                            for (int w=0;w<6;w++)
                                if (result[index+w]!=(uint)((value>>(32*w))&uint.MaxValue))
                                    Assert.Fail($"pass={pass} child={i} col={col} row={row} word={w} expected {value}");
                            if (valid && !(row==0 ? expected.X : row==1 ? expected.Y : expected.Z).Equals(Raw(value)))
                                Assert.Fail($"Logical value mismatch {pass}/{i}/{col}/{row}");
                        }
                        if (valid!=all) Assert.Fail($"Logical range mismatch {pass}/{i}/{col}");
                    }
                }
            }
            TestContext.WriteLine($"Hierarchy children={count} passes=4 ok,wide,offset,world,relative={string.Join(",",states)}");
            foreach (int n in states) Assert.That(n, Is.Positive);
        }

        [Test]
        public void ChangeDetection_GpuFixedDifference()
        {
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Developer/Tests/EditMode/OmniManager/Logical/FixedDifference.compute");
            Assert.That(shader, Is.Not.Null);
            var random = new System.Random(853);
            var half = BigInteger.One << 191;
            var limits = new System.Collections.Generic.List<BigInteger> { -half, half - 1, 0, -1, 1 };
            for (int i = 1; i < 191; i += 1)
            {
                var bit = BigInteger.One << i;
                limits.Add(bit);
                limits.Add(-bit);
                limits.Add(bit - 1);
            }
            var pairs = new System.Collections.Generic.List<(BigInteger p, BigInteger c)>();
            foreach (var x in limits)
            {
                pairs.Add((x, x));
                pairs.Add((x, 0));
                pairs.Add((0, x));
                pairs.Add((x, -half));
                pairs.Add((x, half - 1));
                if (x > -half) pairs.Add((x - 1, x));
            }
            var buffer = new byte[24];
            for (int i = 0; i < 4096; i++)
            {
                random.NextBytes(buffer);
                var x = new BigInteger(buffer);
                random.NextBytes(buffer);
                pairs.Add((x, new BigInteger(buffer)));
            }
            var positions = new uint[6 * pairs.Count];
            var cameras = new uint[positions.Length];
            var result = new uint[11 * pairs.Count];
            for (int i = 0; i < pairs.Count; i++)
            for (int j = 0; j < 6; j++)
            {
                positions[i*6+j] = (uint)((pairs[i].p >> (32*j)) & uint.MaxValue);
                cameras[i*6+j] = (uint)((pairs[i].c >> (32*j)) & uint.MaxValue);
            }
            using var p = new ComputeBuffer(positions.Length, sizeof(uint));
            using var c = new ComputeBuffer(cameras.Length, sizeof(uint));
            using var output = new ComputeBuffer(result.Length, sizeof(uint));
            int kernel = shader.FindKernel("Subtract");
            p.SetData(positions);
            c.SetData(cameras);
            shader.SetInt("Count", pairs.Count);
            shader.SetBuffer(kernel, "Positions", p);
            shader.SetBuffer(kernel, "Cameras", c);
            shader.SetBuffer(kernel, "Differences", output);
            shader.Dispatch(kernel, (pairs.Count + 63)/64, 1, 1);
            output.GetData(result);
            int overflows = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                BigInteger d = pairs[i].p - pairs[i].c;
                bool overflow = d < -half || d >= half;
                if (overflow) overflows++;
                var magnitude = BigInteger.Abs(d);
                BigInteger read = 0;
                int offset = 11*i;
                for (int j = 5; j >= 0; j--) read = (read << 32) | result[offset+j];
                int bits = (int)result[offset+8];
                if (bits < 0 || bits > 192 ||
                    (bits == 0 ? magnitude != 0 : (magnitude >> (bits-1)) != 1) ||
                    read != magnitude || result[offset+6] != (d.Sign < 0 ? 1u : 0u) ||
                    result[offset+7] != (overflow ? 1u : 0u) ||
                    result[offset+9] >= 1u << 24 || result[offset+10] >= 1u << 24 ||
                    (((ulong)result[offset+9] << 24) | result[offset+10]) != ((magnitude << 48) >> bits))
                    Assert.Fail($"GPU difference {i}, p={pairs[i].p}, c={pairs[i].c}, bits={bits}, magnitude={read}");
            }
            TestContext.WriteLine($"GPU difference pairs={pairs.Count}, signed overflow={overflows}");
            // 同じカメラで同一領域を見る物体は原点差を共有する。
            var cells = new System.Collections.Generic.Dictionary<(BigInteger,BigInteger),uint>();
            var indices = new uint[pairs.Count];
            var local = new uint[3*pairs.Count];
            var origins = new uint[positions.Length];
            var views = new uint[cameras.Length];
            int shortCount = 0;
            for (int i=0; i<pairs.Count; ++i)
            {
                var key = (pairs[i].p >> 96, pairs[i].c);
                if (!cells.TryGetValue(key, out uint cell))
                {
                    cell = (uint)cells.Count;
                    cells.Add(key,cell);
                    System.Array.Copy(positions,6*i+3,origins,6*(int)cell+3,3);
                    System.Array.Copy(cameras,6*i,views,6*(int)cell,6);
                }
                indices[i] = cell;
                System.Array.Copy(positions,6*i,local,3*i,3);
                if (key.Item1 == (pairs[i].c >> 96)) shortCount++;
            }
            Assert.That(cells.Count, Is.LessThan(pairs.Count));
            Assert.That(shortCount, Is.InRange(1,pairs.Count-1));
            using var ids = new ComputeBuffer(indices.Length,sizeof(uint));
            using var offsets = new ComputeBuffer(6*cells.Count,sizeof(uint));
            ids.SetData(indices);
            int select = shader.FindKernel("SelectWidth");
            shader.SetBuffer(select,"Positions",p);
            shader.SetBuffer(select,"Cameras",c);
            shader.SetBuffer(select,"Differences",output);
            shader.Dispatch(select,(pairs.Count+63)/64,1,1);
            VerifyWords(true);
            p.SetData(origins);
            c.SetData(views);
            int prepare = shader.FindKernel("CellOrigins");
            shader.SetInt("CellCount",cells.Count);
            shader.SetBuffer(prepare,"Positions",p);
            shader.SetBuffer(prepare,"Cameras",c);
            shader.SetBuffer(prepare,"OriginOffsets",offsets);
            shader.Dispatch(prepare,(cells.Count+63)/64,1,1);
            using var locals = new ComputeBuffer(local.Length,sizeof(uint));
            locals.SetData(local);
            int add = shader.FindKernel("CellLocal");
            shader.SetBuffer(add,"Positions",locals);
            shader.SetBuffer(add,"CellIds",ids);
            shader.SetBuffer(add,"OriginOffsets",offsets);
            shader.SetBuffer(add,"Differences",output);
            // 前のカーネルの同じ結果を成功と誤認しない。
            System.Array.Fill(result,0xccccccccu);
            output.SetData(result);
            shader.Dispatch(add,(pairs.Count+63)/64,1,1);
            VerifyWords(false);
            TestContext.WriteLine($"GPU cells={cells.Count}, short={shortCount}");

            void VerifyWords(bool checkWidth)
            {
                output.GetData(result);
                for (int i=0; i<pairs.Count; ++i)
                {
                    var pair = pairs[i];
                    bool same = (pair.p >> 96) == (pair.c >> 96);
                    if (checkWidth && result[6*pairs.Count+i] != (same ? 1u : 0u))
                        Assert.Fail($"Width selection {i}");
                    var delta = pair.p-pair.c;
                    for (int j=0;j<6;++j)
                        if (result[6*i+j] != (uint)((delta >> (32*j)) & uint.MaxValue))
                            Assert.Fail($"Difference width={checkWidth}, pair={i}, word={j}");
                }
            }
        }

        private static void InvokeUpdate(Omni.Logical.Transform logical)
        {
            System.Reflection.MethodInfo update = typeof(Omni.Logical.Transform).GetMethod(
                "Update",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(update, Is.Not.Null, "LogicalTransform.Updateが見つかりません。");
            update.Invoke(logical, null);
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);

        private static Omni.Logical.Scalar Parse(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);

        private static Omni.Logical.Quaternion Rotation(quaternion value)
        {
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                    value.value.x, value.value.y, value.value.z, value.value.w,
                    out Omni.Logical.Quaternion result),
                Is.True);
            return result;
        }
    }
}
