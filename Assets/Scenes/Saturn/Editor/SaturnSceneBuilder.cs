using System;
using Omni.Localization;
using Omni;
using Omni.Celestial;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// Saturn Standardデモの最小Sceneを再現可能に生成します。
    /// <para>
    /// Scene: <c>Assets/Scenes/Saturn/Saturn.unity</c>。Macroリング、通信Canvas、カメラ、
    /// 照明、Definition Asset参照を生成します。Meso粒子はBRG Runtimeの
    /// <see cref="SaturnRingRenderer"/>だけを配線し、MeshRenderer fallbackを生成しません。
    /// </para>
    /// </summary>
    public static class SaturnSceneBuilder{
        /// <summary>SaturnデモSceneの固定パスです。</summary>
        public const string ScenePath=SaturnAssetUtility.RootFolder+"/Saturn.unity";

        internal const string FontAssetPath="Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
        private const float SaturnVisualDiameterUnits=4.0f;

        /// <summary>
        /// 外部IPCと自動化から呼ぶ引数なしの公開Build入口です。専用のEditorメニューは作りません。
        /// </summary>
        public static void ExecuteBuildSaturnScene(){
            string path=Build();
            Debug.Log($"[Saturn] デモSceneを生成しました: {path}");
        }

        /// <summary>
        /// Definition Asset、Macro Mesh、Material、最小Sceneを決定的な順序で生成します。
        /// 既に開いているGalaxy等のSceneを置換せず、加算Sceneで生成・保存してから閉じます。
        /// </summary>
        /// <returns>保存したSaturn SceneのAssetパス。</returns>
        public static string Build(){
            Scene loadedSaturn=SceneManager.GetSceneByPath(ScenePath);
            if(loadedSaturn.IsValid()&&loadedSaturn.isLoaded){
                throw new InvalidOperationException(OmniL10n.Tr(
                    "Saturn.unity is currently open. Close it before running Build to protect " +
                    "unsaved changes."));
            }

            SaturnDefinitionAssets definitions=SaturnDefinitionAssetBuilder.BuildAll();
            SaturnMacroMeshBuilder.BuildAll(definitions);
            SaturnMacroMaterialBuilder.BuildAll(out _,out _);
            bool mesoAssetsReady=SaturnMesoBrgAssetBuilder.TryBuildAll(out Mesh mesoParticleMesh,out Material mesoParticleMaterial,out string mesoAssetReason);
            if(!mesoAssetsReady){
                Debug.LogWarning($"[Saturn] {mesoAssetReason}。Meso粒子はMacroOnlyへ縮退します。");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Mesh bodyMesh=AssetDatabase.LoadAssetAtPath<Mesh>(SaturnMacroMeshBuilder.BodySpherePath);
            Mesh ringMesh=AssetDatabase.LoadAssetAtPath<Mesh>(SaturnMacroMeshBuilder.MacroRingPath);
            Material bodyMaterial=AssetDatabase.LoadAssetAtPath<Material>(SaturnMacroMaterialBuilder.BodyMaterialPath);
            Material ringMaterial=AssetDatabase.LoadAssetAtPath<Material>(SaturnMacroMaterialBuilder.MacroRingMaterialPath);
            if(bodyMesh==null||ringMesh==null||bodyMaterial==null||ringMaterial==null){
                throw new InvalidOperationException(OmniL10n.Tr("Could not load Saturn's Macro Mesh or Material."));
            }

            if(TryReuseStructurallyValidScene()){
                return ScenePath;
            }

            float mesoMetersPerRenderUnit=ResolveMesoMetersPerRenderUnit(definitions.DemoDefinition);
            Scene previousScene=SceneManager.GetActiveScene();
            Scene buildScene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            try{
                if(SceneManager.GetActiveScene()!=buildScene&&!SceneManager.SetActiveScene(buildScene)){
                    throw new InvalidOperationException(OmniL10n.Tr(
                        "Could not activate the additive Scene for Saturn generation."));
                }

                GameObject root=CreateRoot(definitions);
                SaturnVisualObjects visual=CreateSaturnVisual(root.transform,bodyMesh,ringMesh,bodyMaterial,ringMaterial);
                CreateLighting();
                Camera mainCamera=CreateCamera(visual.Body.transform);
                SaturnMacroRingController macroController=visual.MacroRing.AddComponent<SaturnMacroRingController>();
                macroController.Configure(visual.MacroRing.transform,visual.MacroRingRenderer);
                SaturnRingRenderer mesoRenderer=visual.MesoBrg.AddComponent<SaturnRingRenderer>();
                mesoRenderer.Configure(definitions.DemoDefinition,mesoParticleMesh,mesoParticleMaterial,visual.MesoOrbitOrigin,new[]{mainCamera},mesoMetersPerRenderUnit);
                SaturnBenchmarkCameraRig benchmarkCameraRig=CreateBenchmarkCameraRig(visual.Body.transform,mesoRenderer);

                SaturnCaptionController caption=CreatePresentation(out GameObject presentationRoot);
                SaturnSequenceAudioController audio=CreateAudioSources(definitions.PresentationDefinition);
                SaturnPresentationController presentation=presentationRoot.AddComponent<SaturnPresentationController>();
                presentation.Configure(definitions.PresentationDefinition,caption,audio);
                SaturnDirector director=root.AddComponent<SaturnDirector>();
                director.Configure(definitions.DemoDefinition,presentation,macroController,mesoRenderer);
                director.ConfigureBenchmarkCameraRig(benchmarkCameraRig);



                if(!EditorSceneManager.SaveScene(buildScene,ScenePath)){
                    throw new InvalidOperationException(OmniL10n.Tr("Could not save the Saturn Scene: {0}",ScenePath));
                }

                return ScenePath;
            }finally{
                if(previousScene.IsValid()&&previousScene.isLoaded){
                    SceneManager.SetActiveScene(previousScene);
                }

                if(buildScene.IsValid()&&buildScene.isLoaded){
                    EditorSceneManager.CloseScene(buildScene,true);
                }
            }
        }

        /// <summary>
        /// 既存Sceneが現在の構造契約を満たす場合、Unityのlocal file IDを再採番せずに再利用します。
        /// </summary>
        /// <returns>再生成を省略できる場合はtrueです。</returns>
        private static bool TryReuseStructurallyValidScene(){
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)==null){
                return false;
            }

            SaturnSceneValidationResult validation=SaturnSceneValidator.ValidateBuiltScene();
            return validation.IsValid&&HasBenchmarkCameraContract();
        }

        /// <summary>
        /// 旧Sceneを再利用する前に、通常ショーから分離した無効状態のbenchmark Camera配線を確認します。
        /// </summary>
        /// <returns>固定CameraとRigが次回のLarge Resident計測で安全に有効化できる場合はtrueです。</returns>
        private static bool HasBenchmarkCameraContract(){
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool closeAfterValidation=false;
            if(!scene.IsValid()||!scene.isLoaded){
                scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
                closeAfterValidation=true;
            }

            try{
                GameObject rigObject=FindSceneObject(scene,"Saturn Benchmark Camera Rig");
                SaturnBenchmarkCameraRig rig=rigObject==null
                    ? null
                    : rigObject.GetComponent<SaturnBenchmarkCameraRig>();
                Camera benchmarkCamera=rig==null?null:rig.BenchmarkCamera;
                RadialCamera radialCamera=benchmarkCamera==null?null:benchmarkCamera.GetComponent<RadialCamera>();
                return benchmarkCamera!=null&&
                    !benchmarkCamera.enabled&&
                    !benchmarkCamera.gameObject.activeSelf&&
                    radialCamera!=null&&!radialCamera.enabled&&
                    benchmarkCamera.GetComponent<UniversalAdditionalCameraData>()!=null;
            }finally{
                if(closeAfterValidation&&scene.IsValid()&&scene.isLoaded){
                    EditorSceneManager.CloseScene(scene,true);
                }
            }
        }

        /// <summary>名前でScene内の非アクティブObjectも含めて検索します。</summary>
        private static GameObject FindSceneObject(Scene scene,string objectName){
            if(!scene.IsValid()||!scene.isLoaded||string.IsNullOrWhiteSpace(objectName)){
                return null;
            }

            GameObject[] roots=scene.GetRootGameObjects();
            for(int rootIndex=0;rootIndex<roots.Length;rootIndex++){
                Transform[] transforms=roots[rootIndex].GetComponentsInChildren<Transform>(true);
                for(int transformIndex=0;transformIndex<transforms.Length;transformIndex++){
                    if(string.Equals(transforms[transformIndex].name,objectName,StringComparison.Ordinal)){
                        return transforms[transformIndex].gameObject;
                    }
                }
            }

            return null;
        }

        private readonly struct SaturnVisualObjects{
            internal readonly GameObject Body;
            internal readonly GameObject MacroRing;
            internal readonly MeshRenderer MacroRingRenderer;
            internal readonly Transform MesoOrbitOrigin;
            internal readonly GameObject MesoBrg;

            internal SaturnVisualObjects(GameObject body,GameObject macroRing,MeshRenderer macroRingRenderer,Transform mesoOrbitOrigin,GameObject mesoBrg){
                this.Body=body;
                this.MacroRing=macroRing;
                this.MacroRingRenderer=macroRingRenderer;
                this.MesoOrbitOrigin=mesoOrbitOrigin;
                this.MesoBrg=mesoBrg;
            }
        }

        /// <summary>
        /// 共有Celestial Catalogの土星直径とSceneの表示直径から、Mesoの1render unit当たり実メートルを解決します。
        /// </summary>
        private static float ResolveMesoMetersPerRenderUnit(SaturnDemoDefinitionAsset definition){
            if(definition==null||definition.CelestialCatalog==null){
                throw new InvalidOperationException(OmniL10n.Tr(
                    "The SaturnDemoDefinitionAsset or CelestialCatalogAsset for Meso rendering is not set."));
            }

            if(!definition.CelestialCatalog.TryCreateSnapshot(out CelestialCatalogSnapshot catalog,out CelestialCatalogValidationResult validation)){
                throw new InvalidOperationException(OmniL10n.Tr(
                    "The CelestialCatalogAsset for Meso rendering is invalid: {0}",validation.ToDisplayString()));
            }

            if(!catalog.TryGet(definition.SaturnBodyKey,out CelestialBodySnapshot saturn)){
                throw new InvalidOperationException(OmniL10n.Tr(
                    "The CelestialCatalogAsset for Meso rendering is missing the Saturn key."));
            }

            if(!saturn.Physical.DiameterMeters.TryToFloat(out float diameterMeters)||!float.IsFinite(diameterMeters)||diameterMeters<=0.0f){
                throw new InvalidOperationException(OmniL10n.Tr(
                    "Could not convert the Saturn diameter for Meso rendering to a finite float."));
            }

            return diameterMeters/SaturnVisualDiameterUnits;
        }

        /// <summary>Definition Asset参照を持つSaturn Sceneのルートを作ります。</summary>
        private static GameObject CreateRoot(SaturnDefinitionAssets definitions){
            var root=new GameObject("Saturn Demo");
            SaturnSceneReferences references=root.AddComponent<SaturnSceneReferences>();
            references.Configure(definitions.DemoDefinition,definitions.PresentationDefinition);
            return root;
        }

        /// <summary>
        /// 土星本体とMacroリングを作ります。表示Scaleは4unitに留め、実寸はDefinition Assetにだけ保持します。
        /// </summary>
        private static SaturnVisualObjects CreateSaturnVisual(Transform parent,Mesh bodyMesh,Mesh ringMesh,Material bodyMaterial,Material ringMaterial){
            var system=new GameObject("Saturn System");
            system.transform.SetParent(parent,false);

            var body=new GameObject("Saturn Body");
            body.transform.SetParent(system.transform,false);
            body.transform.localScale=Vector3.one*SaturnVisualDiameterUnits;
            body.transform.localRotation=Quaternion.Euler(0.0f,0.0f,26.73f);
            MeshFilter bodyFilter=body.AddComponent<MeshFilter>();
            bodyFilter.sharedMesh=bodyMesh;
            MeshRenderer bodyRenderer=body.AddComponent<MeshRenderer>();
            bodyRenderer.sharedMaterial=bodyMaterial;
            bodyRenderer.shadowCastingMode=ShadowCastingMode.On;
            bodyRenderer.receiveShadows=true;

            var ring=new GameObject("Saturn Macro Ring");
            ring.transform.SetParent(body.transform,false);
            MeshFilter ringFilter=ring.AddComponent<MeshFilter>();
            ringFilter.sharedMesh=ringMesh;
            MeshRenderer ringRenderer=ring.AddComponent<MeshRenderer>();
            ringRenderer.sharedMaterial=ringMaterial;
            ringRenderer.shadowCastingMode=ShadowCastingMode.Off;
            ringRenderer.receiveShadows=false;

            // MesoはMacroと同じ傾斜平面に置く一方、土星本体の表示Scaleを継承しません。
            var mesoOrbitOrigin=new GameObject("Saturn Meso Orbit Origin");
            mesoOrbitOrigin.transform.SetParent(system.transform,false);
            mesoOrbitOrigin.transform.localRotation=Quaternion.Euler(0.0f,0.0f,26.73f);

            // BRG RuntimeがここへMeso粒子描画を付与します。代替Rendererはv1完成扱いにしないため、
            // Builderは空の配線先だけを予約します。
            var mesoRoot=new GameObject("Saturn Meso BRG");
            mesoRoot.transform.SetParent(mesoOrbitOrigin.transform,false);
            return new SaturnVisualObjects(body,ring,ringRenderer,mesoOrbitOrigin.transform,mesoRoot);
        }

        /// <summary>Forward+で確認する主光源を1つ作ります。</summary>
        private static void CreateLighting(){
            var lightObject=new GameObject("Saturn Key Light");
            lightObject.transform.rotation=Quaternion.Euler(32.0f,-36.0f,0.0f);
            Light light=lightObject.AddComponent<Light>();
            light.type=LightType.Directional;
            light.intensity=1.6f;
            light.color=new Color(1.0f,0.95f,0.84f,1.0f);
            light.shadows=LightShadows.Soft;
        }

        /// <summary>Macroリングの近傍構造を見せる透視カメラを作ります。</summary>
        private static Camera CreateCamera(Transform target){
            var cameraObject=new GameObject("Main Camera");
            cameraObject.tag="MainCamera";
            cameraObject.transform.position=new Vector3(0.0f,4.2f,-13.5f);
            cameraObject.transform.LookAt(target.position);

            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(0.004f,0.008f,0.02f,1.0f);
            camera.fieldOfView=43.0f;
            camera.nearClipPlane=0.03f;
            camera.farClipPlane=500.0f;
            camera.orthographic=false;

            UniversalAdditionalCameraData cameraData=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing=false;
            cameraObject.AddComponent<AudioListener>();
            return camera;
        }

        /// <summary>
        /// Large Resident比較でリングの一部だけを映す固定Cameraと、その通常ショー復帰を所有するRigを作ります。
        /// </summary>
        /// <param name="target">土星本体のTransform。nullはBuilder誤用として例外にします。</param>
        /// <param name="ringRenderer">専用Camera一台へBRG viewを限定するMeso Renderer。nullではRig開始時に安全に拒否されます。</param>
        /// <returns>通常時は無効な固定benchmark Cameraを持つRigです。</returns>
        private static SaturnBenchmarkCameraRig CreateBenchmarkCameraRig(Transform target,SaturnRingRenderer ringRenderer){
            if(target==null){
                throw new ArgumentNullException(nameof(target));
            }

            var rigObject=new GameObject("Saturn Benchmark Camera Rig");
            var cameraObject=new GameObject("Saturn Benchmark Camera");
            cameraObject.transform.SetParent(rigObject.transform,false);
            cameraObject.transform.position=target.position+new Vector3(0.0f,1.6f,-9.0f);
            cameraObject.transform.LookAt(target.position+new Vector3(0.0f,-0.15f,-3.65f));

            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(0.004f,0.008f,0.02f,1.0f);
            camera.fieldOfView=24.0f;
            camera.nearClipPlane=0.03f;
            camera.farClipPlane=500.0f;
            camera.orthographic=false;

            UniversalAdditionalCameraData cameraData=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing=false;
            RadialCamera radialCamera=RadialCamera.GetOrAdd(camera);
            radialCamera.enabled=false;

            SaturnBenchmarkCameraRig rig=rigObject.AddComponent<SaturnBenchmarkCameraRig>();
            rig.Configure(ringRenderer,camera);
            return rig;
        }

        /// <summary>
        /// 画面通信用のCanvasと<see cref="SaturnCaptionController"/>を作ります。
        /// <see cref="SaturnPresentationController"/>は呼び出し側で、音声Controllerと併せて配線します。
        /// </summary>
        private static SaturnCaptionController CreatePresentation(out GameObject presentationRoot){
            presentationRoot=new GameObject("Saturn Presentation");
            var canvasObject=new GameObject("Saturn Presentation Canvas");
            canvasObject.transform.SetParent(presentationRoot.transform,false);
            Canvas canvas=canvasObject.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=100;
            CanvasScaler scaler=canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920.0f,1080.0f);
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight=0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            TMP_FontAsset font=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            CanvasGroup subtitleGroup=CreateFullCanvasGroup(canvasObject.transform,"Subtitle Group");
            TextMeshProUGUI speaker=CreateText(subtitleGroup.transform,"Speaker",font,32.0f,FontStyles.Bold,TextAlignmentOptions.Left);
            ConfigureRect(speaker.rectTransform,new Vector2(0.06f,0.11f),new Vector2(0.70f,0.18f),Vector2.zero);
            speaker.color=new Color(0.78f,0.89f,1.0f,1.0f);

            TextMeshProUGUI subtitle=CreateText(subtitleGroup.transform,"Subtitle",font,42.0f,FontStyles.Normal,TextAlignmentOptions.Left);
            ConfigureRect(subtitle.rectTransform,new Vector2(0.06f,0.04f),new Vector2(0.78f,0.13f),Vector2.zero);
            subtitle.text="";

            CanvasGroup portraitGroup=CreateFullCanvasGroup(canvasObject.transform,"Portrait Group");
            Image portrait=portraitGroup.gameObject.AddComponent<Image>();
            portrait.preserveAspect=true;
            portrait.color=Color.white;
            portrait.enabled=false;
            RectTransform portraitRect=portrait.rectTransform;
            ConfigureRect(portraitRect,new Vector2(0.80f,0.03f),new Vector2(0.98f,0.43f),Vector2.zero);

            TextMeshProUGUI credit=CreateText(canvasObject.transform,"Voice Credit",font,18.0f,FontStyles.Normal,TextAlignmentOptions.BottomRight);
            ConfigureRect(credit.rectTransform,new Vector2(0.54f,0.01f),new Vector2(0.98f,0.045f),Vector2.zero);
            credit.text="VOICEVOX:九州そら";
            credit.color=new Color(0.65f,0.72f,0.86f,0.78f);

            SaturnCaptionController caption=canvasObject.AddComponent<SaturnCaptionController>();
            caption.Configure(subtitleGroup,speaker,subtitle,portraitGroup,portrait,credit);
            return caption;
        }

        /// <summary>SequenceTime同期用のBGM／通信AudioSourceを作ります。</summary>
        private static SaturnSequenceAudioController CreateAudioSources(SaturnPresentationDefinition presentationDefinition){
            var audioObject=new GameObject("Saturn Audio");
            AudioSource music=audioObject.AddComponent<AudioSource>();
            music.playOnAwake=false;
            music.loop=false;
            music.spatialBlend=0.0f;

            AudioSource voice=audioObject.AddComponent<AudioSource>();
            voice.playOnAwake=false;
            voice.loop=false;
            voice.spatialBlend=0.0f;

            SaturnSequenceAudioController controller=audioObject.AddComponent<SaturnSequenceAudioController>();
            controller.Configure(presentationDefinition,music,voice);
            return controller;
        }

        /// <summary>Canvas全体へ広がる非操作CanvasGroupを作ります。</summary>
        private static CanvasGroup CreateFullCanvasGroup(Transform parent,string name){
            var groupObject=new GameObject(name,typeof(RectTransform));
            groupObject.transform.SetParent(parent,false);
            RectTransform rect=groupObject.GetComponent<RectTransform>();
            rect.anchorMin=Vector2.zero;
            rect.anchorMax=Vector2.one;
            rect.offsetMin=Vector2.zero;
            rect.offsetMax=Vector2.zero;
            CanvasGroup group=groupObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts=false;
            group.interactable=false;
            return group;
        }

        /// <summary>字幕・Credits用のTextMeshProUGUIを作ります。</summary>
        private static TextMeshProUGUI CreateText(Transform parent,string name,TMP_FontAsset font,float fontSize,FontStyles style,TextAlignmentOptions alignment){
            var textObject=new GameObject(name,typeof(RectTransform));
            textObject.transform.SetParent(parent,false);
            TextMeshProUGUI text=textObject.AddComponent<TextMeshProUGUI>();
            if(font!=null){
                text.font=font;
            }

            text.fontSize=fontSize;
            text.fontStyle=style;
            text.alignment=alignment;
            text.color=Color.white;
            text.raycastTarget=false;
            text.textWrappingMode=TextWrappingModes.Normal;
            return text;
        }

        /// <summary>RectTransformのアンカーと余白を設定します。</summary>
        private static void ConfigureRect(RectTransform rect,Vector2 anchorMin,Vector2 anchorMax,Vector2 anchoredPosition){
            rect.anchorMin=anchorMin;
            rect.anchorMax=anchorMax;
            rect.offsetMin=Vector2.zero;
            rect.offsetMax=Vector2.zero;
            rect.anchoredPosition=anchoredPosition;
        }
    }
}
