using System.Runtime.CompilerServices;

// Radialのカリング数学はRuntime内部実装として保持し、回帰テストからだけ検証できるようにします。
[assembly: InternalsVisibleTo("Omni.Manager.Tests")]
[assembly: InternalsVisibleTo("Omni.Manager")]
[assembly: InternalsVisibleTo("Omni.Galaxy.Editor")]
[assembly: InternalsVisibleTo("Omni.Galaxy.Runtime")]
[assembly: InternalsVisibleTo("Omni.BatchRendering.Runtime")]
[assembly: InternalsVisibleTo("Omni.PlanetSurface.Runtime")]
[assembly: InternalsVisibleTo("Omni.Editor")]
[assembly: InternalsVisibleTo("Omni.DotsRadial.Sample")]
[assembly: InternalsVisibleTo("Assembly-CSharp")]
[assembly: InternalsVisibleTo("OmniVerification.Runtime")]
