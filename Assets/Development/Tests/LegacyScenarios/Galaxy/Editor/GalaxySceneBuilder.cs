using System;
using System.Collections.Generic;
using TMPro;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Galaxyデモシーンを丸ごと生成します。天体・カメラ・ライト・星空・キャプションUI・
    /// 音の器まで、シーンの内容はすべてこのビルダーが作ります（手編集しない前提です）。
    /// <para>
    /// 全天体は10000mの安全域を大きく超えるため、Unity標準のTransformは正本ではなく、
    /// 位置・スケールは必ずLogicalTransform経由で設定してSyncUnityTransform()します。
    /// Scene Viewでギズモを掴んで動かしても論理位置は変わりません。
    /// </para>
    /// </summary>
    public static class GalaxySceneBuilder{
        internal const string SceneFolderPath="Assets/Development/Tests/LegacyScenarios/Galaxy";

        /// <summary>生成するシーンのパス。外部の自動化（ファイルIPC）からも参照します。</summary>
        public const string ScenePath=SceneFolderPath+"/Galaxy.unity";
        internal const string PostFxFolder=SceneFolderPath+"/PostFX";
        internal const string VolumeProfilePath=PostFxFolder+"/GalaxyVolumeProfile.asset";
        internal const string SourceVolumeProfilePath="Assets/Development/Tests/LegacyScenarios/PlanetTour/GlobalVolumeProfile.asset";
        internal const string FontAssetPath="Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";

        /// <summary>
        /// 島どうしをZ方向にどれだけ離すか（メートル）。
        /// <para>
        /// 島の映り込みは「表示中の島だけを有効化する」ことで防ぐので、ここは
        /// シーンビューで島を見分けられる程度の間隔で十分です。
        /// </para>
        /// <para>
        /// 位置・Bounds・camera-relative Radial描画はLogical値を正本とします。
        /// Unity Transformのfinite proxyや、特定の絶対float座標で精度が足りるという
        /// 前提には依存しません。
        /// </para>
        /// </summary>

        /// <summary>比較ペアの隙間。大きい方の直径に対する倍率です。</summary>
        private const float PairGapRatio=0.30f;

        /// <summary>整列時の隙間。次の天体の直径に対する倍率です。</summary>
        private const float LineupGapRatio=0.35f;

        internal static void BuildAndSave(){
            string path=Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Galaxy] デモシーンを生成しました: {path}");
        }

        /// <summary>
        /// バッチモードおよびファイルIPCからの実行入口です。引数を取らないpublic staticにしています。
        /// </summary>
        internal static void ExecuteBuildGalaxyScene(){
            BuildAndSave();
        }

        /// <summary>
        /// メッシュ・マテリアル・ショー定義・シーンをこの順に生成します。
        /// </summary>
        /// <returns>保存したシーンのパス。</returns>
        public static string Build(){
            GalaxyAssetUtility.EnsureFolder(SceneFolderPath);

            // シーンが参照するアセットを先に確定させます。
            GalaxyTextureImportConfigurer.ConfigureAll();
            GalaxySphereMeshBuilder.BuildAll();
            Dictionary<string,Material> materials=GalaxyMaterialBuilder.BuildAll();
            GalaxyShowDefinition[] shows=GalaxyShowAssetBuilder.BuildAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Mesh standardSphere=AssetDatabase.LoadAssetAtPath<Mesh>(GalaxySphereMeshBuilder.StandardSpherePath);
            Mesh highSphere=AssetDatabase.LoadAssetAtPath<Mesh>(GalaxySphereMeshBuilder.HighSpherePath);
            Mesh ringMesh=AssetDatabase.LoadAssetAtPath<Mesh>(GalaxySphereMeshBuilder.RingPath);
            // 環のマテリアルも変換後（Radial版）を使います。変換前のURP Litのままだと
            // 安全域の外で恒久的に非表示にされます。
            materials.TryGetValue("__Ring",out Material ringMaterial);
            Material starfieldMaterial=AssetDatabase.LoadAssetAtPath<Material>(GalaxyMaterialBuilder.StarfieldMaterialPath);

            if(standardSphere==null||highSphere==null||ringMesh==null){
                throw new InvalidOperationException("球・リングメッシュの生成に失敗しました。");
            }

            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

            Light keyLight=CreateLighting(starfieldMaterial);
            var bindings=new List<GalaxyBodyBinding>();
            var islandRoots=new List<Transform>();
            GameObject universe=CreateUniverse(materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);
            CreateVolume();
            (Camera camera,Omni.Logical.Transform cameraPose)=CreateCameraRig();
            GalaxyCaptionController caption=CreateCaptionCanvas();
            GalaxyAudioController audio=CreateAudio();
            CreateDirector(shows,camera,cameraPose,caption,audio,bindings.ToArray(),islandRoots.ToArray(),keyLight);

            if(universe==null){
                throw new InvalidOperationException("天体ルートの生成に失敗しました。");
            }

            if(!EditorSceneManager.SaveScene(scene,ScenePath)){
                throw new InvalidOperationException($"シーンの保存に失敗しました: {ScenePath}");
            }

            return ScenePath;
        }

        /// <summary>
        /// ライティングと背景を設定します。太陽本体は自己発光で描くため、
        /// 光源はDirectional Light 1灯だけにしています。
        /// </summary>
        /// <param name="starfieldMaterial">星空のスカイボックスマテリアル。</param>
        /// <returns>主光源。Directorがカメラに追従させます。</returns>
        private static Light CreateLighting(Material starfieldMaterial){
            var lightObject=new GameObject("Key Light");
            lightObject.transform.rotation=Quaternion.Euler(12.0f,-38.0f,0.0f);
            Light light=lightObject.AddComponent<Light>();
            light.type=LightType.Directional;
            light.intensity=1.35f;
            light.color=new Color(1.0f,0.97f,0.92f);

            // 影は落とさせません。天体どうしは互いに何千万kmも離れており、
            // シャドウマップの解像度では意味のある影になりません。
            light.shadows=LightShadows.None;

            if(starfieldMaterial!=null){
                RenderSettings.skybox=starfieldMaterial;
            }

            // 夜側が完全な黒に潰れないよう、ごく暗い環境光を足します。
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(0.016f,0.018f,0.028f);
            RenderSettings.fog=false;
            return light;
        }

        /// <summary>
        /// 天体の島をすべて作ります。島はZ方向に大きく離して配置し、
        /// 互いに映り込まないようにします。
        /// </summary>
        private static GameObject CreateUniverse(Dictionary<string,Material> materials,Mesh standardSphere,Mesh highSphere,Mesh ringMesh,Material ringMaterial,List<GalaxyBodyBinding> bindings,List<Transform> islandRoots){
            var universe=new GameObject("Universe");
            universe.AddComponent<Omni.Logical.Transform>();

            CreateLineupIsland(universe.transform,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);

            CreatePairIsland(universe.transform,GalaxyShowAssetBuilder.IslandMoonEarth,"Earth","Moon",1,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);
            CreatePairIsland(universe.transform,GalaxyShowAssetBuilder.IslandEarthJupiter,"Jupiter","Earth",2,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);
            CreatePairIsland(universe.transform,GalaxyShowAssetBuilder.IslandEarthSaturn,"Saturn","Earth",3,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);
            CreatePairIsland(universe.transform,GalaxyShowAssetBuilder.IslandEarthSun,"Sun","Earth",4,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);

            CreateDistanceIsland(universe.transform,GalaxyShowAssetBuilder.IslandDistanceEarthMoon,"Earth","Moon",GalaxyBodyCatalog.EarthMoonDistanceMeters,-1,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);
            CreateDistanceIsland(universe.transform,GalaxyShowAssetBuilder.IslandDistanceSunEarth,"Sun","Earth",GalaxyBodyCatalog.SunEarthDistanceMeters,-2,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings,islandRoots);

            return universe;
        }

        /// <summary>
        /// 全天体をサイズ昇順に一列へ並べる島を作ります。フィナーレで一望するカット用です。
        /// 隣り合う天体の表面どうしの隙間を、次の天体の直径に比例させることで、
        /// どのサイズ帯を見ても間隔が均等に感じられるようにしています。
        /// </summary>
        private static void CreateLineupIsland(Transform parent,Dictionary<string,Material> materials,Mesh standardSphere,Mesh highSphere,Mesh ringMesh,Material ringMaterial,List<GalaxyBodyBinding> bindings,List<Transform> islandRoots){
            GameObject island=CreateIslandRoot(parent,GalaxyShowAssetBuilder.IslandLineup,Omni.Logical.Vector3.Zero,islandRoots);

            Omni.Logical.Scalar cursor=Omni.Logical.Scalar.Zero;
            for(int i=0;i<GalaxyBodyCatalog.Bodies.Length;i++){
                GalaxyBodyInfo info=GalaxyBodyCatalog.Bodies[i];
                if(i>0){
                    cursor=AddOrThrow(cursor,MultiplyByFloatOrThrow(info.DiameterMeters,LineupGapRatio));
                }

                cursor=AddOrThrow(cursor,info.RadiusMeters);
                CreateBody(island.transform,GalaxyShowAssetBuilder.IslandLineup,in info,new Omni.Logical.Vector3(cursor,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero),materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings);
                cursor=AddOrThrow(cursor,info.RadiusMeters);
            }
        }
        /// <summary>
        /// 2天体だけを並べた比較用の島を作ります。小さい方を-X側、大きい方を原点に置きます。
        /// <para>
        /// 一列整列の上で比較すると間の天体が必ず映り込むため、比較カット専用に
        /// 2体だけの島を用意しています。メッシュとマテリアルは共有なのでコストはほぼゼロです。
        /// </para>
        /// </summary>
        private static void CreatePairIsland(Transform parent,string islandName,string largerKey,string smallerKey,int slot,Dictionary<string,Material> materials,Mesh standardSphere,Mesh highSphere,Mesh ringMesh,Material ringMaterial,List<GalaxyBodyBinding> bindings,List<Transform> islandRoots){
            _=slot;
            GameObject island=CreateIslandRoot(parent,islandName,Omni.Logical.Vector3.Zero,islandRoots);

            GalaxyBodyInfo larger=GalaxyBodyCatalog.Get(largerKey);
            GalaxyBodyInfo smaller=GalaxyBodyCatalog.Get(smallerKey);

            CreateBody(island.transform,islandName,in larger,Omni.Logical.Vector3.Zero,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings);

            Omni.Logical.Scalar gap=MultiplyByFloatOrThrow(larger.DiameterMeters,PairGapRatio);
            Omni.Logical.Scalar smallerX=NegateOrThrow(AddOrThrow(AddOrThrow(larger.RadiusMeters,gap),smaller.RadiusMeters));
            CreateBody(island.transform,islandName,in smaller,new Omni.Logical.Vector3(smallerX,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero),materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings);
        }
        /// <summary>
        /// 2天体を実際の距離だけ離して置く島を作ります。
        /// 「地球と月は本当にこれだけ離れている」を見せるためのもので、
        /// 通常のレンダリングでは片方が1ピクセル未満になり成立しないカットです。
        /// </summary>
        private static void CreateDistanceIsland(Transform parent,string islandName,string anchorKey,string farKey,Omni.Logical.Scalar separationMeters,int slot,Dictionary<string,Material> materials,Mesh standardSphere,Mesh highSphere,Mesh ringMesh,Material ringMaterial,List<GalaxyBodyBinding> bindings,List<Transform> islandRoots){
            _=slot;
            GameObject island=CreateIslandRoot(parent,islandName,Omni.Logical.Vector3.Zero,islandRoots);

            GalaxyBodyInfo anchor=GalaxyBodyCatalog.Get(anchorKey);
            GalaxyBodyInfo far=GalaxyBodyCatalog.Get(farKey);

            CreateBody(island.transform,islandName,in anchor,Omni.Logical.Vector3.Zero,materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings);
            CreateBody(island.transform,islandName,in far,new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,separationMeters),materials,standardSphere,highSphere,ringMesh,ringMaterial,bindings);
        }
        /// <summary>
        /// 島のルートGameObjectを作ります。LogicalTransformを持たせ、島ごと論理座標で離します。
        /// </summary>
        private static GameObject CreateIslandRoot(Transform parent,string name,Omni.Logical.Vector3 position,List<Transform> islandRoots){
            var island=new GameObject(name);

            // AddComponentは必ず親付けより先に行います。親付け後だとReset()が
            // 「祖先にLogicalTransformが無い」と誤判定してダイアログを出す場合があります。
            var logical=island.AddComponent<Omni.Logical.Transform>();
            island.transform.SetParent(parent,false);
            logical.LocalPosition=position;
            logical.SyncUnityTransform();
            islandRoots.Add(island.transform);
            return island;
        }
        /// <summary>
        /// 天体を1つ生成します。直径をそのままスケールへ入れます
        /// （球メッシュを直径1mで作ってあるため、スケール＝実直径になります）。
        /// </summary>
        private static void CreateBody(Transform islandRoot,string islandName,in GalaxyBodyInfo info,Omni.Logical.Vector3 localPosition,Dictionary<string,Material> materials,Mesh standardSphere,Mesh highSphere,Mesh ringMesh,Material ringMaterial,List<GalaxyBodyBinding> bindings){
            var body=new GameObject(info.Key);
            var logical=body.AddComponent<Omni.Logical.Transform>();
            body.transform.SetParent(islandRoot,false);

            MeshFilter filter=body.AddComponent<MeshFilter>();

            // 太陽だけは特に巨大で、対数ワープの異方性による面の折れが出やすいので
            // 高分割メッシュを使います。
            if(string.Equals(info.Key,"Sun",StringComparison.Ordinal)){
                filter.sharedMesh=highSphere;
            }else{
                filter.sharedMesh=standardSphere;
            }

            MeshRenderer renderer=body.AddComponent<MeshRenderer>();
            if(materials.TryGetValue(info.Key,out Material material)){
                renderer.sharedMaterial=material;
            }

            // 天体どうしの影は距離のスケールが違いすぎて意味を成さないため落としません。
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;

            logical.LocalPosition=localPosition;
            logical.LocalScale=new Omni.Logical.Vector3(info.DiameterMeters,info.DiameterMeters,info.DiameterMeters);
            Quaternion unityRotation=Quaternion.AngleAxis(info.AxialTiltDegrees,Vector3.forward);
            if(!Omni.Logical.Quaternion.TryFromFloat4(unityRotation.x,unityRotation.y,unityRotation.z,unityRotation.w,out Omni.Logical.Quaternion logicalRotation)){
                throw new InvalidOperationException($"{info.Key}の傾斜回転をLogical型へ変換できません。");
            }

            logical.LocalRotation=logicalRotation;
            logical.SyncUnityTransform();

            if(info.HasRing&&ringMesh!=null&&ringMaterial!=null){
                CreateRing(body.transform,ringMesh,ringMaterial);
            }

            bindings.Add(new GalaxyBodyBinding{
                Island=islandName,
                BodyKey=info.Key,
                Body=logical,
            });
        }
        /// <summary>
        /// 土星の環を作ります。親（土星）の子として素のTransformで置きます。
        /// <para>
        /// 子にLogicalTransformを付けないのは、親がLogicalTransformであれば
        /// 子の素のTransformは葉として扱われ、親のスケール・回転がそのまま乗るためです
        /// （LogicalTransform→素Transform→LogicalTransformのサンドイッチだけが禁止です）。
        /// </para>
        /// </summary>
        private static void CreateRing(Transform bodyTransform,Mesh ringMesh,Material ringMaterial){
            var ring=new GameObject("Ring");
            ring.transform.SetParent(bodyTransform,false);
            ring.transform.localPosition=Vector3.zero;
            ring.transform.localRotation=Quaternion.identity;
            ring.transform.localScale=Vector3.one;

            MeshFilter filter=ring.AddComponent<MeshFilter>();
            filter.sharedMesh=ringMesh;
            MeshRenderer renderer=ring.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=ringMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
        }

        /// <summary>
        /// ポストプロセス用のVolumeを作ります。プロファイルはDemoのものを複製して使い、
        /// 既存アセットには一切触れません。
        /// </summary>
        private static void CreateVolume(){
            GalaxyAssetUtility.EnsureFolder(PostFxFolder);

            if(AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath)==null){
                if(AssetDatabase.LoadAssetAtPath<VolumeProfile>(SourceVolumeProfilePath)!=null){
                    AssetDatabase.CopyAsset(SourceVolumeProfilePath,VolumeProfilePath);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
            }

            VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if(profile==null){
                Debug.LogWarning("[Galaxy] ポストプロセスのプロファイルを用意できませんでした。ポスプロ無しで続行します。");
                return;
            }

            var volumeObject=new GameObject("Global Volume");
            Volume volume=volumeObject.AddComponent<Volume>();
            volume.isGlobal=true;
            volume.priority=1.0f;
            volume.sharedProfile=profile;
        }

        /// <summary>
        /// カメラリグを作ります。
        /// <para>
        /// 構成は Camera + UniversalAdditionalCameraData + RadialCamera + LogicalTransform です。
        /// LogicalTransformを付けるのは、カメラの論理位置を固定小数点のままワープ中心にして、
        /// 天体との差分を高精度で引くためです（付けないと1億km級の距離で精度が落ちます）。
        /// Cinemachineは併用できません（LogicalTransformはTransformの唯一の書き手である必要があります）。
        /// </para>
        /// </summary>
        private static (Camera,Omni.Logical.Transform) CreateCameraRig(){
            var cameraObject=new GameObject("Main Camera");
            cameraObject.tag="MainCamera";

            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.Skybox;
            camera.fieldOfView=48.0f;
            camera.nearClipPlane=0.3f;
            camera.farClipPlane=1000.0f;

            // 平行投影では対数ワープが恒等になり、天体が描かれません。必ず透視投影にします。
            camera.orthographic=false;

            UniversalAdditionalCameraData cameraData=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing=true;
            cameraData.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            cameraObject.AddComponent<AudioListener>();

            RadialCamera radial=cameraObject.AddComponent<RadialCamera>();

            // 設定は動作実績のある Scale.unity / CameraCombinationVerification.unity の
            // カメラに合わせています（mode=SmoothLinearLog, octaveStep=1, linearRadius=10,
            // nearClip=0.03 → ビュースケール M = 0.3/0.03 = 10）。
            // ショットごとに書き換えることはしません。参考シーンは固定値で動いています。
            radial.mode=RadialMode.SmoothLinearLog;
            radial.octaveStep=1.0f;
            radial.linearRadius=10.0f;
            radial.nearClip=Omni.Logical.ScalarField.FromString("0.03");
            radial.farClip=(Omni.Logical.ScalarField)Omni.Logical.Scalar.MaxValue;
            radial.autoRadialScale=true;

            var logical=cameraObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition=new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,NegateOrThrow(Meters("30000000")));
            logical.SyncUnityTransform();

            // 追加の座標補正コンポーネントは付けません。カメラがLogicalTransformを持つ構成では、
            // 位置の正本は固定小数点の論理座標側にあり、描画はそこから作る
            // camera-relative Radial描画が担うため、絶対float座標を持つ必要がありません。
            return (camera,logical);
        }

        /// <summary>
        /// キャプション用のCanvasを作ります。Screen Space Overlayなので対数ワープとは無関係で、
        /// 通常のTextMeshProUGUIがそのまま使えます。
        /// </summary>
        private static GalaxyCaptionController CreateCaptionCanvas(){
            var canvasObject=new GameObject("Caption Canvas");
            Canvas canvas=canvasObject.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=100;

            CanvasScaler scaler=canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920.0f,1080.0f);

            // 縦横どちらの比率変化にも均等に追従させます（4K・縦動画でも崩れにくくなります）。
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight=0.5f;

            TMP_FontAsset font=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if(font==null){
                Debug.LogWarning($"[Galaxy] フォントアセットが見つかりません: {FontAssetPath}");
            }

            CanvasGroup letterbox=CreateLetterbox(canvasObject.transform);
            (CanvasGroup titleGroup,TextMeshProUGUI titleText)=CreateTitleGroup(canvasObject.transform,font);
            (CanvasGroup lowerGroup,TextMeshProUGUI mainText,TextMeshProUGUI subText)=CreateLowerThird(canvasObject.transform,font);
            CreateCredit(canvasObject.transform,font);

            GalaxyCaptionController controller=canvasObject.AddComponent<GalaxyCaptionController>();
            controller.Configure(titleGroup,titleText,lowerGroup,mainText,subText,letterbox);
            return controller;
        }

        /// <summary>シネマスコープ風の黒帯を作ります。</summary>
        private static CanvasGroup CreateLetterbox(Transform parent){
            var group=new GameObject("Letterbox");
            RectTransform rect=group.AddComponent<RectTransform>();
            rect.SetParent(parent,false);
            StretchFull(rect);
            CanvasGroup canvasGroup=group.AddComponent<CanvasGroup>();
            canvasGroup.alpha=1.0f;
            canvasGroup.blocksRaycasts=false;
            canvasGroup.interactable=false;

            CreateBar(rect,"Top",new Vector2(0.0f,1.0f),new Vector2(1.0f,1.0f),new Vector2(0.0f,-1.0f));
            CreateBar(rect,"Bottom",new Vector2(0.0f,0.0f),new Vector2(1.0f,0.0f),new Vector2(0.0f,1.0f));
            return canvasGroup;
        }

        /// <summary>黒帯1本を作ります。</summary>
        private static void CreateBar(Transform parent,string name,Vector2 anchorMin,Vector2 anchorMax,Vector2 growDirection){
            const float BarHeight=118.0f;

            var bar=new GameObject(name);
            RectTransform rect=bar.AddComponent<RectTransform>();
            rect.SetParent(parent,false);
            rect.anchorMin=anchorMin;
            rect.anchorMax=anchorMax;
            rect.pivot=new Vector2(0.5f,anchorMin.y);
            rect.sizeDelta=new Vector2(0.0f,BarHeight);
            rect.anchoredPosition=new Vector2(0.0f,growDirection.y*BarHeight*0.5f-growDirection.y*BarHeight*0.5f);

            Image image=bar.AddComponent<Image>();
            image.color=Color.black;
            image.raycastTarget=false;
        }

        /// <summary>中央の大見出し（タイトル・エンドカード）を作ります。</summary>
        private static (CanvasGroup,TextMeshProUGUI) CreateTitleGroup(Transform parent,TMP_FontAsset font){
            var group=new GameObject("TitleGroup");
            RectTransform rect=group.AddComponent<RectTransform>();
            rect.SetParent(parent,false);
            StretchFull(rect);
            CanvasGroup canvasGroup=group.AddComponent<CanvasGroup>();
            canvasGroup.alpha=0.0f;
            canvasGroup.blocksRaycasts=false;

            TextMeshProUGUI text=CreateText(rect,"TitleText",font,86.0f,FontStyles.Bold,TextAlignmentOptions.Center);
            RectTransform textRect=text.rectTransform;
            textRect.anchorMin=new Vector2(0.1f,0.5f);
            textRect.anchorMax=new Vector2(0.9f,0.5f);
            textRect.pivot=new Vector2(0.5f,0.5f);
            textRect.sizeDelta=new Vector2(0.0f,180.0f);
            textRect.anchoredPosition=Vector2.zero;
            text.characterSpacing=8.0f;
            return (canvasGroup,text);
        }

        /// <summary>画面下部のキャプション（メイン＋補足）を作ります。</summary>
        private static (CanvasGroup,TextMeshProUGUI,TextMeshProUGUI) CreateLowerThird(Transform parent,TMP_FontAsset font){
            var group=new GameObject("LowerThirdGroup");
            RectTransform rect=group.AddComponent<RectTransform>();
            rect.SetParent(parent,false);
            StretchFull(rect);
            CanvasGroup canvasGroup=group.AddComponent<CanvasGroup>();
            canvasGroup.alpha=0.0f;
            canvasGroup.blocksRaycasts=false;

            TextMeshProUGUI main=CreateText(rect,"CaptionMain",font,54.0f,FontStyles.Bold,TextAlignmentOptions.Center);
            RectTransform mainRect=main.rectTransform;
            mainRect.anchorMin=new Vector2(0.08f,0.0f);
            mainRect.anchorMax=new Vector2(0.92f,0.0f);
            mainRect.pivot=new Vector2(0.5f,0.0f);
            mainRect.sizeDelta=new Vector2(0.0f,72.0f);

            // 黒帯(118)より内側へ置きます。
            mainRect.anchoredPosition=new Vector2(0.0f,196.0f);

            TextMeshProUGUI sub=CreateText(rect,"CaptionSub",font,34.0f,FontStyles.Normal,TextAlignmentOptions.Center);
            sub.color=new Color(0.78f,0.84f,0.95f,1.0f);
            RectTransform subRect=sub.rectTransform;
            subRect.anchorMin=new Vector2(0.08f,0.0f);
            subRect.anchorMax=new Vector2(0.92f,0.0f);
            subRect.pivot=new Vector2(0.5f,0.0f);
            subRect.sizeDelta=new Vector2(0.0f,48.0f);
            subRect.anchoredPosition=new Vector2(0.0f,148.0f);

            return (canvasGroup,main,sub);
        }

        /// <summary>右下のクレジット表記を作ります（CC BY 4.0の帰属表示）。</summary>
        private static void CreateCredit(Transform parent,TMP_FontAsset font){
            TextMeshProUGUI credit=CreateText(parent,"Credit",font,20.0f,FontStyles.Normal,TextAlignmentOptions.BottomRight);
            credit.text="Planetary textures: Solar System Scope (CC BY 4.0)";
            credit.color=new Color(0.65f,0.7f,0.8f,0.75f);
            RectTransform rect=credit.rectTransform;
            rect.anchorMin=new Vector2(0.5f,0.0f);
            rect.anchorMax=new Vector2(1.0f,0.0f);
            rect.pivot=new Vector2(1.0f,0.0f);
            rect.sizeDelta=new Vector2(-40.0f,30.0f);
            rect.anchoredPosition=new Vector2(-40.0f,24.0f);
        }

        /// <summary>TextMeshProUGUIを1つ作ります。</summary>
        private static TextMeshProUGUI CreateText(Transform parent,string name,TMP_FontAsset font,float fontSize,FontStyles style,TextAlignmentOptions alignment){
            var textObject=new GameObject(name);
            RectTransform rect=textObject.AddComponent<RectTransform>();
            rect.SetParent(parent,false);

            TextMeshProUGUI text=textObject.AddComponent<TextMeshProUGUI>();
            if(font!=null){
                text.font=font;
            }

            text.fontSize=fontSize;
            text.fontStyle=style;
            text.alignment=alignment;
            text.color=Color.white;
            text.raycastTarget=false;
            text.text=string.Empty;
            text.textWrappingMode=TextWrappingModes.Normal;
            return text;
        }

        /// <summary>RectTransformを親いっぱいに広げます。</summary>
        private static void StretchFull(RectTransform rect){
            rect.anchorMin=Vector2.zero;
            rect.anchorMax=Vector2.one;
            rect.pivot=new Vector2(0.5f,0.5f);
            rect.offsetMin=Vector2.zero;
            rect.offsetMax=Vector2.zero;
        }

        /// <summary>
        /// BGM・効果音のAudioSourceを作ります。音源が未設定でも無音で動きます。
        /// </summary>
        private static GalaxyAudioController CreateAudio(){
            var audioObject=new GameObject("Galaxy Audio");

            AudioSource music=audioObject.AddComponent<AudioSource>();
            music.playOnAwake=false;
            music.loop=false;

            // 画面全体に均一に鳴らすため2Dにします。
            music.spatialBlend=0.0f;

            AudioSource effects=audioObject.AddComponent<AudioSource>();
            effects.playOnAwake=false;
            effects.loop=false;
            effects.spatialBlend=0.0f;

            GalaxyAudioController controller=audioObject.AddComponent<GalaxyAudioController>();
            controller.Configure(music,effects);
            return controller;
        }

        /// <summary>
        /// 進行役を作ります。既定はStandard(75秒)で、Play開始と同時に再生されます。
        /// </summary>
        private static void CreateDirector(GalaxyShowDefinition[] shows,Camera camera,Omni.Logical.Transform cameraPose,GalaxyCaptionController caption,GalaxyAudioController audio,GalaxyBodyBinding[] bindings,Transform[] islandRoots,Light keyLight){
            var directorObject=new GameObject("Galaxy Director");

            GalaxyBodyRegistry registry=directorObject.AddComponent<GalaxyBodyRegistry>();
            registry.Configure(bindings,islandRoots);

            GalaxyDirector director=directorObject.AddComponent<GalaxyDirector>();

            GalaxyShowDefinition defaultShow=null;
            if(shows!=null&&shows.Length>1){
                defaultShow=shows[1];
            }

            director.Configure(defaultShow,camera,cameraPose,caption,audio,registry,keyLight);
        }
        private static Omni.Logical.Scalar Meters(string text){
            if(!Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value)){
                throw new InvalidOperationException($"Logical距離を解析できません: {text}");
            }

            return value;
        }

        private static Omni.Logical.Scalar AddOrThrow(in Omni.Logical.Scalar left,in Omni.Logical.Scalar right){
            if(!Omni.Logical.Scalar.TryAdd(left,right,out Omni.Logical.Scalar result)){
                throw new InvalidOperationException("Logical距離の加算が範囲を超えました。");
            }

            return result;
        }

        private static Omni.Logical.Scalar NegateOrThrow(in Omni.Logical.Scalar value){
            if(!Omni.Logical.Scalar.TryNegate(value,out Omni.Logical.Scalar result)){
                throw new InvalidOperationException("Logical距離の符号反転が範囲を超えました。");
            }

            return result;
        }

        private static Omni.Logical.Scalar MultiplyByFloatOrThrow(in Omni.Logical.Scalar value,float factor){
            if(!Omni.Logical.Scalar.TryFromFloat(factor,out Omni.Logical.Scalar logicalFactor)||
                !Omni.Logical.Scalar.TryMultiply(value,logicalFactor,out Omni.Logical.Scalar result)){
                throw new InvalidOperationException("Logical距離の倍率計算に失敗しました。");
            }

            return result;
        }
    }
}
