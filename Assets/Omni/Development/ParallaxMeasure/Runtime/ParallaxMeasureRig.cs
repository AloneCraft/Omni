using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ParallaxMeasure{
    /// <summary>
    /// 視差の測定 Scene の操作と HUD。目の高さ(0.1〜2 m)・方式(Off / Single / Pom)・高さ場の厚みの倍率を切り替え、
    /// 「測定」で今の視点を <see cref="ParallaxSweep"/> にかける。camera は地面の点 (0, 0, lookDistance) を見続ける。
    /// 操作: 1〜5 で目の高さ、M で方式、R で厚みの倍率、←→ で目を横へ、↑↓ で見る点の距離、T で測定、H で HUD の表示。
    /// </summary>
    [ExecuteAlways]
    public sealed class ParallaxMeasureRig:MonoBehaviour{
        public static readonly float[] EyeHeights={0.1f,0.2f,0.5f,1f,2f};
        public static readonly float[] ReliefMultipliers={1f,4f,10f};
        public const float DefaultLookDistance=4f;
        public const float DefaultFov=60f;
        /// <summary>Single の仰角の下限(sin)。以前 E2LunarSurface で試した値。</summary>
        public const float SingleMinEyeUp=0.1f;
        public const float PomMinEyeUp=0.02f;

        public Camera Camera;
        public Renderer Ground;
        public int EyeIndex=3;
        public ParallaxMode Mode=ParallaxMode.Off;
        public int ReliefIndex;
        public float LookDistance=DefaultLookDistance;
        public float Lateral;
        [Tooltip("目に見える変化を確かめるための太陽の向き(地面の点から太陽へ)。")]
        public Vector3 SunDirection=new Vector3(0.5f,0.4f,0.3f);

        Material material;
        string lastReport="(T か「測定」で、今の視点を測ります)";
        Vector2 scroll;
        bool hud=true;
        bool measuring;

        public float EyeHeight=>EyeHeights[Mathf.Clamp(EyeIndex,0,EyeHeights.Length-1)];
        public Material GroundMaterial=>material;
        public ParallaxSettings Settings{get{
            var s=ParallaxSettings.Default;
            s.heightScale*=ReliefMultipliers[Mathf.Clamp(ReliefIndex,0,ReliefMultipliers.Length-1)];
            s.mode=Mode;
            s.minEyeUp=Mode==ParallaxMode.Single?SingleMinEyeUp:PomMinEyeUp;
            return s;
        }}

        void OnEnable(){EnsureMaterial();Apply();}

        void OnDisable(){
            if(material!=null){
                if(Application.isPlaying){Destroy(material);}else{DestroyImmediate(material);}
                material=null;
            }
        }

        /// <summary>
        /// Play 中だけ、地面の材質を複製して使う(材質の資産を書き換えない)。Edit Mode では差し替えない(Scene の保存に実行時の複製が入るのを防ぐ)。
        /// </summary>
        void EnsureMaterial(){
            if(!Application.isPlaying||material!=null||Ground==null){return;}
            Material source=Ground.sharedMaterial;
            if(source==null){return;}
            material=new Material(source){hideFlags=HideFlags.HideAndDontSave};
            Ground.sharedMaterial=material;
        }

        public ViewPose Pose(int width,int height)=>ViewPose.Looking(EyeHeight,Lateral,LookDistance,DefaultFov,width,height);

        void ApplyToMaterial(Material target){
            ParallaxSettings s=Settings;
            target.SetFloat("_PGMode",(float)s.mode);
            target.SetFloat("_PGHeightScale",s.heightScale);
            target.SetFloat("_PGRefLevel",s.refLevel);
            target.SetFloat("_PGMinEyeUp",s.minEyeUp);
            target.SetFloat("_PGMaxSteps",s.maxSteps);
            target.SetFloat("_PGPlaneY",0f);
            target.SetVector("_PGSunDir",SunDirection);
        }

        /// <summary>今の設定を camera(Edit Mode でも)と材質(Play 中だけ)へ反映する。</summary>
        public void Apply(){
            EnsureMaterial();
            if(Camera==null){return;}
            if(material!=null){ApplyToMaterial(material);}
            ViewPose pose=Pose(Mathf.Max(Screen.width,16),Mathf.Max(Screen.height,16));
            Camera.transform.SetPositionAndRotation(pose.position,Quaternion.LookRotation(pose.forward,pose.up));
            Camera.fieldOfView=DefaultFov;
            Camera.nearClipPlane=0.02f;
        }

        void Update(){
            if(!Application.isPlaying){return;}
            Keyboard k=Keyboard.current;
            if(k!=null){
                if(k.digit1Key.wasPressedThisFrame){EyeIndex=0;}
                if(k.digit2Key.wasPressedThisFrame){EyeIndex=1;}
                if(k.digit3Key.wasPressedThisFrame){EyeIndex=2;}
                if(k.digit4Key.wasPressedThisFrame){EyeIndex=3;}
                if(k.digit5Key.wasPressedThisFrame){EyeIndex=4;}
                if(k.mKey.wasPressedThisFrame){Mode=(ParallaxMode)(((int)Mode+1)%3);}
                if(k.rKey.wasPressedThisFrame){ReliefIndex=(ReliefIndex+1)%ReliefMultipliers.Length;}
                if(k.hKey.wasPressedThisFrame){hud=!hud;}
                if(k.leftArrowKey.isPressed){Lateral-=0.5f*Time.deltaTime;}
                if(k.rightArrowKey.isPressed){Lateral+=0.5f*Time.deltaTime;}
                if(k.upArrowKey.isPressed){LookDistance=Mathf.Min(LookDistance+2f*Time.deltaTime,40f);}
                if(k.downArrowKey.isPressed){LookDistance=Mathf.Max(LookDistance-2f*Time.deltaTime,0.5f);}
                if(k.tKey.wasPressedThisFrame){Measure();}
            }
            Apply();
        }

        /// <summary>今の視点(目の高さ・厚みの倍率)で、Single と Pom を Off と比べて測る。結果は表の文字列で、HUD に出す。</summary>
        public string Measure(){
            if(measuring||Camera==null||Ground==null){return lastReport;}
            measuring=true;
            Material measureMaterial=material;
            bool temporary=false;
            try{
                if(measureMaterial==null){
                    measureMaterial=new Material(Ground.sharedMaterial){hideFlags=HideFlags.HideAndDontSave};
                    temporary=true;
                }
                ApplyToMaterial(measureMaterial);
                using(ParallaxBench bench=ParallaxBench.Adopt(measureMaterial,Camera)){
                    ParallaxSettings basis=Settings;
                    var configs=new[]{
                        ("Single",basis.With(ParallaxMode.Single,SingleMinEyeUp)),
                        ("Pom",basis.With(ParallaxMode.Pom,PomMinEyeUp)),
                    };
                    SweepResult result=ParallaxSweep.Run(bench,new[]{EyeHeight},configs,640,360,LookDistance,DefaultFov,0.2f);
                    lastReport=ParallaxSweep.Format(result);
                }
            }catch(Exception error){
                lastReport="測定に失敗しました: "+error.Message;
                Debug.LogException(error);
            }finally{
                measuring=false;
                if(temporary&&measureMaterial!=null){DestroyImmediate(measureMaterial);}
                if(Camera!=null){Camera.ResetAspect();}
                Apply();
            }
            Debug.Log(lastReport);
            return lastReport;
        }

        void OnGUI(){
            if(!Application.isPlaying||!hud){return;}
            float scale=Mathf.Max(1f,Screen.height/720f);
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1f));
            float width=Screen.width/scale,height=Screen.height/scale;
            GUILayout.BeginArea(new Rect(8,8,Mathf.Min(560,width-16),height-16),GUI.skin.box);
            CultureInfo ci=CultureInfo.InvariantCulture;
            GUILayout.Label("視差の測定(1〜5 目の高さ / M 方式 / R 厚み / ←→ 横 / ↑↓ 見る点 / T 測定 / H 隠す)");
            GUILayout.Label(string.Format(ci,"目の高さ {0} m  方式 {1}  高さ場の厚み {2:0.0} cm(×{3})  見る点 {4:0.0} m  目の横 {5:0.00} m",
                EyeHeight,Mode,Settings.heightScale*100f,ReliefMultipliers[ReliefIndex],LookDistance,Lateral));
            GUILayout.BeginHorizontal();
            GUILayout.Label("目の高さ",GUILayout.Width(70));
            for(int i=0;i<EyeHeights.Length;i++){
                if(GUILayout.Toggle(EyeIndex==i,EyeHeights[i].ToString("0.0",ci)+" m","Button")&&EyeIndex!=i){EyeIndex=i;}
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("方式",GUILayout.Width(70));
            foreach(ParallaxMode m in (ParallaxMode[])Enum.GetValues(typeof(ParallaxMode))){
                if(GUILayout.Toggle(Mode==m,m.ToString(),"Button")&&Mode!=m){Mode=m;}
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("厚み",GUILayout.Width(70));
            for(int i=0;i<ReliefMultipliers.Length;i++){
                if(GUILayout.Toggle(ReliefIndex==i,"×"+ReliefMultipliers[i].ToString("0",ci),"Button")&&ReliefIndex!=i){ReliefIndex=i;}
            }
            GUILayout.EndHorizontal();
            if(GUILayout.Button("測定(T)")){Measure();}
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Label(lastReport);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
