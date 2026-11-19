using UnityEngine;

namespace Omni.Earth.Editor{
    /// <summary>
    /// 地球の EditMode テストを、Tools/Invoke-EarthBatch.ps1(BackgroundOps の分離されたデスクトップ)から回すための入口。
    /// 道具は -executeMethod を必ず付けるので、この何もしない入口を渡し、テストは Unity の標準の実行に任せる:
    /// -Method Omni.Earth.Editor.EarthTestRunner.Start -runTests -testPlatform EditMode -assemblyNames Omni.Earth.Tests -testResults &lt;XML&gt;。
    /// (-executeMethod の中から TestRunnerApi で始めると、テストが始まらずに止まった。2026-11-16)
    /// </summary>
    public static class EarthTestRunner{
        public static void Start(){
            Debug.Log("EarthTestRunner: Unity の標準のテスト実行(-runTests)に任せます。");
        }
    }
}
