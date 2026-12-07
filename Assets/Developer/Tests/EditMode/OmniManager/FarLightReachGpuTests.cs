using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 写像して描く Camera で、通常の far の上限(near との比 2^20)より遠くだけを照らす点光源が照らすこと(GPU で描いて数える)。
    /// far は光のためだけに比 2^22 まで広げる(RadialProjectionContract.MaxSafeLightFarNearRatio)。
    /// D05 の交点方式の枠(原点から 3.2×10^8 m)で、Camera の正面に点光源(範囲 3 km)を置き、その 2 km 奥の壁を照らす。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1642-logical-far-lights.md の未決事項 4。
    /// </summary>
    public sealed class FarLightReachGpuTests{
        private static Color32[] Render(Camera camera,RenderTexture target){
            camera.targetTexture=target;
            camera.Render();
            camera.Render();
            var previous=RenderTexture.active;
            RenderTexture.active=target;
            var read=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false,false);
            read.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            read.Apply();
            RenderTexture.active=previous;
            camera.targetTexture=null;
            Color32[] pixels=read.GetPixels32();
            UnityEngine.Object.DestroyImmediate(read);
            return pixels;
        }

        private static int Diff(Color32[] a,Color32[] b){
            int count=0;
            for(int i=0;i<a.Length;i++){
                int d=Math.Abs(a[i].r-b[i].r)+Math.Abs(a[i].g-b[i].g)+Math.Abs(a[i].b-b[i].b);
                if(d>30) count++;
            }
            return count;
        }

        [Test, Category("GPU")]
        public void 通常のfarの上限より遠い点光源も照らす([Values(5000.0f,50000.0f)] float distance){
            var setup=UnityEditor.SceneManagement.EditorSceneManager.GetSceneManagerSetup();
            GameObject lightObject=null,wall=null;
            RenderTexture target=null;
            Camera camera=null;
            Rect rect=default;
            try{
                string[] found=UnityEditor.AssetDatabase.FindAssets("D05_LongTriangleBrg t:Scene");
                Assert.That(found.Length,Is.EqualTo(1));
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(UnityEditor.AssetDatabase.GUIDToAssetPath(found[0]),
                    UnityEditor.SceneManagement.OpenSceneMode.Single);
                foreach(Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
                    if(c.name=="D05 Camera") camera=c;
                Assert.That(camera!=null,Is.True,"D05 Camera");
                Transform frame=camera.transform.parent;
                Material material=null;
                foreach(MeshRenderer r in frame.GetComponentsInChildren<MeshRenderer>())
                    if(r.sharedMaterial!=null){ material=r.sharedMaterial; break; }
                Assert.That(material!=null,Is.True,"material");
                target=new RenderTexture(640,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                rect=camera.rect;
                camera.rect=new Rect(0,0,1,1);

                const float range=3000f,behind=2000f;
                wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(wall.GetComponent<Collider>());
                wall.transform.SetParent(frame,false);
                wall.transform.localPosition=new Vector3(0f,1.7f,distance+behind);
                wall.transform.localScale=new Vector3(0.4f*(distance+behind),0.4f*(distance+behind),10f);
                wall.GetComponent<MeshRenderer>().sharedMaterial=material;
                wall.GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
                Color32[] dark=Render(camera,target);

                lightObject=new GameObject("Far Point (test)");
                lightObject.transform.SetParent(frame,false);
                lightObject.transform.localPosition=new Vector3(0f,1.7f,distance);
                Light light=lightObject.AddComponent<Light>();
                light.type=LightType.Point;
                light.range=range;
                light.intensity=4.0e7f;
                light.color=Color.white;
                Color32[] lit=Render(camera,target);

                float reach=Omni.RadialGlobalRenderSystem.MaxPositionalLightFar(camera,camera.GetComponent<Omni.RadialCamera>());
                int changed=Diff(dark,lit);
                TestContext.WriteLine($"distance={distance} reach={reach} changed={changed}");
                Assert.That(distance+range,Is.LessThan(reach),"この試験の光は、光用の上限で届く範囲にある");
                Assert.That(changed,Is.GreaterThan(100),"照らされた画素");
                Assert.That(changed,Is.LessThan(dark.Length/4),"照らされた所以外は崩れない");
            }finally{
                if(camera!=null) camera.rect=rect;
                if(lightObject!=null) UnityEngine.Object.DestroyImmediate(lightObject);
                if(wall!=null) UnityEngine.Object.DestroyImmediate(wall);
                if(target!=null) UnityEngine.Object.DestroyImmediate(target);
                if(setup!=null&&setup.Length>0) UnityEditor.SceneManagement.EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }
    }
}
