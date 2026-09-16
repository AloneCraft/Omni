using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.PlanetSurface.Tests{
    /// <summary>Apollo比較画像が低い太陽と真空中の硬い影を維持することを検証します。</summary>
    public sealed class SurfaceVerificationLightingTests{
        private const string ScenePath="Assets/Omni/Demo/EarthToMoon/Scenes/PlanetSurface/MoonSurfaceVerification.unity";
        private sealed class FlatHeight:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z)=>0;
        }

        [Test]
        public void MoonVerification_UsesTwelveDegreeSunWithHardShadows(){
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            try{
                Light light=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Light>(true))
                    .Single(candidate=>candidate.name=="Low Sun");
                Assert.That(light.type,Is.EqualTo(LightType.Directional));
                Assert.That(light.shadows,Is.EqualTo(LightShadows.Hard),
                    "月面の立体感は低い太陽角だけでなく、空気散乱のない硬い投影影も必要です。");
                var landing=new Vector3(
                    (float)(System.Math.Sin(-0.3)*System.Math.Cos(0.1)),
                    (float)(System.Math.Cos(-0.3)*System.Math.Cos(0.1)),
                    (float)System.Math.Sin(0.1)).normalized;
                Vector3 toSun=-light.transform.forward;
                float elevation=Mathf.Asin(Mathf.Clamp(Vector3.Dot(toSun,landing),-1,1))*Mathf.Rad2Deg;
                Assert.That(elevation,Is.InRange(10f,14f),"正式比較画像は着地点で太陽高度約12°を使います。");
            }finally{EditorSceneManager.CloseScene(scene,true);}
        }

        [Test]
        public void GeneratedTerrainAndRocks_CastAndReceiveHardShadows(){
            var planet=new GameObject("Shadowed test planet");
            var viewer=new GameObject("Shadowed test viewer");
            try{
                planet.AddComponent<L.Transform>();
                L.Transform pose=viewer.AddComponent<L.Transform>();viewer.AddComponent<Camera>();
                var lod=planet.AddComponent<PlanetSurfaceLod>();
                var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(
                    "Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset");
                var material=AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/Omni/Demo/EarthToMoon/Materials/PlanetSurface/MoonProcedural.mat");
                lod.Initialize(definition,material,pose,new FlatHeight(),System.Array.Empty<MeshRenderer>(),
                    profile:SurfaceQualityProfile.WebGpu());
                MeshRenderer[] renderers=planet.GetComponentsInChildren<MeshRenderer>(true);
                Assert.That(renderers.Length,Is.GreaterThanOrEqualTo(8));
                Assert.That(renderers.All(renderer=>renderer.shadowCastingMode==ShadowCastingMode.On),Is.True,
                    "全LODパッチと岩が低い太陽の投影影を作ります。");
                Assert.That(renderers.All(renderer=>renderer.receiveShadows),Is.True,
                    "地形と岩が互いの硬い影を受けます。");
            }finally{Object.DestroyImmediate(viewer);Object.DestroyImmediate(planet);}
        }
    }
}
