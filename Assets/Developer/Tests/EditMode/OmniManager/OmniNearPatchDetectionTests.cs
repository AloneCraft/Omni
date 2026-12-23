using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 長い三角形を持つ物の判定(<see cref="Omni.OmniNearPatchSystem.NeedsPatch"/>)と、部品の三角形の保存(<see cref="Omni.OmniNearPatch.Bake"/>)。
    /// Inspector の自動付与と実行時の警告は、この判定を使う。
    /// </summary>
    public sealed class OmniNearPatchDetectionTests{
        private static (GameObject owner,MeshFilter filter) Cube(double scaleY){
            var owner=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            var logical=owner.AddComponent<Omni.Logical.Transform>();
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1.0,out var one),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(scaleY,out var y),Is.True);
            logical.LocalScale=new Omni.Logical.Vector3(one,y,one);
            logical.SyncUnityTransform();
            return (owner,owner.GetComponent<MeshFilter>());
        }

        [Test, Category("Unit")]
        public void 倍率で長い辺を持つ物だけが対象になる(){
            (GameObject small,MeshFilter smallFilter)=Cube(1.0e3);
            (GameObject large,MeshFilter largeFilter)=Cube(1.0e9);
            try{
                Assert.That(Omni.OmniNearPatchSystem.NeedsPatch(smallFilter),Is.False);
                Assert.That(Omni.OmniNearPatchSystem.NeedsPatch(largeFilter),Is.True);
            }finally{
                Object.DestroyImmediate(small);
                Object.DestroyImmediate(large);
            }
        }

        /// <summary>
        /// 設定漏れの検査は、物が多くても 1 回の呼び出しで全部を調べない。途中で消えた物は飛ばし、一巡した時に警告を 1 回だけ出す。
        /// </summary>
        [Test, Category("Unit")]
        public void 設定漏れの検査は少しずつ進み警告は一回だけ出る(){
            const System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            System.Reflection.FieldInfo Field(string name){
                System.Reflection.FieldInfo field=typeof(Omni.OmniNearPatchSystem).GetField(name,Flags);
                Assert.That(field!=null,Is.True,name);
                return field;
            }
            System.Reflection.FieldInfo reported=Field("s_MissingReported"),scan=Field("s_MissingScan"),next=Field("s_MissingScanNext");
            System.Reflection.FieldInfo count=Field("s_MissingCount"),first=Field("s_MissingFirst");
            object savedReported=reported.GetValue(null);
            (GameObject small,MeshFilter smallFilter)=Cube(1.0e3);
            (GameObject large,MeshFilter largeFilter)=Cube(1.0e9);
            (GameObject lost,MeshFilter lostFilter)=Cube(1.0e9);
            Object.DestroyImmediate(lost);
            try{
                var list=new MeshFilter[5000];
                System.Array.Fill(list,smallFilter);
                list[0]=lostFilter;
                list[list.Length-1]=largeFilter;
                reported.SetValue(null,false);
                scan.SetValue(null,list);
                next.SetValue(null,0);
                count.SetValue(null,0);
                first.SetValue(null,null);
                ((System.Collections.Generic.List<string>)Field("s_MissingNames").GetValue(null)).Clear();

                Omni.OmniNearPatchSystem.Prepare(null);
                Assert.That((int)next.GetValue(null),Is.InRange(16,list.Length-1),"1 回の呼び出しで全部は調べない");
                Assert.That((bool)reported.GetValue(null),Is.False);

                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,new System.Text.RegularExpressions.Regex("^1 .*OmniNearPatch"));
                for(int i=0;i<list.Length&&!(bool)reported.GetValue(null);i++) Omni.OmniNearPatchSystem.Prepare(null);
                Assert.That((bool)reported.GetValue(null),Is.True,"一巡して警告を出す");
                Assert.That((int)count.GetValue(null),Is.EqualTo(1),"消えた物と短い物は数えない");
                Assert.That(scan.GetValue(null)==null,Is.True,"調べ終わったら一覧を手放す");
                Omni.OmniNearPatchSystem.Prepare(null);
                Assert.That(scan.GetValue(null)==null,Is.True,"警告の後は調べない");
            }finally{
                scan.SetValue(null,null);
                first.SetValue(null,null);
                reported.SetValue(null,savedReported);
                Object.DestroyImmediate(small);
                Object.DestroyImmediate(large);
            }
        }

        [Test, Category("Unit")]
        public void PatchFollowsSourceSceneAcrossMoves()
        {
            Scene first = EditorSceneManager.NewPreviewScene();
            Scene second = EditorSceneManager.NewPreviewScene();
            (GameObject pillar, MeshFilter _) = Cube(1e9);
            var cameraOwner = new GameObject("Near Patch Camera (scene ownership)");
            try
            {
                SceneManager.MoveGameObjectToScene(pillar, first);
                pillar.AddComponent<Omni.OmniNearPatch>();
                var camera = cameraOwner.AddComponent<Camera>();
                camera.enabled = false;
                var logical = cameraOwner.AddComponent<Omni.Logical.Transform>();
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                    new Unity.Mathematics.float3(0f, 0f, -5f), out var position), Is.True);
                logical.LocalPosition = position;
                logical.SyncUnityTransform();
                Renderer proxy = PrepareFor(pillar, camera);
                Assert.That(proxy.gameObject.scene, Is.EqualTo(first));

                SceneManager.MoveGameObjectToScene(pillar, second);
                Assert.That(PrepareFor(pillar, camera).gameObject.scene, Is.EqualTo(second));
            }
            finally
            {
                Object.DestroyImmediate(pillar);
                Object.DestroyImmediate(cameraOwner);
                EditorSceneManager.ClosePreviewScene(second);
                EditorSceneManager.ClosePreviewScene(first);
            }
        }

        /// <summary>
        /// Logical の姿勢を持たない Scene View のカメラでも、描く時と同じ Logical の視点(Scene View の文脈)で Patch を作る
        /// (Game View・Scene View で同じ空間の約束を満たす)。
        /// </summary>
        [Test, Category("Unit")]
        public void SceneViewのカメラはSceneViewの論理の視点を使う(){
            var owner=new GameObject("Scene View Camera (test)");
            var camera=owner.AddComponent<Camera>();
            camera.enabled=false;
            owner.transform.position=new Vector3(1f,2f,3f);
            var previous=Omni.RadialGlobalRenderSystem.SceneViewContextProvider;
            try{
                Assert.That(Omni.Logical.Scalar.TryFromDouble(3.2e8,out var far),Is.True);
                var pivot=new Omni.Logical.Position3(new Omni.Logical.Vector3(far,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero));
                Omni.RadialGlobalRenderSystem.SceneViewContextProvider=c=>c==camera
                    ?new Omni.Logical.SceneViewRenderContext(pivot,Vector3.zero,false)
                    :Omni.Logical.SceneViewRenderContext.None;
                Assert.That(Omni.RadialGlobalRenderSystem.TryResolveNearPatchEye(camera,out Omni.Logical.Position3 eye),Is.True);
                bool okX=eye.Value.X.TryToDouble(out double x);
                bool okY=eye.Value.Y.TryToDouble(out double y);
                Assert.That(okX&&okY,Is.True);
                Assert.That(x,Is.EqualTo(3.2e8+1.0).Within(1e-6));
                Assert.That(y,Is.EqualTo(2.0).Within(1e-6));
            }finally{
                Omni.RadialGlobalRenderSystem.SceneViewContextProvider=previous;
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 視点の近くに作った Patch は、選択の候補に入り、当たった時は元の物として選ばれる(Patch は隠れた物)。
        /// </summary>
        [Test, Category("Unit")]
        public void Patchは選択で元の物として扱われる(){
            (GameObject pillar,MeshFilter _)=Cube(1.0e9);
            var cameraOwner=new GameObject("Near Patch Camera (test)");
            try{
                pillar.AddComponent<Omni.OmniNearPatch>();
                var camera=cameraOwner.AddComponent<Camera>();
                camera.enabled=false;
                var logical=cameraOwner.AddComponent<Omni.Logical.Transform>();
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(new Unity.Mathematics.float3(0f,0f,-5f),out var position),Is.True);
                logical.LocalPosition=position;
                logical.SyncUnityTransform();

                Omni.OmniNearPatchSystem.Prepare(camera);

                Renderer patch=null;
                foreach(Renderer r in Omni.OmniNearPatch.PatchRenderers) patch=r;
                Assert.That(patch!=null,Is.True,"Patch が作られる");
                Assert.That(patch.enabled,Is.True,"視点の近くに切り出す部分がある");
                Assert.That(Omni.OmniNearPatch.TryGetPatchOwner(patch,out GameObject owner),Is.True);
                Assert.That(owner==pillar,Is.True,"元の物");
                var candidates=new System.Collections.Generic.List<Renderer>();
                Omni.Editor.Overlay.OmniSelfCenteredRadialGpuPicker.CollectAuthoringPickCandidatesForTesting(candidates);
                Assert.That(candidates.Contains(patch),Is.True,"選択の候補に入る");
            }finally{
                Object.DestroyImmediate(pillar);
                Object.DestroyImmediate(cameraOwner);
            }
        }

        /// <summary>
        /// 元の MeshRenderer を無効にした物は、視点の近くの Patch も描かない。元の物を隠したのに切り出した部分だけが残らない。
        /// 元を有効に戻すと、次の準備で Patch も描かれる。
        /// </summary>
        [Test, Category("Unit")]
        public void 元のRendererを無効にするとPatchも描かない(){
            (GameObject pillar,MeshFilter _)=Cube(1.0e9);
            var cameraOwner=new GameObject("Near Patch Camera (test)");
            try{
                pillar.AddComponent<Omni.OmniNearPatch>();
                var camera=cameraOwner.AddComponent<Camera>();
                camera.enabled=false;
                var logical=cameraOwner.AddComponent<Omni.Logical.Transform>();
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(new Unity.Mathematics.float3(0f,0f,-5f),out var position),Is.True);
                logical.LocalPosition=position;
                logical.SyncUnityTransform();

                Omni.OmniNearPatchSystem.Prepare(camera);
                Renderer patch=null;
                foreach(Renderer r in Omni.OmniNearPatch.PatchRenderers)
                    if(Omni.OmniNearPatch.TryGetPatchOwner(r,out GameObject o)&&o==pillar) patch=r;
                Assert.That(patch!=null,Is.True,"Patch が作られる");
                Assert.That(patch.enabled,Is.True,"元が有効なら Patch を描く");

                var source=pillar.GetComponent<MeshRenderer>();
                source.enabled=false;
                Omni.OmniNearPatchSystem.Prepare(camera);
                Assert.That(patch.enabled,Is.False,"元の Renderer が無効なら Patch も描かない");

                source.enabled=true;
                Omni.OmniNearPatchSystem.Prepare(camera);
                Assert.That(patch.enabled,Is.True,"元を有効に戻すと Patch も描く");
            }finally{
                Object.DestroyImmediate(pillar);
                Object.DestroyImmediate(cameraOwner);
            }
        }

        [TestCase("Shader")]
        [TestCase("Color")]
        [TestCase("SecondSlot")]
        [TestCase("ShadowCasting")]
        public void PreparedPatchUsesCurrentSource(string change)
        {
            (GameObject pillar, _) = Cube(1e9);
            var cameraA = new GameObject("Patch A");
            var cameraB = new GameObject("Patch B");
            var source = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var other = new Material(source);
            try
            {
                Camera a = PatchCamera(cameraA, new Vector3(0, 0, -5));
                Camera b = PatchCamera(cameraB, new Vector3(0, 32, -9));
                var owner = pillar.GetComponent<MeshRenderer>();
                source.SetColor("_BaseColor", Color.red);
                other.SetColor("_BaseColor", Color.green);
                owner.sharedMaterials = new[] { source, source };
                pillar.AddComponent<Omni.OmniNearPatch>();
                Renderer patch = PrepareFor(pillar, a);
                var mesh = patch.GetComponent<MeshFilter>().sharedMesh;
                Vector3[] firstA = mesh.vertices;
                Assert.That(firstA, Is.Not.Empty);
                Assert.That(patch.sharedMaterial.GetColor("_BaseColor"), Is.EqualTo(Color.red));
                PrepareFor(pillar, b);
                Assert.That(mesh.vertices, Is.Not.EqualTo(firstA), "視点 B で別の部分が切り出される");
                PrepareFor(pillar, a);
                Assert.That(mesh.vertices, Is.EqualTo(firstA), "A → B → A で同じ幾何に戻る");

                switch (change)
                {
                    case "Shader":
                        source.shader = Shader.Find("Universal Render Pipeline/Lit");
                        break;
                    case "Color":
                        source.SetColor("_BaseColor", Color.green);
                        break;
                    case "SecondSlot":
                        owner.sharedMaterials = new[] { source, other };
                        break;
                    case "ShadowCasting":
                        owner.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        break;
                }

                PrepareFor(pillar, a);
                Material bound = patch.sharedMaterials[1];
                string expected = change == "Shader" ? "Lit" : "Unlit";
                Assert.That(bound.shader.name, Is.EqualTo("Omni/Radial/com.unity.render-pipelines.universal/Shaders/" + expected));
                Assert.That(bound.GetColor("_BaseColor"), Is.EqualTo(owner.sharedMaterials[1].GetColor("_BaseColor")));
                Assert.That(patch.shadowCastingMode, Is.EqualTo(owner.shadowCastingMode));
            }
            finally
            {
                Object.DestroyImmediate(pillar);
                Object.DestroyImmediate(cameraA);
                Object.DestroyImmediate(cameraB);
                Object.DestroyImmediate(other);
                Object.DestroyImmediate(source);
            }
        }

        private static Camera PatchCamera(GameObject owner, Vector3 position)
        {
            Camera camera = owner.AddComponent<Camera>();
            camera.enabled = false;
            var logical = owner.AddComponent<Omni.Logical.Transform>();
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(position, out var value), Is.True);
            logical.LocalPosition = value;
            logical.SyncUnityTransform();
            return camera;
        }

        [Test]
        public void NearPatchCameraDrawMatchesFreshMaterialAfterColorChange()
        {
            (GameObject pillar, _) = Cube(1e9);
            var first = new GameObject("Patch image A");
            var second = new GameObject("Patch image B");
            var source = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var fresh = new Material(source);
            var target = RenderTexture.GetTemporary(128, 128, 24);
            var directory = System.IO.Path.Combine("TestResults", "NearPatchOrder",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            var originalTarget = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            // 描画の途中で資産の取り込みが起きると、印のない試験用の物は「未使用」として破棄される。
            source.hideFlags = fresh.hideFlags = image.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                System.IO.Directory.CreateDirectory(directory);
                pillar.layer = 30;
                Camera a = PatchCamera(first, new Vector3(0, 0, -5));
                Camera b = PatchCamera(second, new Vector3(1, 32, -8));
                foreach (Camera camera in new[] { a, b })
                {
                    camera.targetTexture = target;
                    camera.cullingMask = 1 << pillar.layer;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                }
                var renderer = pillar.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = source;
                // 元の柱の画素が代理の材質不一致を覆わないようにする。
                renderer.forceRenderingOff = true;
                pillar.AddComponent<Omni.OmniNearPatch>();
                source.SetColor("_BaseColor", Color.red);
                fresh.SetColor("_BaseColor", Color.green);

                Color32[] Capture(Camera camera, string name)
                {
                    PrepareFor(pillar, camera);
                    camera.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    image.Apply();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(directory, name + ".png"), image.EncodeToPNG());
                    return image.GetPixels32();
                }

                var red = Capture(a, "A-red");
                source.SetColor("_BaseColor", Color.green);
                var warm = Capture(a, "A-green");
                var offset = Capture(b, "B-green");
                var returned = Capture(a, "A-green-return");
                renderer.sharedMaterial = fresh;
                var cold = Capture(a, "A-green-fresh");
                Shader standard = source.shader;
                source.shader = Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit");
                renderer.sharedMaterial = source;
                var direct = Capture(a, "A-radial-material");
                source.shader = standard;
                var restored = Capture(a, "A-standard-material-return");
                int redCount = System.Array.FindAll(red, p => p.r > 128 && p.g < 64).Length;
                int greenCount = System.Array.FindAll(cold, p => p.g > 128 && p.r < 64).Length;
                int changed = 0, order = 0, differentView = 0, shaderOrder = 0;
                for (int i = 0; i < cold.Length; i++)
                {
                    if (!warm[i].Equals(cold[i])) changed++;
                    if (!returned[i].Equals(warm[i])) order++;
                    if (!returned[i].Equals(offset[i])) differentView++;
                    if (!direct[i].Equals(cold[i]) || !restored[i].Equals(cold[i])) shaderOrder++;
                }
                string counts = $"play={Application.isPlaying}, red={redCount}, greenControl={greenCount}, warmVsCold={changed}, AafterB={order}, AvsB={differentView}, shaderOrder={shaderOrder}";
                System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "counts.txt"), counts);
                TestContext.WriteLine(directory + " " + counts);
                Assert.That(redCount, Is.GreaterThan(100), counts);
                Assert.That(greenCount, Is.GreaterThan(100), counts);
                Assert.That(differentView, Is.GreaterThan(100), counts);
                Assert.That(changed, Is.Zero, counts);
                Assert.That(order, Is.Zero, counts);
                Assert.That(shaderOrder, Is.Zero, counts);
            }
            finally
            {
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
                Object.DestroyImmediate(pillar);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(fresh);
                RenderTexture.active = originalTarget;
                Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator PlayModePatchDrawMatchesEditModeContract()
        {
            Assert.That(UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene, Is.Null);
            Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path, Is.Empty,
                "Unity Test Framework の一時シーンで実行する");
            yield return new UnityEngine.TestTools.EnterPlayMode();
            NearPatchCameraDrawMatchesFreshMaterialAfterColorChange();
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        [UnityEngine.TestTools.UnityTearDown]
        public System.Collections.IEnumerator LeavePlayAfterPatchTest()
        {
            if (Application.isPlaying && TestContext.CurrentContext.Test.MethodName == nameof(PlayModePatchDrawMatchesEditModeContract))
                yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        private static Renderer PrepareFor(GameObject pillar, Camera camera)
        {
            Omni.OmniNearPatchSystem.Prepare(camera);
            foreach (Renderer renderer in Omni.OmniNearPatch.PatchRenderers)
                if (Omni.OmniNearPatch.TryGetPatchOwner(renderer, out GameObject owner) && owner == pillar)
                {
                    Assert.That(renderer.enabled, Is.True);
                    return renderer;
                }
            throw new AssertionException("柱の近傍パッチが生成されていません。");
        }

        [Test, Category("Unit")]
        public void 部品は三角形を写して保存する(){
            (GameObject owner,MeshFilter _)=Cube(1.0e9);
            try{
                var patch=owner.AddComponent<Omni.OmniNearPatch>();
                Assert.That(patch.IsBaked,Is.True);
                Assert.That(patch.TriangleCount,Is.EqualTo(12));
            }finally{
                Object.DestroyImmediate(owner);
            }
        }
    }
}
