using System.Runtime.CompilerServices;
using Omni;

[assembly: InternalsVisibleTo("OmniVerification.Tests")]
// 撮影の試験が URP 資産を差し替える間、保存ガード（OmniPipelineOverrideRegistry）へ知らせるため。
[assembly: InternalsVisibleTo("Omni.Manager.Tests")]
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
// Scene View の検証オーバーレイが、Play 中のパネルと同じ文言（OmniVerificationUiText）を使うため。
// 保存ガードが、URP 資産の差し替え中か（OmniPipelineOverrideRegistry）を読むため。
[assembly: InternalsVisibleTo("OmniVerification.Editor")]

// LightingVerificationCaptureService が実行時に名前で探す Shader（開発用ビルドの Shader 間引きが外さないように宣言する）。
[assembly: OmniRuntimeShaderLookup("Universal Render Pipeline/Unlit", "検証の撮影が、Lit の Material を Unlit へ置き換えて撮る")]
[assembly: OmniRuntimeShaderLookup("Hidden/OmniVerification/LightingInputs", "検証の撮影が、照明入力の可視化 Shader を名前で探す")]
