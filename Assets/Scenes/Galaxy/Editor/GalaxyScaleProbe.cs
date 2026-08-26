using System;
using System.IO;
using System.Text;
using Omni.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Logical位置を持つ巨大天体と巨大XYZカメラを、camera-relative Radial描画で比較する回帰プローブです。
    /// 浮動原点の再配置には依存せず、論理ゼロ基準と巨大多軸基準で球形・深度・選択の見え方を確認します。
    /// </summary>
    public static class GalaxyScaleProbe{
        internal const string SceneFolderPath="Assets/Scenes/Galaxy";
        internal const string ScenePath=SceneFolderPath+"/ScaleProbe.unity";
        internal const string OutputFolder="Temp/GalaxyVerification";
        internal const string ResultPath=OutputFolder+"/probe.txt";

        private const string ProbeMaterialPath=
            "Assets/Omni/Generated/Project/Scenes/CameraCombinationVerification/1,Black.mat";
        private const string ConvertedJupiterMaterialPath=
            "Assets/Omni/Generated/Project/Scenes/Galaxy/Materials/GalaxyJupiter.mat";

        private const string KeyActive="Omni.Galaxy.Probe.Active";
        private const string KeyIndex="Omni.Galaxy.Probe.Index";
        private const string KeySettle="Omni.Galaxy.Probe.Settle";
        private const string KeyLog="Omni.Galaxy.Probe.Log";
        private const string KeyEntered="Omni.Galaxy.Probe.Entered";
        private const string KeyWait="Omni.Galaxy.Probe.Wait";

        private const int SettleFrames=4;
        private const int EnterPlayModeGraceTicks=600;

        private readonly struct ProbeCase{
            internal readonly string Name;
            internal readonly LogicalScalar DiameterMeters;
            internal readonly LogicalScalar DistanceRadii;
            internal readonly bool CameraAtLogicalZero;
            internal readonly bool UseGalaxyAssets;
            internal readonly bool SpreadCameraAcrossAxes;

            internal ProbeCase(string name,string diameterMeters,string distanceRadii,bool cameraAtLogicalZero,bool useGalaxyAssets=false,bool spreadCameraAcrossAxes=false){
                this.Name=name;
                this.DiameterMeters=ParseLogical(diameterMeters);
                this.DistanceRadii=ParseLogical(distanceRadii);
                this.CameraAtLogicalZero=cameraAtLogicalZero;
                this.UseGalaxyAssets=useGalaxyAssets;
                this.SpreadCameraAcrossAxes=spreadCameraAcrossAxes;
            }
        }

        private static readonly ProbeCase[] Cases={
            new ProbeCase("A_scaleLike_16Mm_cameraZero","16777216","3",true),
            new ProbeCase("B_earth_cameraZero","12742000","4",true),
            new ProbeCase("C_jupiter_cameraZero","139820000","3.6",true),
            new ProbeCase("D_sun_cameraZero","1392700000","2.2",true),
            new ProbeCase("E_earth_cameraFar","12742000","4",false),
            new ProbeCase("F_jupiter_cameraFar","139820000","3.6",false),
            new ProbeCase("G_sun_cameraFar","1392700000","2.2",false),
            new ProbeCase("H_jupiter_galaxyAssets_cameraFar","139820000","3.6",false,true),
            new ProbeCase("I_jupiter_galaxyAssets_cameraFar_XYZ","139820000","3.6",false,true,true),
        };

        [InitializeOnLoadMethod]
        private static void Initialize(){
            EditorApplication.update+=Tick;
        }

        /// <summary>検証シーンを作り、各ケースをPlayモードで連続撮影します。</summary>
        public static string Begin(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){
                throw new InvalidOperationException("すでにPlayモードです。exit-playmodeで抜けてから実行してください。");
            }

            BuildScene();
            Directory.CreateDirectory(OutputFolder);
            if(File.Exists(ResultPath)){
                File.Delete(ResultPath);
            }

            SessionState.SetInt(KeyIndex,0);
            SessionState.SetInt(KeySettle,0);
            SessionState.SetString(KeyLog,string.Empty);
            SessionState.SetBool(KeyEntered,false);
            SessionState.SetInt(KeyWait,0);
            SessionState.SetBool(KeyActive,true);
            EditorApplication.EnterPlaymode();
            return $"Scale probe started: cases={Cases.Length}";
        }

        private static void BuildScene(){
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            CreateLighting();
            CreateCamera(out Camera camera,out LogicalTransform cameraLogical);

            Material probeMaterial=AssetDatabase.LoadAssetAtPath<Material>(ProbeMaterialPath);
            Mesh builtinSphere=Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            Mesh galaxyMesh=AssetDatabase.LoadAssetAtPath<Mesh>(GalaxySphereMeshBuilder.StandardSpherePath);
            Material galaxyMaterial=AssetDatabase.LoadAssetAtPath<Material>(ConvertedJupiterMaterialPath);
            if(probeMaterial==null||builtinSphere==null){
                throw new InvalidOperationException("Scale Probeの基本メッシュまたはマテリアルが見つかりません。");
            }

            for(int i=0;i<Cases.Length;i++){
                ProbeCase probe=Cases[i];
                bool useGalaxy=probe.UseGalaxyAssets;
                if(useGalaxy&&(galaxyMesh==null||galaxyMaterial==null)){
                    throw new InvalidOperationException("Galaxyアセット比較には先にbuild-galaxy-sceneが必要です。");
                }

                LogicalScalar diameter=probe.DiameterMeters;
                LogicalScalar distance=CalculateDistance(diameter,probe.DistanceRadii);
                var sphere=new GameObject($"Probe_{probe.Name}");
                LogicalTransform logical=sphere.AddComponent<LogicalTransform>();
                MeshFilter filter=sphere.AddComponent<MeshFilter>();
                MeshRenderer renderer=sphere.AddComponent<MeshRenderer>();
                filter.sharedMesh=useGalaxy?galaxyMesh:builtinSphere;
                renderer.sharedMaterial=useGalaxy?galaxyMaterial:probeMaterial;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.receiveShadows=false;
                logical.LocalPosition=probe.CameraAtLogicalZero
                    ?new LogicalVector3(LogicalScalar.Zero,LogicalScalar.Zero,distance)
                    :LogicalVector3.Zero;
                logical.LocalScale=new LogicalVector3(diameter,diameter,diameter);
                logical.SyncUnityTransform();
                sphere.SetActive(false);
            }

            cameraLogical.LocalPosition=LogicalVector3.Zero;
            cameraLogical.SyncUnityTransform();
            GalaxyAssetUtility.EnsureFolder(SceneFolderPath);
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){
                throw new InvalidOperationException($"Scale Probeシーンの保存に失敗しました: {ScenePath}");
            }
        }

        private static void CreateLighting(){
            var lightObject=new GameObject("Directional Light");
            lightObject.transform.rotation=Quaternion.Euler(30.0f,-40.0f,0.0f);
            Light light=lightObject.AddComponent<Light>();
            light.type=LightType.Directional;
            light.intensity=1.4f;
            light.shadows=LightShadows.None;
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(0.05f,0.05f,0.06f);
        }

        private static void CreateCamera(out Camera camera,out LogicalTransform logical){
            var cameraObject=new GameObject("Main Camera");
            cameraObject.tag="MainCamera";
            camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=Color.black;
            camera.nearClipPlane=0.3f;
            camera.farClipPlane=1000.0f;
            camera.fieldOfView=60.0f;
            cameraObject.AddComponent<UniversalAdditionalCameraData>();
            RadialCamera radial=cameraObject.AddComponent<RadialCamera>();
            radial.mode=RadialMode.SmoothLinearLog;
            radial.octaveStep=1.0f;
            radial.linearRadius=10.0f;
            radial.nearClip=LogicalScalarField.FromString("0.03");
            radial.farClip=LogicalScalarField.FromString("1e30");
            radial.autoRadialScale=true;
            logical=cameraObject.AddComponent<LogicalTransform>();
        }

        private static void Tick(){
            if(!SessionState.GetBool(KeyActive,false)){
                return;
            }

            if(!EditorApplication.isPlaying){
                if(!SessionState.GetBool(KeyEntered,false)){
                    int waited=SessionState.GetInt(KeyWait,0)+1;
                    SessionState.SetInt(KeyWait,waited);
                    if(waited>EnterPlayModeGraceTicks){
                        Finish("Playモードへ入れませんでした。");
                    }

                    return;
                }

                Finish("Playモードを抜けたため中断しました。");
                return;
            }

            SessionState.SetBool(KeyEntered,true);
            int index=SessionState.GetInt(KeyIndex,0);
            if(index>=Cases.Length){
                Finish("完了");
                return;
            }

            ProbeCase probe=Cases[index];
            int settle=SessionState.GetInt(KeySettle,0);
            if(settle==0){
                Apply(probe);
            }

            settle++;
            SessionState.SetInt(KeySettle,settle);
            if(settle<SettleFrames){
                return;
            }

            string path=$"{OutputFolder}/probe_{index:00}_{probe.Name}.png";
            ScreenCapture.CaptureScreenshot(path);
            string log=SessionState.GetString(KeyLog,string.Empty);
            SessionState.SetString(KeyLog,log+path+"  "+Describe(probe)+"\n");
            SessionState.SetInt(KeyIndex,index+1);
            SessionState.SetInt(KeySettle,0);
        }

        private static void Apply(ProbeCase probe){
            LogicalTransform target=null;
            LogicalTransform[] all=UnityEngine.Object.FindObjectsByType<LogicalTransform>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            for(int i=0;i<all.Length;i++){
                if(!all[i].name.StartsWith("Probe_",StringComparison.Ordinal)){
                    continue;
                }

                bool isTarget=all[i].name==$"Probe_{probe.Name}";
                all[i].gameObject.SetActive(isTarget);
                if(isTarget){
                    target=all[i];
                }
            }

            Camera camera=Camera.main;
            if(camera==null||target==null){
                return;
            }

            LogicalTransform cameraLogical=camera.GetComponent<LogicalTransform>();
            if(cameraLogical==null){
                return;
            }

            LogicalScalar diameter=probe.DiameterMeters;
            LogicalScalar distance=CalculateDistance(diameter,probe.DistanceRadii);
            LogicalVector3 viewDirection=probe.SpreadCameraAcrossAxes
                ?MultiAxisViewDirection
                :ForwardViewDirection;
            LogicalVector3 cameraPosition=probe.CameraAtLogicalZero
                ?LogicalVector3.Zero
                :NegateVector(ScaleDirection(viewDirection,distance));
            cameraLogical.LocalPosition=cameraPosition;

            if(!viewDirection.TryToFloat3(out float3 unityDirectionFloat)){
                return;
            }

            Quaternion unityRotation=Quaternion.LookRotation(new Vector3(unityDirectionFloat.x,unityDirectionFloat.y,unityDirectionFloat.z),Vector3.up);
            if(LogicalQuaternion.TryFromFloat4(unityRotation.x,unityRotation.y,unityRotation.z,unityRotation.w,out LogicalQuaternion logicalRotation)){
                cameraLogical.LocalRotation=logicalRotation;
            }

            cameraLogical.SyncUnityTransform();
        }

        private static string Describe(ProbeCase probe){
            Camera camera=Camera.main;
            LogicalTransform cameraLogical=camera!=null?camera.GetComponent<LogicalTransform>():null;
            string position="(camera unavailable)";
            if(cameraLogical!=null&&cameraLogical.TryGetWorldLogicalTrs(out LogicalPosition3 worldPosition,out LogicalQuaternion _,out LogicalVector3 _)){
                position=worldPosition.ToString();
            }

            return $"diameter={probe.DiameterMeters} distanceRadii={probe.DistanceRadii} cameraAtLogicalZero={probe.CameraAtLogicalZero} galaxyAssets={probe.UseGalaxyAssets} hugeXYZ={probe.SpreadCameraAcrossAxes} cameraLogical={position}";
        }

        private static void Finish(string status){
            string log=SessionState.GetString(KeyLog,string.Empty);
            SessionState.SetBool(KeyActive,false);
            SessionState.SetString(KeyLog,string.Empty);
            SessionState.SetInt(KeyIndex,0);
            SessionState.SetInt(KeySettle,0);
            Directory.CreateDirectory(OutputFolder);
            File.WriteAllText(ResultPath,$"status={status}\n{log}",new UTF8Encoding(false));
            if(EditorApplication.isPlaying){
                EditorApplication.ExitPlaymode();
            }
        }

        private static LogicalScalar ParseLogical(string text){
            if(!LogicalScalar.TryParse(text,out LogicalScalar value)){
                throw new InvalidOperationException($"Logical値を解析できません: {text}");
            }

            return value;
        }

        private static readonly LogicalVector3 ForwardViewDirection=new LogicalVector3(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.One);
        private static readonly LogicalVector3 MultiAxisViewDirection=NormalizeDirectionOrThrow(
            new LogicalVector3(ParseLogical("-0.293"),ParseLogical("0.041"),ParseLogical("0.955")));

        private static LogicalScalar CalculateDistance(in LogicalScalar diameter,in LogicalScalar distanceRadii){
            if(!LogicalScalar.TryScaleByPowerOfTwo(diameter,-1,out LogicalScalar radius)||
                !LogicalScalar.TryMultiply(radius,distanceRadii,out LogicalScalar distance)){
                throw new InvalidOperationException("Probe距離をLogical型で計算できません。");
            }

            return distance;
        }

        private static LogicalVector3 ScaleDirection(in LogicalVector3 direction,in LogicalScalar distance){
            if(!LogicalVector3.TryScale(direction,distance,out LogicalVector3 result)){
                throw new InvalidOperationException("Probeカメラ方向をLogical型で計算できません。");
            }

            return result;
        }

        private static LogicalVector3 NormalizeDirectionOrThrow(in LogicalVector3 direction){
            if(!LogicalVector3.TryNormalize(direction,out LogicalVector3 result)){
                throw new InvalidOperationException("Probeカメラ方向をLogical型で正規化できません。");
            }

            return result;
        }

        private static LogicalVector3 NegateVector(in LogicalVector3 value){
            if(!LogicalVector3.TryNegate(value,out LogicalVector3 result)){
                throw new InvalidOperationException("Probeカメラ位置の符号反転に失敗しました。");
            }

            return result;
        }
    }
}