using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>2組のRGBローブと表裏のQuad、異なる方向の実光源を持つ元資産のシーンです。</summary>
    public static class SixWayVerificationSceneBuilder
    {
        internal const string SceneRelativePath = "Fixtures/RenderingCoverage/SixWay.unity";

        public static string Build(string outputRoot = null)
        {
            string destination = (outputRoot ?? (OmniProductPaths.IsPackage ? "Assets/OmniVerification" : RenderingRegressionSceneBuilder.Root)).Replace('\\', '/').TrimEnd('/');
            if (!destination.StartsWith("Assets/", StringComparison.Ordinal) || destination.Contains("..") || destination.Contains(":"))
                throw new ArgumentException("Coverage output must be inside Assets.", nameof(outputRoot));
            string scenePath = destination + "/" + SceneRelativePath;
            Scene previousTarget = SceneManager.GetSceneByPath(scenePath);
            bool reload = previousTarget.IsValid() && previousTarget.isLoaded;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene loaded = SceneManager.GetSceneAt(i);
                if (loaded.isLoaded && string.IsNullOrEmpty(loaded.path)) throw new InvalidOperationException("Save the untitled scene before generating coverage assets.");
                if (loaded.isDirty && (reload || loaded.path == scenePath)) throw new InvalidOperationException("A loaded scene is dirty: " + loaded.path);
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Coverage generation requires Edit Mode.");
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            Scene active = SceneManager.GetActiveScene();
            LightmapsMode previousMode = LightmapSettings.lightmapsMode;
            LightmapData[] previousLightmaps = LightmapSettings.lightmaps.Select(m => m == null ? null : new LightmapData { lightmapColor = m.lightmapColor, lightmapDir = m.lightmapDir, shadowMask = m.shadowMask }).ToArray();
            Scene generated = default;
            try
            {
                string materials = destination + "/Generated/RenderingCoverage/SixWay";
                Folder(materials);
                Folder(Path.GetDirectoryName(scenePath).Replace('\\', '/'));
                string graphPath = RenderingRegressionSceneBuilder.Root + "/Fixtures/RenderingCoverage/SixWay.shadergraph";
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
                if (shader == null) throw new FileNotFoundException("Six-Way source Graph is missing.", graphPath);
                Material smoke = Material(materials + "/SixWay_Source.mat", shader, Color.white);
                smoke.SetTexture("_OmniCoverageRTB", Texture(materials + "/RightTopBack.asset", true));
                smoke.SetTexture("_OmniCoverageLBF", Texture(materials + "/LeftBottomFront.asset", false));
                EditorUtility.SetDirty(smoke);
                AssetDatabase.SaveAssetIfDirty(smoke);
                Material receiver = Material(materials + "/Receiver_Source.mat", Shader.Find("Universal Render Pipeline/Lit"), new Color(.35f,.35f,.35f,1f));
                string guid = AssetDatabase.AssetPathToGUID(scenePath);
                generated = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(generated);
                if (reload) EditorSceneManager.CloseScene(previousTarget, true);
                RenderSettings.skybox = null;
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.08f,.08f,.08f,1f);
                RenderSettings.reflectionIntensity = 0f;
                var root = new GameObject("Six-Way Lighting Coverage Fixture");
                root.AddComponent<Omni.Logical.Transform>();
                var cameraObject = Owner(root.transform,"Six-Way Coverage Camera",new Vector3(0,2,-9),Quaternion.LookRotation(new Vector3(0,-.5f,9)));
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.015f,.02f,.025f,1f);
                camera.nearClipPlane = .01f; camera.farClipPlane = 1000f;
                camera.allowHDR = true; camera.allowMSAA = false;
                camera.GetUniversalAdditionalCameraData().requiresDepthTexture = true;
                cameraObject.AddComponent<RadialCamera>().SetIdentityViewScale();
                RenderingRegressionSceneBuilder.InstallVerificationPipeline(camera);
                OmniVerificationSceneControlsEditorUtility.Install(camera);
                Primitive(root.transform,PrimitiveType.Quad,"Front Six-Way Lobes",new Vector3(-1.5f,1.5f,0),new Vector3(2.8f,2.8f,1),smoke);
                Primitive(root.transform,PrimitiveType.Quad,"Back Six-Way Lobes",new Vector3(1.5f,1.5f,0),new Vector3(2.8f,2.8f,1),smoke,Quaternion.Euler(0,180,0));
                Primitive(root.transform,PrimitiveType.Plane,"Six-Way Lit Ground",Vector3.zero,Vector3.one,receiver);
                Primitive(root.transform,PrimitiveType.Cube,"Six-Way Foreground Depth Witness",new Vector3(0,1.3f,-1.2f),new Vector3(.6f,1.6f,.6f),receiver);
                Light left = Light(root.transform,"Red Left Point",LightType.Point,new Vector3(-3,2,-2),Color.red,8f);
                Light right = Light(root.transform,"Blue Right Point",LightType.Point,new Vector3(3,2,-2),Color.blue,8f);
                left.range = right.range = 12f;
                Light top = Light(root.transform,"Green Top Directional",LightType.Directional,Vector3.zero,Color.green,.8f,Quaternion.Euler(55,-25,0));
                RenderSettings.sun = top;
                if (!EditorSceneManager.SaveScene(generated,scenePath)) throw new IOException(scenePath);
                if (!string.IsNullOrEmpty(guid) && AssetDatabase.AssetPathToGUID(scenePath) != guid) throw new IOException("Six-Way scene GUID changed.");
            }
            finally
            {
                try
                {
                    if (reload) EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else
                    {
                        if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
                        if (generated.IsValid() && generated.isLoaded) EditorSceneManager.CloseScene(generated,true);
                    }
                }
                finally { LightmapSettings.lightmapsMode = previousMode; LightmapSettings.lightmaps = previousLightmaps; }
            }
            return "Built Six-Way coverage: " + scenePath;
        }
        static GameObject Owner(Transform parent,string name,Vector3 position,Quaternion? rotation=null)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent,false); owner.transform.localPosition = position; owner.transform.localRotation=rotation??Quaternion.identity;
            owner.AddComponent<Omni.Logical.Transform>();
            return owner;
        }
        static GameObject Primitive(Transform parent,PrimitiveType type,string name,Vector3 position,Vector3 scale,Material material,Quaternion? rotation=null)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name; owner.transform.SetParent(parent,false); owner.transform.localPosition = position; owner.transform.localScale = scale; owner.transform.localRotation=rotation??Quaternion.identity;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.AddComponent<Omni.Logical.Transform>();
            owner.GetComponent<Renderer>().sharedMaterial = material;
            return owner;
        }
        static Light Light(Transform parent,string name,LightType type,Vector3 position,Color color,float intensity,Quaternion? rotation=null)
        {
            Light light = Owner(parent,name,position,rotation).AddComponent<Light>();
            light.type = type; light.color = color; light.intensity = intensity; light.shadows = LightShadows.Hard;
            return light;
        }
        static Material Material(string path,Shader shader,Color color)
        {
            if (shader == null) throw new InvalidOperationException("Coverage shader is missing.");
            var material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",color);
            return Save(path,material);
        }
        static Texture2D Texture(string path,bool positive)
        {
            const int size = 32;
            var texture = new Texture2D(size,size,TextureFormat.RGBA32,false,true) { name = Path.GetFileNameWithoutExtension(path),filterMode = FilterMode.Bilinear,wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size*size];
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                float u=(x+.5f)/size*2-1, v=(y+.5f)/size*2-1;
                float density=Mathf.Clamp01(1-u*u-v*v);
                float pattern=((x/4+y/4)&1)==0?1f:.7f;
                pixels[y*size+x]=positive?new Color(.9f*density*pattern,.6f*density,.2f*density,.8f*density):new Color(.15f*density,.4f*density*pattern,.9f*density,.8f*density);
            }
            texture.SetPixels(pixels); texture.Apply(false,false);
            return Save(path,texture);
        }
        static T Save<T>(string path,T fresh) where T:Object
        {
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing==null){AssetDatabase.CreateAsset(fresh,path);return fresh;}
            EditorUtility.CopySerialized(fresh,existing); Object.DestroyImmediate(fresh);
            EditorUtility.SetDirty(existing); AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }
        static void Folder(string path)
        {
            if(AssetDatabase.IsValidFolder(path))return;
            string parent=Path.GetDirectoryName(path).Replace('\\','/');
            Folder(parent); AssetDatabase.CreateFolder(parent,Path.GetFileName(path));
        }
    }
}
