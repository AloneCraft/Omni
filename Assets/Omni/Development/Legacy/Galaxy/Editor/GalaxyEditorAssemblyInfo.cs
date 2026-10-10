using System.Runtime.CompilerServices;

// ビルダー群はデモの内部実装なので internal のままにし、
// テストアセンブリにだけ見えるようにします（メッシュ生成やショット定義の
// 検証にはビルダーの中身へ触れる必要があるため）。
[assembly:InternalsVisibleTo("Omni.Galaxy.Tests")]
