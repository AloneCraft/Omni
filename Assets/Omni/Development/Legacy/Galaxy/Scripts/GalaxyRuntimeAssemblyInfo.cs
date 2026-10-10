using System.Runtime.CompilerServices;

// GalaxyのRuntime実装は公開APIを増やさず、内部契約だけを専用テストから検証します。
[assembly:InternalsVisibleTo("Omni.Galaxy.Tests")]
[assembly:InternalsVisibleTo("Omni.Galaxy.Editor")]
