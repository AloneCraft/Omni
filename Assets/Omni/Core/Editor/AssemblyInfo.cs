using System.Runtime.CompilerServices;

// Orthographic対数投影（Omni.Editor.SceneViewOrtho名前空間）はEditor Scene View専用の
// 編集支援機能であり、公開APIを持つ必要がないため internal で実装しています。
// Omni.Manager配下のAssemblyInfo.csと同じパターンで、内部構造をテストからのみ
// 見えるようにしています。
[assembly: InternalsVisibleTo("Omni.Manager.Tests")]
[assembly: InternalsVisibleTo("Omni.Runtime.Tests")]
[assembly: InternalsVisibleTo("Omni.Demo.Tests")]
[assembly: InternalsVisibleTo("Omni.Manager")]
[assembly: InternalsVisibleTo("Omni.ShaderManufacturing")]
[assembly: InternalsVisibleTo("OmniVerification.Editor")]
[assembly: InternalsVisibleTo("Omni.ProjectMaintenance")]
[assembly: InternalsVisibleTo("Omni.Galaxy.Editor")]
[assembly: InternalsVisibleTo("Omni.DotsRadial.Sample.Editor")]
[assembly: InternalsVisibleTo("Omni.Developer.Diagnostics")]
