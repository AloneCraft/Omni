using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>
    /// S05と実Galaxyの差分を累積レベルへ分解し、二分探索できる中間Sceneを生成します。
    /// </summary>
    /// <remarks>
    /// 元Galaxy、Mesh、Material、Shaderは変更しません。生成対象は
    /// <c>Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/GalaxyIntermediate</c>だけです。
    /// </remarks>
    [InitializeOnLoad]
    public static class OmniGalaxyIntermediateSceneBuilder
    {
        public const string SceneDirectory =
            "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/GalaxyIntermediate";
        public const string SourceStagePath =
            "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/S05_GalaxyRepresentativeBrg.unity";
        public const string GalaxyPath = "Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity";

        public static readonly string[] ScenePaths =
        {
            SceneDirectory + "/S06_ActualGalaxyAssets.unity",
            SceneDirectory + "/S07_DuplicateNameIslands.unity",
            SceneDirectory + "/S08A_TransparentRingsOnly.unity",
            SceneDirectory + "/S08B_AmbientFlatBaseline.unity",
            SceneDirectory + "/S08C_GalaxySkyboxMaterialFlat.unity",
            SceneDirectory + "/S08_TransparentRingAndSkybox.unity",
            SceneDirectory + "/S09A_GalaxyLineupOnly.unity",
            SceneDirectory + "/S09B_GalaxyAllIslands.unity",
            SceneDirectory + "/S09C_GalaxyCameraVolume.unity",
            SceneDirectory + "/S09D_GalaxyCaptionCanvas.unity",
            SceneDirectory + "/S09_GalaxyHierarchyDirectorDisabled.unity",
            SceneDirectory + "/S10_GalaxyCloneDirectorEnabled.unity",
            SceneDirectory + "/S10A_GalaxyDirectorCaptionNeverActivated.unity",
        };
        public const string SkyboxCoupledScenePath =
            SceneDirectory + "/S08X_GalaxySkyboxAmbientCoupled.unity";
        public const string KeyLightFlatScenePath =
            SceneDirectory + "/S08Y_GalaxyKeyLightFlat.unity";
        public const string KeyLightSkyboxFlatScenePath =
            SceneDirectory + "/S08Z_GalaxyKeyLightSkyboxFlat.unity";
        public const string ExactLineupScenePath =
            SceneDirectory + "/S08D_ExactGalaxyLineup.unity";
        public const string ExactUniverseScenePath =
            SceneDirectory + "/S08E_ExactGalaxyUniverse.unity";
        public const string GalaxyShellSyntheticUniverseScenePath =
            SceneDirectory + "/S08F_GalaxyShellSyntheticUniverse.unity";
        public const string ExactMoonScenePath =
            SceneDirectory + "/S08G_ExactGalaxyMoonOnly.unity";
        public const string ExactLineupWithoutMoonScenePath =
            SceneDirectory + "/S08H_ExactGalaxyLineupWithoutMoon.unity";
        public const string SyntheticLineupOnlyScenePath =
            SceneDirectory + "/S08J_SyntheticLineupOnly.unity";
        public const string ExactMoonInnerHalfScenePath =
            SceneDirectory + "/S08K_ExactMoonInnerHalf.unity";
        public const string ExactMoonOuterHalfScenePath =
            SceneDirectory + "/S08L_ExactMoonOuterHalf.unity";
        public const string ExactMoonMercuryMarsScenePath =
            SceneDirectory + "/S08M_ExactMoonMercuryMars.unity";
        public const string ExactMoonVenusEarthScenePath =
            SceneDirectory + "/S08N_ExactMoonVenusEarth.unity";
        public const string ExactMoonMercuryScenePath =
            SceneDirectory + "/S08O_ExactMoonMercury.unity";
        public const string ExactMoonMarsScenePath =
            SceneDirectory + "/S08P_ExactMoonMars.unity";
        public const string ExactMercurySpatialMarsRenderingScenePath =
            SceneDirectory + "/S08Q_ExactMercurySpatialMarsRendering.unity";
        public const string SyntheticMercurySpatialExactRenderingScenePath =
            SceneDirectory + "/S08R_SyntheticMercurySpatialExactRendering.unity";
        public const string ExactMercuryPoseWithColliderScenePath =
            SceneDirectory + "/S08S_ExactMercuryPoseWithCollider.unity";
        public const string SyntheticMercuryPoseWithoutColliderScenePath =
            SceneDirectory + "/S08T_SyntheticMercuryPoseWithoutCollider.unity";
        public const string ExactMercuryPositionScenePath =
            SceneDirectory + "/S08U_ExactMercuryPosition.unity";
        public const string ExactMercuryRotationScaleScenePath =
            SceneDirectory + "/S08V_ExactMercuryRotationScale.unity";
        public const string ExactMercuryPositionRotationScenePath =
            SceneDirectory + "/S08W_ExactMercuryPositionRotation.unity";
        public const string ExactMercuryPositionScaleScenePath =
            SceneDirectory + "/S08X1_ExactMercuryPositionScale.unity";
[global::UnityEngine.Serialization.FormerlySerializedAs("LogicalExactNativeSyntheticScenePath")]
        public const string ExactNativeSyntheticScenePath =
            SceneDirectory + "/S08Y1_LogicalExactNativeSynthetic.unity";
[global::UnityEngine.Serialization.FormerlySerializedAs("LogicalSyntheticNativeExactScenePath")]
        public const string SyntheticNativeExactScenePath =
            SceneDirectory + "/S08Z1_LogicalSyntheticNativeExact.unity";

        private static readonly string[] InnerLineupBodyNames =
        {
            "Mercury", "Mars", "Venus", "Earth",
        };

        private static readonly string[] OuterLineupBodyNames =
        {
            "Neptune", "Uranus", "Saturn", "Jupiter", "Sun",
        };

        private static readonly string[] MercuryMarsBodyNames =
        {
            "Mercury", "Mars",
        };

        private static readonly string[] VenusEarthBodyNames =
        {
            "Venus", "Earth",
        };

        private static readonly string[] MercuryBodyName = { "Mercury" };
        private static readonly string[] MarsBodyName = { "Mars" };

        private const string RequestRelativePath =
            "Temp/OmniGalaxyIntermediateStages/build.request";
        private const string ResponseRelativePath =
            "Temp/OmniGalaxyIntermediateStages/build.response";
        private const string StandardSpherePath =
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Meshes/GalaxySphere_512x256.asset";
        private const string HighSpherePath =
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Meshes/GalaxySphere_1024x512.asset";
        private static readonly string RingMeshPath =
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Meshes/GalaxyRing.asset";
        private static readonly string RingMaterialPath =
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Materials/GalaxyRing.mat";
        private const string SkyboxMaterialPath =
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Materials/GalaxyStars.mat";

        private static readonly HashSet<string> BodyNames = new(StringComparer.Ordinal)
        {
            "Moon", "Mercury", "Mars", "Venus", "Earth",
            "Neptune", "Uranus", "Saturn", "Jupiter", "Sun",
        };

        private static bool s_Building;

        static OmniGalaxyIntermediateSceneBuilder()
        {
            EditorApplication.delayCall += ProcessPendingRequest;
            EditorApplication.projectChanged -= ProcessPendingRequest;
            EditorApplication.projectChanged += ProcessPendingRequest;
        }

        /// <summary>
        /// レベル0のS05からレベル6の実Galaxyまで、累積レベル1～5を生成します。
        /// </summary>
        public static string BuildAll()
        {
            if (s_Building)
            {
                throw new InvalidOperationException("Galaxy intermediate build is already running.");
            }

            Scene original = SceneManager.GetActiveScene();
            if (original.IsValid() && original.isLoaded && original.isDirty)
            {
                throw new InvalidOperationException(
                    "A loaded Scene has unsaved changes. Intermediate Scenes were not rebuilt.");
            }
            string reopenPath = original.IsValid() ? original.path : string.Empty;

            s_Building = true;
            try
            {
                EnsureFolder(SceneDirectory);
                DeleteGeneratedSceneIfPresent(
                    SceneDirectory + "/S08B_GalaxySkyboxMaterial.unity");
                DeleteGeneratedSceneIfPresent(
                    SceneDirectory + "/S08C_GalaxyAmbientMode.unity");

                // L1: S05へ実Galaxyの高分割MeshとMaterialだけを適用します。
                Scene level1 = CopyAndOpen(SourceStagePath, ScenePaths[0]);
                AddMarker(level1, "Stage_06_ActualGalaxyAssets");
                AddMarker(level1, "Bisection_Level_01_Assets");
                UpgradeToGalaxyAssets(level1);
                Save(level1, ScenePaths[0]);

                // L2: L1へ重複名を持つ比較・距離Island階層を追加します。
                Scene level2 = CopyAndOpen(ScenePaths[0], ScenePaths[1]);
                AddMarker(level2, "Stage_07_DuplicateNameIslands");
                AddMarker(level2, "Bisection_Level_02_Hierarchy");
                AddDuplicateIslands(level2);
                Save(level2, ScenePaths[1]);

                // L3: 透明Ringだけを追加し、Skyboxの影響と分離します。
                Scene level3 = CopyAndOpen(ScenePaths[1], ScenePaths[2]);
                AddMarker(level3, "Stage_08A_TransparentRingsOnly");
                AddMarker(level3, "Bisection_Level_03_TransparentRings");
                AddRings(level3);
                Save(level3, ScenePaths[2]);

                // 比較枝: AmbientMode=SkyboxのままGalaxy skyboxだけを差し替えます。
                Scene coupled = CopyAndOpen(ScenePaths[2], SkyboxCoupledScenePath);
                AddMarker(coupled, "Stage_08X_GalaxySkyboxAmbientCoupled");
                AddMarker(coupled, "Bisection_Branch_SkyboxAmbientCoupled");
                ApplyGalaxySkyboxMaterial();
                Save(coupled, SkyboxCoupledScenePath);

                // L4: 既定Skyboxを維持し、AmbientModeだけをFlatへ変更します。
                Scene level4 = CopyAndOpen(ScenePaths[2], ScenePaths[3]);
                AddMarker(level4, "Stage_08B_AmbientFlatBaseline");
                AddMarker(level4, "Bisection_Level_04_AmbientFlatBaseline");
                ApplyGalaxyAmbientMode();
                Save(level4, ScenePaths[3]);

                // 累積本線: Galaxy Key Lightだけを追加し、その次にSkyboxを追加します。
                // 暗いSkyboxを先に入れると、実Galaxyには存在する照明が無い人工的な失敗Sceneに
                // なるため、実Sceneと同じ依存順序（Light -> Skybox -> Ambient色）を固定します。
                Scene keyLight = CopyAndOpen(ScenePaths[3], KeyLightFlatScenePath);
                AddMarker(keyLight, "Stage_08Y_GalaxyKeyLightFlat");
                AddMarker(keyLight, "Bisection_Level_05_GalaxyKeyLightFlat");
                AddGalaxyRootClone(keyLight, "Key Light");
                Save(keyLight, KeyLightFlatScenePath);

                Scene keyLightSkybox = CopyAndOpen(
                    KeyLightFlatScenePath, KeyLightSkyboxFlatScenePath);
                AddMarker(keyLightSkybox, "Stage_08Z_GalaxyKeyLightSkyboxFlat");
                AddMarker(keyLightSkybox, "Bisection_Level_06_GalaxyKeyLightSkyboxFlat");
                ApplyGalaxySkyboxMaterial();
                Save(keyLightSkybox, KeyLightSkyboxFlatScenePath);

                // 比較枝: Key LightなしでSkybox Material参照だけを変更します。
                // 表示欠落の合否には使わず、照明とSkyboxの寄与分離にだけ使います。
                Scene level5 = CopyAndOpen(ScenePaths[3], ScenePaths[4]);
                AddMarker(level5, "Stage_08C_GalaxySkyboxMaterialFlat");
                AddMarker(level5, "Bisection_Branch_GalaxySkyboxWithoutKeyLight");
                ApplyGalaxySkyboxMaterial();
                Save(level5, ScenePaths[4]);

                // 累積本線: Light + SkyboxへAmbient色だけをGalaxy値へ変更します。
                Scene level6 = CopyAndOpen(KeyLightSkyboxFlatScenePath, ScenePaths[5]);
                AddMarker(level6, "Stage_08_TransparentRingAndSkybox");
                AddMarker(level6, "Bisection_Level_07_GalaxyAmbientColor");
                ApplyGalaxyAmbientColor();
                Save(level6, ScenePaths[5]);

                // L7: 実GalaxyのUniverseを使い、LineupだけActiveにします。UI等は停止します。
                Scene level7 = CopyAndOpen(GalaxyPath, ScenePaths[6]);
                AddMarker(level7, "Stage_09A_GalaxyLineupOnly");
                AddMarker(level7, "Bisection_Level_07_FullUniverseLineupOnly");
                SetGalaxyDirectorEnabled(level7, false);
                SetUniverseIslandsActive(level7, allActive: false);
                SetGalaxyAuxiliaryRoots(level7, cameraAndVolume: false, caption: false,
                    audio: false, directorRoot: false);
                Save(level7, ScenePaths[6]);

                // S08合格/S09A失敗の差を補集合で二分します。
                // D: S08のScene/Universeを維持し、Lineup subtreeだけを実Galaxyへ置換。
                Scene exactLineup = CopyAndOpen(ScenePaths[5], ExactLineupScenePath);
                ReplaceTransformFromScene(
                    exactLineup,
                    GalaxyPath,
                    sourceName: "Lineup",
                    destinationName: "Lineup",
                    destinationParentName: "Universe");
                // S09Aと同じActive集合へ揃え、Lineup subtree以外のRepresentativeStarsや
                // Pair/Distance islandを比較条件へ混入させません。
                SetUniverseIslandsActive(exactLineup, allActive: false);
                AddMarker(exactLineup, "Stage_08D_ExactGalaxyLineup");
                AddMarker(exactLineup, "Bisection_Hybrid_ExactLineupOnly");
                Save(exactLineup, ExactLineupScenePath);

                // E: S08のScene shellを維持し、Universe root全体を実Galaxyへ置換。
                Scene exactUniverse = CopyAndOpen(ScenePaths[5], ExactUniverseScenePath);
                ReplaceTransformFromScene(
                    exactUniverse,
                    GalaxyPath,
                    sourceName: "Universe",
                    destinationName: "Universe",
                    destinationParentName: null);
                SetUniverseIslandsActive(exactUniverse, allActive: false);
                AddMarker(exactUniverse, "Stage_08E_ExactGalaxyUniverse");
                AddMarker(exactUniverse, "Bisection_Hybrid_ExactUniverse");
                Save(exactUniverse, ExactUniverseScenePath);

                // F: 反対側の補集合。S09AのGalaxy shellを維持し、Universeだけを
                // 合格済みS08へ戻します。E/Fの合否でUniverse内外を一度に分離できます。
                Scene syntheticUniverse = CopyAndOpen(
                    ScenePaths[6], GalaxyShellSyntheticUniverseScenePath);
                ReplaceTransformFromScene(
                    syntheticUniverse,
                    ScenePaths[5],
                    sourceName: "Universe",
                    destinationName: "Universe",
                    destinationParentName: null);
                AddMarker(syntheticUniverse, "Stage_08F_GalaxyShellSyntheticUniverse");
                AddMarker(syntheticUniverse, "Bisection_Hybrid_GalaxyShell");
                Save(syntheticUniverse, GalaxyShellSyntheticUniverseScenePath);

                // Lineup差分をMoon subtreeと残りへ二分します。
                Scene exactMoon = CopyAndOpen(ScenePaths[5], ExactMoonScenePath);
                ReplaceTransformPathFromScene(
                    exactMoon,
                    GalaxyPath,
                    sourcePath: "Universe/Lineup/Moon",
                    destinationPath: "Universe/Lineup/Moon");
                SetUniverseIslandsActive(exactMoon, allActive: false);
                AddMarker(exactMoon, "Stage_08G_ExactGalaxyMoonOnly");
                AddMarker(exactMoon, "Bisection_Hybrid_ExactMoonOnly");
                Save(exactMoon, ExactMoonScenePath);

                Scene exactLineupWithoutMoon = CopyAndOpen(
                    ExactLineupScenePath, ExactLineupWithoutMoonScenePath);
                ReplaceTransformPathFromScene(
                    exactLineupWithoutMoon,
                    ScenePaths[5],
                    sourcePath: "Universe/Lineup/Moon",
                    destinationPath: "Universe/Lineup/Moon");
                SetUniverseIslandsActive(exactLineupWithoutMoon, allActive: false);
                AddMarker(
                    exactLineupWithoutMoon,
                    "Stage_08H_ExactGalaxyLineupWithoutMoon");
                AddMarker(
                    exactLineupWithoutMoon,
                    "Bisection_Hybrid_ExactLineupWithoutMoon");
                Save(exactLineupWithoutMoon, ExactLineupWithoutMoonScenePath);

                // Active集合だけをS09Aと同じLineup限定へ揃えた合成基準です。
                // G/Hが失敗してJが合格した場合だけ、Exact subtree差と判定できます。
                Scene syntheticLineupOnly = CopyAndOpen(
                    ScenePaths[5], SyntheticLineupOnlyScenePath);
                SetUniverseIslandsActive(syntheticLineupOnly, allActive: false);
                AddMarker(syntheticLineupOnly, "Stage_08J_SyntheticLineupOnly");
                AddMarker(syntheticLineupOnly, "Bisection_Control_LineupOnly");
                Save(syntheticLineupOnly, SyntheticLineupOnlyScenePath);

                // Exact Moon単体は合格し、Exact Moon + 全Lineupで失敗したため、残り9体を
                // 内側4体/外側5体へ二分します。非選択側はS08の合成体を維持します。
                Scene exactMoonInnerHalf = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonInnerHalfScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonInnerHalf, GalaxyPath, InnerLineupBodyNames);
                SetUniverseIslandsActive(exactMoonInnerHalf, allActive: false);
                AddMarker(exactMoonInnerHalf, "Stage_08K_ExactMoonInnerHalf");
                AddMarker(exactMoonInnerHalf, "Bisection_ExactMoon_InnerHalf");
                Save(exactMoonInnerHalf, ExactMoonInnerHalfScenePath);

                Scene exactMoonOuterHalf = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonOuterHalfScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonOuterHalf, GalaxyPath, OuterLineupBodyNames);
                SetUniverseIslandsActive(exactMoonOuterHalf, allActive: false);
                AddMarker(exactMoonOuterHalf, "Stage_08L_ExactMoonOuterHalf");
                AddMarker(exactMoonOuterHalf, "Bisection_ExactMoon_OuterHalf");
                Save(exactMoonOuterHalf, ExactMoonOuterHalfScenePath);

                // 失敗した内側4体をさらに2体ずつへ二分します。
                Scene exactMoonMercuryMars = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonMercuryMarsScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonMercuryMars, GalaxyPath, MercuryMarsBodyNames);
                SetUniverseIslandsActive(exactMoonMercuryMars, allActive: false);
                AddMarker(exactMoonMercuryMars, "Stage_08M_ExactMoonMercuryMars");
                AddMarker(exactMoonMercuryMars, "Bisection_ExactMoon_MercuryMars");
                Save(exactMoonMercuryMars, ExactMoonMercuryMarsScenePath);

                Scene exactMoonVenusEarth = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonVenusEarthScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonVenusEarth, GalaxyPath, VenusEarthBodyNames);
                SetUniverseIslandsActive(exactMoonVenusEarth, allActive: false);
                AddMarker(exactMoonVenusEarth, "Stage_08N_ExactMoonVenusEarth");
                AddMarker(exactMoonVenusEarth, "Bisection_ExactMoon_VenusEarth");
                Save(exactMoonVenusEarth, ExactMoonVenusEarthScenePath);

                Scene exactMoonMercury = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonMercuryScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonMercury, GalaxyPath, MercuryBodyName);
                SetUniverseIslandsActive(exactMoonMercury, allActive: false);
                AddMarker(exactMoonMercury, "Stage_08O_ExactMoonMercury");
                AddMarker(exactMoonMercury, "Bisection_ExactMoon_Mercury");
                Save(exactMoonMercury, ExactMoonMercuryScenePath);

                Scene exactMoonMars = CopyAndOpen(
                    ExactMoonScenePath, ExactMoonMarsScenePath);
                ReplaceLineupBodiesFromScene(
                    exactMoonMars, GalaxyPath, MarsBodyName);
                SetUniverseIslandsActive(exactMoonMars, allActive: false);
                AddMarker(exactMoonMars, "Stage_08P_ExactMoonMars");
                AddMarker(exactMoonMars, "Bisection_ExactMoon_Mars");
                Save(exactMoonMars, ExactMoonMarsScenePath);

                // Mercury単体で再現した条件を、空間状態と描画状態へさらに二分します。
                // Q: exact MercuryのTransform/LogicalTransform/Collider構成 +
                //    既知合格のexact Mars Mesh/Renderer/Material。
                Scene exactMercurySpatialMarsRendering = CopyAndOpen(
                    ExactMoonScenePath, ExactMercurySpatialMarsRenderingScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercurySpatialMarsRendering,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: true,
                    copySpatialScale: true,
                    copyColliderState: true);
                SetUniverseIslandsActive(
                    exactMercurySpatialMarsRendering, allActive: false);
                AddMarker(
                    exactMercurySpatialMarsRendering,
                    "Stage_08Q_ExactMercurySpatialMarsRendering");
                AddMarker(
                    exactMercurySpatialMarsRendering,
                    "Bisection_ExactMercurySpatial_MarsRendering");
                Save(
                    exactMercurySpatialMarsRendering,
                    ExactMercurySpatialMarsRenderingScenePath);

                // R: S08合成MercuryのTransform/LogicalTransform/Collider構成 +
                //    exact Mercury Mesh/Renderer/Material。
                Scene syntheticMercurySpatialExactRendering = CopyAndOpen(
                    ExactMoonScenePath, SyntheticMercurySpatialExactRenderingScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    syntheticMercurySpatialExactRendering,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mercury",
                    copySpatialPosition: false,
                    copySpatialRotation: false,
                    copySpatialScale: false,
                    copyColliderState: false);
                SetUniverseIslandsActive(
                    syntheticMercurySpatialExactRendering, allActive: false);
                AddMarker(
                    syntheticMercurySpatialExactRendering,
                    "Stage_08R_SyntheticMercurySpatialExactRendering");
                AddMarker(
                    syntheticMercurySpatialExactRendering,
                    "Bisection_SyntheticMercurySpatial_ExactRendering");
                Save(
                    syntheticMercurySpatialExactRendering,
                    SyntheticMercurySpatialExactRenderingScenePath);

                // Qの空間条件をさらに、poseとCollider有無へ二分します。
                Scene exactMercuryPoseWithCollider = CopyAndOpen(
                    ExactMoonScenePath, ExactMercuryPoseWithColliderScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercuryPoseWithCollider,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: true,
                    copySpatialScale: true,
                    copyColliderState: false);
                SetUniverseIslandsActive(
                    exactMercuryPoseWithCollider, allActive: false);
                AddMarker(
                    exactMercuryPoseWithCollider,
                    "Stage_08S_ExactMercuryPoseWithCollider");
                AddMarker(
                    exactMercuryPoseWithCollider,
                    "Bisection_ExactMercuryPose_ColliderPresent");
                Save(
                    exactMercuryPoseWithCollider,
                    ExactMercuryPoseWithColliderScenePath);

                Scene syntheticMercuryPoseWithoutCollider = CopyAndOpen(
                    ExactMoonScenePath, SyntheticMercuryPoseWithoutColliderScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    syntheticMercuryPoseWithoutCollider,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: false,
                    copySpatialRotation: false,
                    copySpatialScale: false,
                    copyColliderState: true);
                SetUniverseIslandsActive(
                    syntheticMercuryPoseWithoutCollider, allActive: false);
                AddMarker(
                    syntheticMercuryPoseWithoutCollider,
                    "Stage_08T_SyntheticMercuryPoseWithoutCollider");
                AddMarker(
                    syntheticMercuryPoseWithoutCollider,
                    "Bisection_SyntheticMercuryPose_ColliderAbsent");
                Save(
                    syntheticMercuryPoseWithoutCollider,
                    SyntheticMercuryPoseWithoutColliderScenePath);

                // 失敗したexact poseを、位置と回転+スケールへ二分します。
                Scene exactMercuryPosition = CopyAndOpen(
                    ExactMoonScenePath, ExactMercuryPositionScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercuryPosition,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: false,
                    copySpatialScale: false,
                    copyColliderState: false);
                SetUniverseIslandsActive(exactMercuryPosition, allActive: false);
                AddMarker(exactMercuryPosition, "Stage_08U_ExactMercuryPosition");
                AddMarker(exactMercuryPosition, "Bisection_ExactMercury_Position");
                Save(exactMercuryPosition, ExactMercuryPositionScenePath);

                Scene exactMercuryRotationScale = CopyAndOpen(
                    ExactMoonScenePath, ExactMercuryRotationScaleScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercuryRotationScale,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: false,
                    copySpatialRotation: true,
                    copySpatialScale: true,
                    copyColliderState: false);
                SetUniverseIslandsActive(exactMercuryRotationScale, allActive: false);
                AddMarker(
                    exactMercuryRotationScale,
                    "Stage_08V_ExactMercuryRotationScale");
                AddMarker(
                    exactMercuryRotationScale,
                    "Bisection_ExactMercury_RotationScale");
                Save(
                    exactMercuryRotationScale,
                    ExactMercuryRotationScaleScenePath);

                // U/Vの双方が単独合格したため、exact positionとの相互作用を
                // rotationとscaleへ再度二分します。
                Scene exactMercuryPositionRotation = CopyAndOpen(
                    ExactMoonScenePath, ExactMercuryPositionRotationScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercuryPositionRotation,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: true,
                    copySpatialScale: false,
                    copyColliderState: false);
                SetUniverseIslandsActive(
                    exactMercuryPositionRotation, allActive: false);
                AddMarker(
                    exactMercuryPositionRotation,
                    "Stage_08W_ExactMercuryPositionRotation");
                AddMarker(
                    exactMercuryPositionRotation,
                    "Bisection_ExactMercury_PositionRotation");
                Save(
                    exactMercuryPositionRotation,
                    ExactMercuryPositionRotationScenePath);

                Scene exactMercuryPositionScale = CopyAndOpen(
                    ExactMoonScenePath, ExactMercuryPositionScaleScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    exactMercuryPositionScale,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: false,
                    copySpatialScale: true,
                    copyColliderState: false);
                SetUniverseIslandsActive(
                    exactMercuryPositionScale, allActive: false);
                AddMarker(
                    exactMercuryPositionScale,
                    "Stage_08X1_ExactMercuryPositionScale");
                AddMarker(
                    exactMercuryPositionScale,
                    "Bisection_ExactMercury_PositionScale");
                Save(
                    exactMercuryPositionScale,
                    ExactMercuryPositionScaleScenePath);

                // X1の位置×Scaleを、論理正本とUnity native Transform proxyへ二分します。
                // 診断SceneではLogicalTransformを無効化し、OnEnable/Updateが保存proxyを
                // 再同期しない状態でBRGが論理値を直接解決できるかも同時に確認します。
                Scene logicalExactNativeSynthetic = CopyAndOpen(
                    ExactMoonScenePath, ExactNativeSyntheticScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    logicalExactNativeSynthetic,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: true,
                    copySpatialRotation: false,
                    copySpatialScale: true,
                    copyColliderState: false,
                    copyNativePosition: false,
                    copyNativeRotation: false,
                    copyNativeScale: false,
                    disableComponent: true);
                SetUniverseIslandsActive(
                    logicalExactNativeSynthetic, allActive: false);
                AddMarker(
                    logicalExactNativeSynthetic,
                    "Stage_08Y1_LogicalExactNativeSynthetic");
                AddMarker(
                    logicalExactNativeSynthetic,
                    "Bisection_LogicalExact_NativeSynthetic");
                Save(
                    logicalExactNativeSynthetic,
                    ExactNativeSyntheticScenePath);

                Scene logicalSyntheticNativeExact = CopyAndOpen(
                    ExactMoonScenePath, SyntheticNativeExactScenePath);
                ApplyLineupBodyComponentMixFromGalaxy(
                    logicalSyntheticNativeExact,
                    destinationBodyName: "Mercury",
                    spatialSourceBodyName: "Mercury",
                    renderingSourceBodyName: "Mars",
                    copySpatialPosition: false,
                    copySpatialRotation: false,
                    copySpatialScale: false,
                    copyColliderState: false,
                    copyNativePosition: true,
                    copyNativeRotation: false,
                    copyNativeScale: true,
                    disableComponent: true);
                SetUniverseIslandsActive(
                    logicalSyntheticNativeExact, allActive: false);
                AddMarker(
                    logicalSyntheticNativeExact,
                    "Stage_08Z1_LogicalSyntheticNativeExact");
                AddMarker(
                    logicalSyntheticNativeExact,
                    "Bisection_LogicalSynthetic_NativeExact");
                Save(
                    logicalSyntheticNativeExact,
                    SyntheticNativeExactScenePath);

                // L8: 全Islandを同時Activeにして、重なりと重複名だけを追加します。
                Scene level8 = CopyAndOpen(ScenePaths[6], ScenePaths[7]);
                AddMarker(level8, "Stage_09B_GalaxyAllIslands");
                AddMarker(level8, "Bisection_Level_08_AllIslands");
                SetUniverseIslandsActive(level8, allActive: true);
                Save(level8, ScenePaths[7]);

                // L9: Main CameraとGlobal Volumeだけを追加します。
                Scene level9 = CopyAndOpen(ScenePaths[7], ScenePaths[8]);
                AddMarker(level9, "Stage_09C_GalaxyCameraVolume");
                AddMarker(level9, "Bisection_Level_09_CameraVolume");
                SetGalaxyAuxiliaryRoots(level9, cameraAndVolume: true, caption: false,
                    audio: false, directorRoot: false);
                Save(level9, ScenePaths[8]);

                // L10: Caption Canvasだけを追加し、Scene View入力遮蔽を独立検証します。
                Scene level10 = CopyAndOpen(ScenePaths[8], ScenePaths[9]);
                AddMarker(level10, "Stage_09D_GalaxyCaptionCanvas");
                AddMarker(level10, "Bisection_Level_10_CaptionCanvas");
                SetGalaxyAuxiliaryRoots(level10, cameraAndVolume: true, caption: true,
                    audio: false, directorRoot: false);
                Save(level10, ScenePaths[9]);

                // L11: Audioと無効Director rootを戻し、現行S09相当にします。
                Scene level11 = CopyAndOpen(ScenePaths[9], ScenePaths[10]);
                AddMarker(level11, "Stage_09_GalaxyHierarchyDirectorDisabled");
                AddMarker(level11, "Bisection_Level_11_AudioDirectorDisabled");
                SetGalaxyAuxiliaryRoots(level11, cameraAndVolume: true, caption: true,
                    audio: true, directorRoot: true);
                SetGalaxyDirectorEnabled(level11, false);
                Save(level11, ScenePaths[10]);

                // L12: Directorを有効化します。実Galaxyとの差はScene path/Manifestです。
                Scene level12 = CopyAndOpen(ScenePaths[10], ScenePaths[11]);
                AddMarker(level12, "Stage_10_GalaxyCloneDirectorEnabled");
                AddMarker(level12, "Bisection_Level_12_RuntimeEnabled");
                SetGalaxyDirectorEnabled(level12, true);
                Save(level12, ScenePaths[11]);

                // L12A: Caption Canvasを一度もActive保存しない比較枝です。
                // S09Cを直接正本にして、Camera/Volume/Audio/Directorだけを有効化します。
                // S09D/S10を経由しないため、Canvas登録履歴とDirectorのCamera姿勢適用を
                // 独立して比較できます。
                Scene level12WithoutCaption = CopyAndOpen(ScenePaths[8], ScenePaths[12]);
                AddMarker(
                    level12WithoutCaption,
                    "Stage_10A_GalaxyDirectorCaptionNeverActivated");
                AddMarker(
                    level12WithoutCaption,
                    "Bisection_Level_12A_CaptionNeverActivated");
                SetGalaxyAuxiliaryRoots(
                    level12WithoutCaption,
                    cameraAndVolume: true,
                    caption: false,
                    audio: true,
                    directorRoot: true);
                SetGalaxyDirectorEnabled(level12WithoutCaption, true);
                Save(level12WithoutCaption, ScenePaths[12]);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return
                    "Built Galaxy bisection levels L1-L12A. Rings, skybox material, " +
                    "ambient mode/color, islands, " +
                    "camera/volume, caption activation history, audio, and Director are " +
                    "independent levels. " +
                    "search order is selected from each pass/fail result.";
            }
            finally
            {
                s_Building = false;
                if (!string.IsNullOrEmpty(reopenPath) &&
                    AssetDatabase.LoadAssetAtPath<SceneAsset>(reopenPath) != null)
                {
                    EditorSceneManager.OpenScene(reopenPath, OpenSceneMode.Single);
                }
            }
        }

        private static void ProcessPendingRequest()
        {
            if (s_Building)
            {
                return;
            }
            string requestPath = Path.GetFullPath(RequestRelativePath);
            if (!File.Exists(requestPath))
            {
                return;
            }

            string responsePath = Path.GetFullPath(ResponseRelativePath);
            string requestId = File.ReadAllText(requestPath).Trim();
            File.Delete(requestPath);
            try
            {
                string result = BuildAll();
                WriteResponse(responsePath, requestId + "|OK\n" + result);
            }
            catch (Exception exception)
            {
                WriteResponse(responsePath, requestId + "|ERROR\n" + exception);
                Debug.LogException(exception);
            }
        }

        private static Scene CopyAndOpen(string sourcePath, string destinationPath)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(sourcePath) == null)
            {
                throw new FileNotFoundException("Source Scene is missing.", sourcePath);
            }
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(destinationPath) != null &&
                !AssetDatabase.DeleteAsset(destinationPath))
            {
                throw new InvalidOperationException(
                    "Could not replace generated intermediate Scene: " + destinationPath);
            }
            if (!AssetDatabase.CopyAsset(sourcePath, destinationPath))
            {
                throw new InvalidOperationException(
                    $"Could not copy intermediate Scene: {sourcePath} -> {destinationPath}");
            }
            AssetDatabase.ImportAsset(destinationPath, ImportAssetOptions.ForceSynchronousImport);
            return EditorSceneManager.OpenScene(destinationPath, OpenSceneMode.Single);
        }

        private static void DeleteGeneratedSceneIfPresent(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null &&
                !AssetDatabase.DeleteAsset(path))
            {
                throw new InvalidOperationException(
                    "Could not remove obsolete generated intermediate Scene: " + path);
            }
        }

        private static void AddGalaxyRootClone(Scene destination, string rootName)
        {
            if (FindTransform(destination, rootName) != null)
            {
                return;
            }

            Scene source = EditorSceneManager.OpenScene(GalaxyPath, OpenSceneMode.Additive);
            try
            {
                GameObject sourceRoot = null;
                foreach (GameObject root in source.GetRootGameObjects())
                {
                    if (string.Equals(root.name, rootName, StringComparison.Ordinal))
                    {
                        sourceRoot = root;
                        break;
                    }
                }
                if (sourceRoot == null)
                {
                    throw new InvalidOperationException(
                        "Galaxy root was not found for intermediate clone: " + rootName);
                }

                GameObject clone = UnityEngine.Object.Instantiate(sourceRoot);
                clone.name = rootName;
                SceneManager.MoveGameObjectToScene(clone, destination);
            }
            finally
            {
                EditorSceneManager.CloseScene(source, removeScene: true);
            }
        }

        private static void ReplaceTransformFromScene(
            Scene destination,
            string sourceScenePath,
            string sourceName,
            string destinationName,
            string destinationParentName)
        {
            Transform destinationTransform = FindTransform(destination, destinationName);
            if (destinationTransform == null)
            {
                throw new InvalidOperationException(
                    $"Destination transform '{destinationName}' was not found in {destination.path}.");
            }
            Transform destinationParent = string.IsNullOrEmpty(destinationParentName)
                ? null
                : FindTransform(destination, destinationParentName);
            if (!string.IsNullOrEmpty(destinationParentName) && destinationParent == null)
            {
                throw new InvalidOperationException(
                    $"Destination parent '{destinationParentName}' was not found in {destination.path}.");
            }

            UnityEngine.Object.DestroyImmediate(destinationTransform.gameObject);
            Scene source = EditorSceneManager.OpenScene(sourceScenePath, OpenSceneMode.Additive);
            try
            {
                Transform sourceTransform = FindTransform(source, sourceName);
                if (sourceTransform == null)
                {
                    throw new InvalidOperationException(
                        $"Source transform '{sourceName}' was not found in {sourceScenePath}.");
                }

                GameObject clone;
                if (destinationParent != null)
                {
                    clone = UnityEngine.Object.Instantiate(
                        sourceTransform.gameObject, destinationParent, false);
                }
                else
                {
                    clone = UnityEngine.Object.Instantiate(sourceTransform.gameObject);
                    SceneManager.MoveGameObjectToScene(clone, destination);
                }
                clone.name = destinationName;
            }
            finally
            {
                EditorSceneManager.CloseScene(source, removeScene: true);
            }
        }

        private static void ReplaceTransformPathFromScene(
            Scene destination,
            string sourceScenePath,
            string sourcePath,
            string destinationPath)
        {
            Transform destinationTransform = FindTransformByPath(
                destination, destinationPath);
            if (destinationTransform == null)
            {
                throw new InvalidOperationException(
                    $"Destination path '{destinationPath}' was not found in {destination.path}.");
            }
            Transform destinationParent = destinationTransform.parent;
            int siblingIndex = destinationTransform.GetSiblingIndex();
            string destinationName = destinationTransform.name;
            UnityEngine.Object.DestroyImmediate(destinationTransform.gameObject);

            Scene source = EditorSceneManager.OpenScene(sourceScenePath, OpenSceneMode.Additive);
            try
            {
                Transform sourceTransform = FindTransformByPath(source, sourcePath);
                if (sourceTransform == null)
                {
                    throw new InvalidOperationException(
                        $"Source path '{sourcePath}' was not found in {sourceScenePath}.");
                }

                GameObject clone;
                if (destinationParent != null)
                {
                    clone = UnityEngine.Object.Instantiate(
                        sourceTransform.gameObject, destinationParent, false);
                    clone.transform.SetSiblingIndex(Mathf.Min(
                        siblingIndex, destinationParent.childCount - 1));
                }
                else
                {
                    clone = UnityEngine.Object.Instantiate(sourceTransform.gameObject);
                    SceneManager.MoveGameObjectToScene(clone, destination);
                }
                clone.name = destinationName;
            }
            finally
            {
                EditorSceneManager.CloseScene(source, removeScene: true);
            }
        }

        /// <summary>
        /// Lineup直下の指定天体だけを実Galaxyのsubtreeへ置換します。
        /// 分割Sceneでは残り天体をS08合成体のまま維持し、相互作用条件を半分ずつ絞ります。
        /// </summary>
        private static void ReplaceLineupBodiesFromScene(
            Scene destination, string sourceScenePath, IReadOnlyList<string> bodyNames)
        {
            for (int index = 0; index < bodyNames.Count; index++)
            {
                string bodyName = bodyNames[index];
                ReplaceTransformPathFromScene(
                    destination,
                    sourceScenePath,
                    sourcePath: "Universe/Lineup/" + bodyName,
                    destinationPath: "Universe/Lineup/" + bodyName);
            }
        }

        /// <summary>
        /// Lineup天体をGameObject単位で置換せず、空間状態と描画状態を独立に組み合わせます。
        /// S08OのMercury条件を二分する診断Scene専用です。
        /// </summary>
        private static void ApplyLineupBodyComponentMixFromGalaxy(
            Scene destination,
            string destinationBodyName,
            string spatialSourceBodyName,
            string renderingSourceBodyName,
            bool copySpatialPosition,
            bool copySpatialRotation,
            bool copySpatialScale,
            bool copyColliderState,
            bool? copyNativePosition = null,
            bool? copyNativeRotation = null,
            bool? copyNativeScale = null,
            bool disableComponent = false)
        {
            Transform destinationTransform = FindTransformByPath(
                destination, "Universe/Lineup/" + destinationBodyName);
            if (destinationTransform == null)
            {
                throw new InvalidOperationException(
                    $"Destination body '{destinationBodyName}' was not found in {destination.path}.");
            }

            Scene source = EditorSceneManager.OpenScene(GalaxyPath, OpenSceneMode.Additive);
            try
            {
                Transform spatialSource = FindTransformByPath(
                    source, "Universe/Lineup/" + spatialSourceBodyName);
                Transform renderingSource = FindTransformByPath(
                    source, "Universe/Lineup/" + renderingSourceBodyName);
                if (spatialSource == null || renderingSource == null)
                {
                    throw new InvalidOperationException(
                        "Galaxy component-mix source was not found: " +
                        spatialSourceBodyName + "/" + renderingSourceBodyName);
                }

                Vector3 originalNativePosition = destinationTransform.localPosition;
                Quaternion originalNativeRotation = destinationTransform.localRotation;
                Vector3 originalNativeScale = destinationTransform.localScale;
                Omni.Logical.Transform destinationPose =
                    destinationTransform.GetComponent<Omni.Logical.Transform>();

                if (copySpatialPosition || copySpatialRotation || copySpatialScale)
                {
                    Omni.Logical.Transform sourcePose =
                        spatialSource.GetComponent<Omni.Logical.Transform>();
                    if (sourcePose == null || destinationPose == null)
                    {
                        throw new InvalidOperationException(
                            "Component-mix spatial source/destination requires LogicalTransform.");
                    }

                    if (copySpatialPosition)
                    {
                        destinationPose.LocalPosition = sourcePose.LocalPosition;
                    }
                    if (copySpatialRotation)
                    {
                        destinationPose.LocalRotation = sourcePose.LocalRotation;
                    }
                    if (copySpatialScale)
                    {
                        destinationPose.LocalScale = sourcePose.LocalScale;
                    }
                    destinationPose.SyncUnityTransform();

                }

                if (disableComponent)
                {
                    if (destinationPose == null)
                    {
                        throw new InvalidOperationException(
                            "Component-mix destination requires LogicalTransform.");
                    }
                    destinationPose.enabled = false;
                }

                // 通常はLogical側と同じ成分をnative proxyへ複製します。Y1/Z1だけは
                // nullable overrideで両者を独立させ、巨大native TRSが入力停止の原因かを二分します。
                // Component無効化に伴うOnValidateがexact値を再同期し得るため、proxyは必ず
                // enabled状態を確定した後に最後の書き手として設定します。
                destinationTransform.localPosition =
                    (copyNativePosition ?? copySpatialPosition)
                        ? spatialSource.localPosition
                        : originalNativePosition;
                destinationTransform.localRotation =
                    (copyNativeRotation ?? copySpatialRotation)
                        ? spatialSource.localRotation
                        : originalNativeRotation;
                destinationTransform.localScale =
                    (copyNativeScale ?? copySpatialScale)
                        ? spatialSource.localScale
                        : originalNativeScale;

                if (copyColliderState)
                {
                    Collider[] destinationColliders =
                        destinationTransform.GetComponents<Collider>();
                    for (int index = 0; index < destinationColliders.Length; index++)
                    {
                        UnityEngine.Object.DestroyImmediate(destinationColliders[index]);
                    }
                    Collider[] sourceColliders = spatialSource.GetComponents<Collider>();
                    for (int index = 0; index < sourceColliders.Length; index++)
                    {
                        Collider clone = (Collider)destinationTransform.gameObject.AddComponent(
                            sourceColliders[index].GetType());
                        EditorUtility.CopySerialized(sourceColliders[index], clone);
                    }
                }

                MeshFilter sourceFilter = renderingSource.GetComponent<MeshFilter>();
                MeshRenderer sourceRenderer = renderingSource.GetComponent<MeshRenderer>();
                MeshFilter destinationFilter =
                    destinationTransform.GetComponent<MeshFilter>();
                MeshRenderer destinationRenderer =
                    destinationTransform.GetComponent<MeshRenderer>();
                if (sourceFilter == null || sourceRenderer == null ||
                    destinationFilter == null || destinationRenderer == null)
                {
                    throw new InvalidOperationException(
                        "Component-mix rendering source/destination requires MeshFilter/MeshRenderer.");
                }

                EditorUtility.CopySerialized(sourceFilter, destinationFilter);
                EditorUtility.CopySerialized(sourceRenderer, destinationRenderer);
                destinationRenderer.forceRenderingOff = false;
                EditorUtility.SetDirty(destinationTransform.gameObject);
                EditorUtility.SetDirty(destinationFilter);
                EditorUtility.SetDirty(destinationRenderer);
            }
            finally
            {
                EditorSceneManager.CloseScene(source, removeScene: true);
            }
        }

        private static Transform FindTransformByPath(Scene scene, string path)
        {
            if (!scene.IsValid() || string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            string[] segments = path.Split('/');
            Transform current = FindTransform(scene, segments[0]);
            for (int index = 1; current != null && index < segments.Length; index++)
            {
                current = current.Find(segments[index]);
            }
            return current;
        }

        private static void UpgradeToGalaxyAssets(Scene scene)
        {
            Mesh standardSphere = RequireAsset<Mesh>(StandardSpherePath);
            Mesh highSphere = RequireAsset<Mesh>(HighSpherePath);
            foreach (MeshFilter filter in GetComponentsInScene<MeshFilter>(scene, true))
            {
                if (filter == null || !BodyNames.Contains(filter.gameObject.name))
                {
                    continue;
                }
                filter.sharedMesh = string.Equals(
                    filter.gameObject.name, "Sun", StringComparison.Ordinal)
                    ? highSphere
                    : standardSphere;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = RequireAsset<Material>(
                        "Assets/Development/Tests/LegacyScenarios/Galaxy/Materials/Galaxy" +
                        filter.gameObject.name + ".mat");
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
            }
        }

        private static void AddDuplicateIslands(Scene scene)
        {
            Transform universe = FindTransform(scene, "Universe");
            Transform lineup = FindDirectChild(universe, "Lineup");
            if (universe == null || lineup == null)
            {
                throw new InvalidOperationException("S05 Universe/Lineup hierarchy is unavailable.");
            }

            CreatePair(lineup, universe, "Pair_MoonEarth", "Earth", "Moon", "-2e7");
            CreatePair(lineup, universe, "Pair_EarthJupiter", "Jupiter", "Earth", "-2e8");
            CreatePair(lineup, universe, "Pair_EarthSaturn", "Saturn", "Earth", "-2e8");
            CreatePair(lineup, universe, "Pair_EarthSun", "Sun", "Earth", "-2e9");
            CreatePair(lineup, universe, "Distance_EarthMoon", "Earth", "Moon", "-3.844e8");
            CreatePair(lineup, universe, "Distance_SunEarth", "Sun", "Earth", "-1.496e11");
        }

        private static void CreatePair(
            Transform lineup,
            Transform universe,
            string islandName,
            string firstName,
            string secondName,
            string secondX)
        {
            if (FindDirectChild(universe, islandName) != null)
            {
                return;
            }
            Transform firstSource = FindDirectChild(lineup, firstName);
            Transform secondSource = FindDirectChild(lineup, secondName);
            if (firstSource == null || secondSource == null)
            {
                throw new InvalidOperationException(
                    $"Pair source is missing: {islandName}/{firstName}/{secondName}");
            }

            var island = new GameObject(islandName);
            Omni.Logical.Transform islandPose = island.AddComponent<Omni.Logical.Transform>();
            island.transform.SetParent(universe, false);
            islandPose.LocalPosition = Omni.Logical.Vector3.Zero;

            GameObject first = UnityEngine.Object.Instantiate(firstSource.gameObject, island.transform);
            first.name = firstName;
            Omni.Logical.Transform firstPose = first.GetComponent<Omni.Logical.Transform>();
            firstPose.LocalPosition = Omni.Logical.Vector3.Zero;
            firstPose.SyncUnityTransform();

            GameObject second = UnityEngine.Object.Instantiate(secondSource.gameObject, island.transform);
            second.name = secondName;
            Omni.Logical.Transform secondPose = second.GetComponent<Omni.Logical.Transform>();
            secondPose.LocalPosition = new Omni.Logical.Vector3(
                Parse(secondX), Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
            secondPose.SyncUnityTransform();
        }

        private static void AddRings(Scene scene)
        {
            Mesh ringMesh = RequireAsset<Mesh>(RingMeshPath);
            Material ringMaterial = RequireAsset<Material>(RingMaterialPath);
            Transform[] transforms = GetComponentsInScene<Transform>(scene, true);
            for (int index = 0; index < transforms.Length; index++)
            {
                Transform body = transforms[index];
                if (!string.Equals(body.name, "Saturn", StringComparison.Ordinal) ||
                    FindDirectChild(body, "Ring") != null)
                {
                    continue;
                }
                var ring = new GameObject("Ring");
                ring.transform.SetParent(body, false);
                ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
                MeshRenderer renderer = ring.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = ringMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

        }

        private static void ApplyGalaxySkyboxMaterial()
        {
            // 二分探索用Sceneは常に前段の内容を保持する。代表星空を消すと
            // Renderer構成まで同時に変わり、Skybox単独の影響を判定できない。
            RenderSettings.skybox = RequireAsset<Material>(SkyboxMaterialPath);
        }

        private static void ApplyGalaxyAmbientMode()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
        }

        private static void ApplyGalaxyAmbientColor()
        {
            RenderSettings.ambientLight = new Color(0.016f, 0.018f, 0.028f);
        }

        private static void SetUniverseIslandsActive(Scene scene, bool allActive)
        {
            Transform universe = FindTransform(scene, "Universe");
            if (universe == null)
            {
                throw new InvalidOperationException("Galaxy Universe root was not found.");
            }
            for (int index = 0; index < universe.childCount; index++)
            {
                Transform child = universe.GetChild(index);
                child.gameObject.SetActive(allActive || string.Equals(
                    child.name, "Lineup", StringComparison.Ordinal));
            }
        }

        private static void SetGalaxyAuxiliaryRoots(
            Scene scene,
            bool cameraAndVolume,
            bool caption,
            bool audio,
            bool directorRoot)
        {
            SetRootActive(scene, "Global Volume", cameraAndVolume);
            SetRootActive(scene, "Main Camera", cameraAndVolume);
            SetRootActive(scene, "Caption Canvas", caption);
            SetRootActive(scene, "Galaxy Audio", audio);
            SetRootActive(scene, "Galaxy Director", directorRoot);
        }

        private static void SetRootActive(Scene scene, string name, bool active)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int index = 0; index < roots.Length; index++)
            {
                if (string.Equals(roots[index].name, name, StringComparison.Ordinal))
                {
                    roots[index].SetActive(active);
                    return;
                }
            }
            throw new InvalidOperationException("Galaxy root was not found: " + name);
        }

        private static void SetGalaxyDirectorEnabled(Scene scene, bool enabled)
        {
            bool found = false;
            MonoBehaviour[] behaviours = GetComponentsInScene<MonoBehaviour>(scene, true);
            for (int index = 0; index < behaviours.Length; index++)
            {
                MonoBehaviour behaviour = behaviours[index];
                if (behaviour != null && string.Equals(
                        behaviour.GetType().Name, "GalaxyDirector", StringComparison.Ordinal))
                {
                    behaviour.enabled = enabled;
                    found = true;
                }
            }
            if (!found)
            {
                throw new InvalidOperationException("GalaxyDirector was not found in Galaxy clone.");
            }
        }

        private static void AddMarker(Scene scene, string name)
        {
            if (FindTransform(scene, name) != null)
            {
                return;
            }
            var marker = new GameObject(name);
            SceneManager.MoveGameObjectToScene(marker, scene);
        }

        private static void Save(Scene scene, string path)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, path))
            {
                throw new InvalidOperationException("Could not save intermediate Scene: " + path);
            }
        }

        private static T RequireAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new FileNotFoundException(typeof(T).Name + " asset is missing.", path);
            }
            return asset;
        }

        private static Transform FindTransform(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] values = root.GetComponentsInChildren<Transform>(true);
                for (int index = 0; index < values.Length; index++)
                {
                    if (string.Equals(values[index].name, name, StringComparison.Ordinal))
                    {
                        return values[index];
                    }
                }
            }
            return null;
        }

        private static Transform FindDirectChild(Transform parent, string name)
        {
            if (parent == null)
            {
                return null;
            }
            for (int index = 0; index < parent.childCount; index++)
            {
                Transform child = parent.GetChild(index);
                if (string.Equals(child.name, name, StringComparison.Ordinal))
                {
                    return child;
                }
            }
            return null;
        }

        private static T[] GetComponentsInScene<T>(Scene scene, bool includeInactive)
            where T : Component
        {
            var values = new List<T>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                values.AddRange(root.GetComponentsInChildren<T>(includeInactive));
            }
            return values.ToArray();
        }

        private static Omni.Logical.Scalar Parse(string value)
        {
            if (!Omni.Logical.Scalar.TryParse(value, out Omni.Logical.Scalar result))
            {
                throw new FormatException("Invalid LogicalScalar: " + value);
            }
            return result;
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[index]);
                }
                current = next;
            }
        }

        private static void WriteResponse(string path, string value)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, value);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            File.Move(temporary, path);
        }
    }
}
