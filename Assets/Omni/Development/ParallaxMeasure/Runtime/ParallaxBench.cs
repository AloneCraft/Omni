using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ParallaxMeasure{
    /// <summary>
    /// 視差の測定台。地面(ParallaxGround 材質)・camera・Analytic パスの描画をまとめ、
    ///   RenderGeometry : 視差で動いた座標を GPU で求めて float で読む(正確な値。画像の量子化なし)
    ///   RenderAnalytic : Analytic パスのシェード色
    ///   CaptureCamera  : URP の camera が地面メッシュを描いた絵(8 bit。目で見る絵と同じ経路)
    /// を返す。同期の ReadPixels を使うので、毎フレーム使うものではない(測定の瞬間だけ)。
    /// </summary>
    public sealed class ParallaxBench:IDisposable{
        public const string ShaderName="Omni/Development/ParallaxGround";
        public static readonly Color BackgroundColor=new Color(0.05f,0.05f,0.05f,1f);

        readonly bool ownsObjects;
        readonly GameObject groundObject;
        readonly GameObject cameraObject;
        public Material Material{get;}
        public Camera Camera{get;}
        /// <summary>地面の面の高さ(y)。</summary>
        public float PlaneY=>0f;

        ParallaxBench(Material material,Camera camera,GameObject ground,GameObject cameraObject,bool owns){
            Material=material;Camera=camera;groundObject=ground;this.cameraObject=cameraObject;ownsObjects=owns;
        }

        /// <summary>
        /// 保存しない一時の測定台を作る。他の Scene の物が写り込まないよう、地面は指定の layer だけに置き、camera はその layer だけを描く。
        /// </summary>
        public static ParallaxBench CreateTemporary(int layer){
            Shader shader=Shader.Find(ShaderName);
            if(shader==null){throw new InvalidOperationException("Shader not found: "+ShaderName);}
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            var ground=new GameObject("ParallaxBench.Ground"){hideFlags=HideFlags.HideAndDontSave,layer=layer};
            ground.AddComponent<MeshFilter>().sharedMesh=CreateGroundMesh();
            ground.AddComponent<MeshRenderer>().sharedMaterial=material;
            var cameraObject=new GameObject("ParallaxBench.Camera"){hideFlags=HideFlags.HideAndDontSave};
            var camera=cameraObject.AddComponent<Camera>();
            Configure(camera,layer);
            return new ParallaxBench(material,camera,ground,cameraObject,true);
        }

        /// <summary>Scene にある地面の材質と camera を使う(Scene の HUD から測る用)。camera の設定は変えない。</summary>
        public static ParallaxBench Adopt(Material material,Camera camera){
            return new ParallaxBench(material,camera,null,null,false);
        }

        static void Configure(Camera camera,int layer){
            camera.enabled=false;
            camera.cullingMask=1<<layer;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=BackgroundColor;
            camera.allowHDR=false;
            camera.allowMSAA=false;
            camera.nearClipPlane=0.02f;
            camera.farClipPlane=1000f;
        }

        /// <summary>一辺 400 m の水平な四角(y = 0、x は ±200 m、z は -50〜350 m)。</summary>
        public static Mesh CreateGroundMesh(){
            var mesh=new Mesh{name="ParallaxGround",hideFlags=HideFlags.HideAndDontSave};
            mesh.vertices=new[]{new Vector3(-200,0,-50),new Vector3(200,0,-50),new Vector3(-200,0,350),new Vector3(200,0,350)};
            mesh.triangles=new[]{0,2,1,2,3,1};
            mesh.normals=new[]{Vector3.up,Vector3.up,Vector3.up,Vector3.up};
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Apply(in ParallaxSettings s){
            Material.SetFloat("_PGMode",(float)s.mode);
            Material.SetFloat("_PGHeightScale",s.heightScale);
            Material.SetFloat("_PGRefLevel",s.refLevel);
            Material.SetFloat("_PGMinEyeUp",s.minEyeUp);
            Material.SetFloat("_PGMaxSteps",s.maxSteps);
            Material.SetFloat("_PGPlaneY",PlaneY);
        }

        public void SetPose(in ViewPose pose){
            Transform t=Camera.transform;
            t.position=pose.position;
            t.rotation=Quaternion.LookRotation(pose.forward,pose.up);
            Camera.fieldOfView=pose.verticalFovDegrees;
            Camera.aspect=pose.Aspect;
            Material.SetVector("_PGCamPos",pose.position);
            Material.SetVector("_PGCamRight",pose.Right);
            Material.SetVector("_PGCamUp",pose.up);
            Material.SetVector("_PGCamFwd",pose.forward);
            Material.SetVector("_PGProj",new Vector4(pose.TanHalfFov,pose.Aspect,pose.PixelAngle,0f));
            Material.SetColor("_PGBackground",BackgroundColor);
        }

        /// <summary>視差で動いた座標 - 面の座標(x, y)、目から面の交点までの距離(z)、面なら 1(w) を、画素ごとに RGBA float で返す。</summary>
        public float[] RenderGeometry(in ViewPose pose){
            SetPose(pose);
            Material.SetFloat("_PGOutput",1f);
            return BlitFloat(pose.width,pose.height);
        }

        /// <summary>Analytic パスのシェード色(RGBA float)。</summary>
        public float[] RenderAnalytic(in ViewPose pose){
            SetPose(pose);
            Material.SetFloat("_PGOutput",0f);
            return BlitFloat(pose.width,pose.height);
        }

        float[] BlitFloat(int width,int height){
            var rt=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            RenderTexture previous=RenderTexture.active;
            try{
                rt.filterMode=FilterMode.Point;
                int pass=Material.FindPass("Analytic");
                if(pass<0){throw new InvalidOperationException("Pass not found: Analytic");}
                Graphics.Blit(null,rt,Material,pass);
                RenderTexture.active=rt;
                var tex=new Texture2D(width,height,TextureFormat.RGBAFloat,false,true);
                tex.ReadPixels(new Rect(0,0,width,height),0,0);
                tex.Apply();
                float[] data=tex.GetPixelData<float>(0).ToArray();
                UnityEngine.Object.DestroyImmediate(tex);
                return data;
            }finally{
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>URP の camera が地面メッシュを描いた絵(8 bit、Linear)。camera の targetTexture は一時的に差し替えて戻す。</summary>
        public Color32[] CaptureCamera(in ViewPose pose){
            SetPose(pose);
            RenderTexture target=RenderTexture.GetTemporary(pose.width,pose.height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear,1);
            RenderTexture previous=RenderTexture.active;
            RenderTexture oldTarget=Camera.targetTexture;
            bool wasEnabled=Camera.enabled;
            try{
                // 無効の camera には StandardRequest が描かないので、描く間だけ有効にする(targetTexture があるので画面には出ない)。
                Camera.enabled=true;
                Camera.targetTexture=target;
                var request=new RenderPipeline.StandardRequest{destination=target};
                if(RenderPipeline.SupportsRenderRequest(Camera,request)){
                    RenderPipeline.SubmitRenderRequest(Camera,request);
                }else{
                    Camera.Render();
                }
                RenderTexture.active=target;
                var tex=new Texture2D(pose.width,pose.height,TextureFormat.RGBA32,false,true);
                tex.ReadPixels(new Rect(0,0,pose.width,pose.height),0,0);
                tex.Apply();
                Color32[] pixels=tex.GetPixels32();
                UnityEngine.Object.DestroyImmediate(tex);
                return pixels;
            }finally{
                Camera.targetTexture=oldTarget;
                Camera.enabled=wasEnabled;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        public static Texture2D ToTexture(Color32[] pixels,int width,int height){
            var tex=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        public void Dispose(){
            if(!ownsObjects){return;}
            if(groundObject!=null){
                var filter=groundObject.GetComponent<MeshFilter>();
                if(filter!=null&&filter.sharedMesh!=null){UnityEngine.Object.DestroyImmediate(filter.sharedMesh);}
                UnityEngine.Object.DestroyImmediate(groundObject);
            }
            if(cameraObject!=null){UnityEngine.Object.DestroyImmediate(cameraObject);}
            if(Material!=null){UnityEngine.Object.DestroyImmediate(Material);}
        }
    }
}
