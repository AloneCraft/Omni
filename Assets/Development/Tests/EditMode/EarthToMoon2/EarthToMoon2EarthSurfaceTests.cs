using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 地球の表面(EarthToMoon2EarthSurface)の予算を検証します。WebGPUの標準予算(表示パッチ512)では地上の足元で細分化が足りず、
    /// 近くの大きな三角形がRadialの圧縮で崩れたため、地球だけ表示パッチを2048にします。そのとき最悪の場合のメモリの見積もりが
    /// 予算に収まらないと表面LODの初期化が拒否されるので、地球の定義で見積もりが収まることを確かめます。
    /// </summary>
    public sealed class EarthToMoon2EarthSurfaceTests{
        [Test]
        public void EarthProfile(){
            {
                //Windowsは共有の既定の予算のまま
                SurfaceQualityProfile windows=EarthToMoon2EarthSurface.EarthProfile(RuntimePlatform.WindowsPlayer);
                Assert.That(windows.MaximumVisiblePatches,Is.EqualTo(SurfaceQualityProfile.Windows().MaximumVisiblePatches));
                Assert.That(windows.NormalTileResolution,Is.EqualTo(SurfaceQualityProfile.Windows().NormalTileResolution));
            }
            {
                //WebGPUは表示パッチ2048で、法線タイルはWebGPUのまま、地球の定義での最悪の見積もりが予算に収まる
                SurfaceQualityProfile web=EarthToMoon2EarthSurface.EarthProfile(RuntimePlatform.WebGLPlayer);
                Assert.That(web.MaximumVisiblePatches,Is.EqualTo(2048));
                Assert.That(web.NormalTileResolution,Is.EqualTo(SurfaceQualityProfile.WebGpu().NormalTileResolution));
                var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoon2SceneBuilder.Folder+"/Configuration/EarthSurface.asset");
                Assert.That(definition,Is.Not.Null);
                // アルベドはPlayerでの大きさ(取り込み設定のWebGL向けの上限で縮めた後)で見積もります(Editorでは元の8192のまま読める)。
                int albedoWidth=1,albedoHeight=1;
                if(definition.BaseAlbedo!=null){
                    albedoWidth=definition.BaseAlbedo.width;albedoHeight=definition.BaseAlbedo.height;
                    var importer=(TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(definition.BaseAlbedo));
                    int limit=importer.maxTextureSize;
                    TextureImporterPlatformSettings webGl=importer.GetPlatformTextureSettings("WebGL");
                    if(webGl.overridden){limit=webGl.maxTextureSize;}
                    while(albedoWidth>limit||albedoHeight>limit){albedoWidth=System.Math.Max(1,albedoWidth/2);albedoHeight=System.Math.Max(1,albedoHeight/2);}
                }
                SurfaceMemoryBudgetEstimate estimate=SurfaceMemoryBudget.EstimateWorstCase(web,definition.GridResolution,definition.HeightWidth,definition.HeightHeight,
                    albedoWidth,albedoHeight,0,definition.Generation.BandCount,true);
                Assert.That(estimate.Fits,Is.True,"CPU "+estimate.CpuBytes/1048576+"MB/"+estimate.CpuBudgetBytes/1048576+"MB GPU "+estimate.GpuBytes/1048576+"MB/"+estimate.GpuBudgetBytes/1048576+"MB");
            }
        }
    }
}
