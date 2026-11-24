using System.Runtime.CompilerServices;

[assembly:InternalsVisibleTo("Omni.Development.VirtualGeometry.Tests")]
[assembly:InternalsVisibleTo("Omni.Earth.Tests")]
[assembly:InternalsVisibleTo("Omni.Development.VirtualGeometry.Editor")]
[assembly:InternalsVisibleTo("Omni.SolarSystem.Runtime")]
// 地球の森のまとめ描き(EarthGroundScatter.ForestBatch)が、VG と同じ OmniRadialCull でカメラの Radial の値と錐台を得る。
[assembly:InternalsVisibleTo("Omni.Earth.Runtime")]
// Earth2 の地表(Earth2TerrainDraw)が、同じ OmniRadialCull でカメラの Radial の値と錐台を得る。
[assembly:InternalsVisibleTo("Omni.Earth2.Runtime")]

// ビルド済みmeshは、元Materialのshader名に "VirtualGeometry/" を付けた同梱shaderを実行時に名前で探す(VirtualGeometryMaterials)。
// Sceneの依存に現れないので、開発用ビルドのShader間引きに残させる。
[assembly:Omni.OmniRuntimeShaderLookup("VirtualGeometry/Universal Render Pipeline/Lit","ビルド済みmeshの描画が、URP Lit の Material に対応する同梱 shader を名前で探す")]
[assembly:Omni.OmniRuntimeShaderLookup("VirtualGeometry/Universal Render Pipeline/Simple Lit","ビルド済みmeshの描画が、URP Simple Lit の Material に対応する同梱 shader を名前で探す")]
[assembly:Omni.OmniRuntimeShaderLookup("VirtualGeometry/Universal Render Pipeline/Complex Lit","ビルド済みmeshの描画が、URP Complex Lit の Material に対応する同梱 shader を名前で探す")]
[assembly:Omni.OmniRuntimeShaderLookup("VirtualGeometry/Universal Render Pipeline/Unlit","ビルド済みmeshの描画が、URP Unlit の Material に対応する同梱 shader を名前で探す")]
