using System.Runtime.CompilerServices;

[assembly:InternalsVisibleTo("Omni.SolarSystem.Editor")]
[assembly:InternalsVisibleTo("Omni.Demo.Tests")]
[assembly:Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/SelectedMinor", "選択小天体の近景描画が Resources.Load<Shader> で読み、Scene依存に現れないため")]
