using NUnit.Framework;
using UnityEngine;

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
