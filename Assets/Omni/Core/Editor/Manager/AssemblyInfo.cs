using System.Runtime.CompilerServices;

// 変換コア（ShaderLab パーサ・include グラフ・パッチャ）はすべて internal です。
// 公開 API は OmniShaderGenerator.Generate / IsHiddenShader の 2 つだけに保ち、
// 内部構造はテストからのみ見えるようにしています。
[assembly: InternalsVisibleTo("Omni.Manager.Tests")]
[assembly: InternalsVisibleTo("Omni.ShaderManufacturing")]
[assembly: InternalsVisibleTo("OmniVerification.Editor")]
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
