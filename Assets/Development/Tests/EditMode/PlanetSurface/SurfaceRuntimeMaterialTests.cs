using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>動的atlasを持つ月面材質が元shaderのままBRGへ登録される回帰を防ぎます。</summary>
    public sealed class SurfaceRuntimeMaterialTests{
        [Test]
        public void RuntimeMaterial_UsesGeneratedShaderPreservesAtlasAndDoesNotOwnSource(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            var generated=AssetDatabase.LoadAssetAtPath<Shader>("Assets/OmniUserData/Generated/BRG/Shaders/95f0dc79d8a5e3e4c8099230636e4f4c_BRG.shader");
            Assert.That(generated,Is.Not.Null);
            var authoring=new Material(shader){name="Material identity test",enableInstancing=true};
            var template=new Material(generated){enableInstancing=true};
            var runtime=new Material(authoring){name="Unregistered dynamic lunar material"};
            var atlas=new Texture2DArray(4,4,2,TextureFormat.RGBAHalf,false,true);
            var manifest=ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            var cache=new RadialBrgRuntimeMaterialCache();
            try{
                var entry=new RadialBrgMaterialManifestEntry();entry.Initialize(authoring,template,"test-hash");
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>{entry});
                runtime.SetTexture("_SurfaceNormalAtlas",atlas);runtime.SetFloat("_Smoothness",0.17f);
                runtime.renderQueue=2450;
                runtime.EnableKeyword("_NORMALMAP");runtime.SetShaderPassEnabled("ShadowCaster",false);runtime.doubleSidedGI=true;
                Assert.That(cache.TryResolve(runtime,manifest,out var resolved),Is.True);
                Assert.That(resolved,Is.Not.SameAs(runtime));Assert.That(resolved.shader,Is.SameAs(generated));
                Assert.That(resolved.GetTexture("_SurfaceNormalAtlas"),Is.SameAs(atlas));
                Assert.That(resolved.GetFloat("_Smoothness"),Is.EqualTo(0.17f));Assert.That(resolved.renderQueue,Is.EqualTo(2450));
                Assert.That(resolved.IsKeywordEnabled("_NORMALMAP"),Is.True);
                Assert.That(resolved.GetShaderPassEnabled("ShadowCaster"),Is.False);Assert.That(resolved.doubleSidedGI,Is.True);
                Assert.That(cache.TryResolve(runtime,manifest,out var reused),Is.True);Assert.That(reused,Is.SameAs(resolved));
                for(int pass=0;pass<resolved.passCount;pass++){ShaderUtil.CompilePass(resolved,pass,true);}
                Assert.That(ShaderUtil.ShaderHasError(generated),Is.False);
                cache.Prune(new HashSet<Material>{resolved});Assert.That(resolved!=null,Is.True);
                cache.Prune(new HashSet<Material>());Assert.That(resolved==null,Is.True);
                Assert.That(cache.TryResolve(runtime,manifest,out var regenerated),Is.True);
                Assert.That(regenerated.GetTexture("_SurfaceNormalAtlas"),Is.SameAs(atlas));
                cache.Dispose();Assert.That(regenerated==null,Is.True);
                Assert.That(runtime!=null&&atlas!=null,Is.True);Assert.That(runtime.shader,Is.SameAs(shader));
            }finally{
                cache.Dispose();Object.DestroyImmediate(runtime);Object.DestroyImmediate(authoring);
                Object.DestroyImmediate(template);Object.DestroyImmediate(atlas);Object.DestroyImmediate(manifest);
            }
        }
    }
}
