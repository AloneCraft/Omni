# Radial 深度監査一覧

Assets 配下の shader、HLSL、Shader Graph、template を hidden/ignored を含めて走査する。第三者資産と Packages の原本は変更しない。生成器の変更を通じて共通 Core に接続する。

|分類|件数|
|---|---:|
|Core共通|26|
|Core接続|35|
|Graph|11|
|互換|6|
|生成物|230|
|第三者/標準|140|
|特殊交点+Core|6|
|用途外|144|

## 深度と互換APIの対象

|ファイル|判定|理由|
|---|---|---|
|`Assets/Omni/Core/Editor/Sharders/RadialBoundaryFace.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Editor/Sharders/RadialGpuPicker.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Radial/Diagnostics/UnsupportedConversion.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Runtime/Sharders/RadialCameraMotionVectors.shader`|用途外|既存深度のコピー/履歴。object位置から再計算しない|
|`Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl`|用途外|深度の比較/復元/写像。object fragment深度の重複ではない|
|`Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Core/Verification/Shaders/DepthHistory.shader`|用途外|既存深度のコピー/履歴。object位置から再計算しない|
|`Assets/Omni/Core/Verification/Shaders/GraphSamples/OmniGraphBlackHole.hlsl`|用途外|Custom Functionの色・scene depth合成。境界meshの深度はGraph wrapperが所有|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicDepthInvariance.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicHierarchyShading.hlsl`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicLensingBlackHoleShading.hlsl`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicMicroMarks.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicNebulaStars.hlsl`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicOpaquePass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicPointCloudShading.hlsl`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicShellPass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/CosmicScale/Shaders/CosmicSpacetimeGrid.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2DepthInvariance.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Demos/EarthToMoon/Shaders/EarthTerrainVG.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/EarthToMoon/Shaders/LunarRockLit.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/EarthToMoon/Shaders/LunarTerrainVG.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/Moon/Shaders/Common/MoonDepthInvariance.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Demos/Moon/Shaders/Common/MoonPom.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/Moon/Shaders/Common/MoonTerrainPass.hlsl`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SolarSaturnRingRock.shader`|特殊交点+Core|POM/raymarch/点中心などの交点位置は保持しCoreで符号化|
|`Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SolarSelectedMinor.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarTerrainPass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/SolarSystem/Shaders/SolarBodyLit.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Demos/SolarSystem/Shaders/SolarRing.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl`|互換|旧名はCoreへの薄い委譲|
|`Assets/Omni/Development/Asteria/Shaders/Common/AsteriaStreetDepthGate.hlsl`|用途外|深度の比較/復元/写像。object fragment深度の重複ではない|
|`Assets/Omni/Development/Asteria/Shaders/Common/AsteriaStructurePass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/Asteria/Shaders/Common/AsteriaSurfacePass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/PomSpike/Shaders/PomSpike.hlsl`|用途外|POM方式比較用の物理描画fixture|
|`Assets/Omni/Development/PomSpike/Shaders/PomSpikeGround.shader`|用途外|POM方式比較用の物理描画fixture|
|`Assets/Omni/Development/Verification/DepthAcceptance/Runtime/RadialDepthContract.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/Verification/Generated/Shaders/LegacyFloorUvNegative/DepthOnlyPass.hlsl`|生成物|正規生成器の入力とCore includeから更新。負例fixtureは意図的に維持|
|`Assets/Omni/Development/Verification/Generated/Shaders/LegacyFloorUvNegative/LitDepthNormalsPass.hlsl`|生成物|正規生成器の入力とCore includeから更新。負例fixtureは意図的に維持|
|`Assets/Omni/Development/Verification/Generated/Shaders/LegacyFloorUvNegative/LitForwardPass.hlsl`|生成物|正規生成器の入力とCore includeから更新。負例fixtureは意図的に維持|
|`Assets/Omni/Development/VirtualGeometry/Demo/Shaders/Ball/CosmicOpaquePass.hlsl`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/VirtualGeometry/Shaders/RadialMoonGrid.shader`|Core共通|単一のCore深度符号化|
|`Assets/Omni/Development/VirtualGeometry/Shaders/RadialScaledPlane.shader`|Core共通|単一のCore深度符号化|
|`Assets/Radial/BRG/Shaders/247e98c0c1d666c4b89e6c36af57c2e7_BRG.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/BRG/Shaders/70b9a823c80fb7b49b39b79066278efe_BRG.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/BRG/Shaders/71700ee76415ba44d82a823d6ee22279_BRG.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/BRG/Shaders/8ae0d4fcc13a44f4ba4db0078402a043_BRG.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/BRG/Shaders/d5c4fa78ec040a444ac2c57c39fa6854_BRG.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/BakedLitDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/BakedLitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7BillboardPasses.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7CommonPasses.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesDepthOnlyPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/SpatialMappingOcclusion.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/SpatialMappingWireframe.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/User/com.unity.render-pipelines.universal/Shaders/SpatialMappingOcclusion.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Radial/User/com.unity.render-pipelines.universal/Shaders/SpatialMappingWireframe.shader`|生成物|URP/Graph/BRGの正規生成器で更新。原本とGUIDを維持|
|`Assets/Scenes/Garden/Shaders/GravelsPixelDepthOffset_Shader.shader`|第三者/標準|直接編集せず変換器で対応|

全ファイルの分類、検出フラグは Run ID の `shader-audit.csv` に保存する。深度を書かない透明 shell、overlay、scene depth からの復元は目的が異なるため、深度書込みを追加しない。Conservative は material opt-in と全passの対応を要し、一括で有効化しない。
