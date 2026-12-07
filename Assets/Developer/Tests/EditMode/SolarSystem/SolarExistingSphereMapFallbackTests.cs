using NUnit.Framework;
using Omni.SolarSystem;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>Static configuration for existing streamed sphere maps only. Lighting/tile priority require GPU tests.</summary>
    public sealed class SolarExistingSphereMapFallbackTests{
        private Material terrain;
        private Material globe;
        private Texture sentinel;
        private GameObject ownerObject;

        [SetUp]
        public void SetUp(){
            Material terrainSource=AssetDatabase.LoadAssetAtPath<Material>("Assets/Omni/Demos/SolarSystem/Materials/SolarTerrain.mat");
            Assert.That(terrainSource,Is.Not.Null);
            Assert.That(terrainSource.HasProperty("_SolarGlobalMapFallback"),Is.True,"the .vgshader generated from SolarTerrainLit.shader must expose the property");
            terrain=new Material(terrainSource);
            sentinel=new Texture2D(2,2,TextureFormat.RGBA32,false,false);
            terrain.SetTexture("_SolarGlobalMap",sentinel);
        }

        [TearDown]
        public void TearDown(){
            if(terrain!=null){Object.DestroyImmediate(terrain);}
            if(globe!=null){Object.DestroyImmediate(globe);}
            if(sentinel!=null){Object.DestroyImmediate(sentinel);}
            if(ownerObject!=null){Object.DestroyImmediate(ownerObject);}
        }

        private Material MakeOwner(SolarBody body){
            ownerObject=new GameObject(body+" fallback test owner");
            SolarSystemBody owner=ownerObject.AddComponent<SolarSystemBody>();owner.Configure(body);
            MeshRenderer renderer=ownerObject.AddComponent<MeshRenderer>();
            Material source=AssetDatabase.LoadAssetAtPath<Material>("Assets/Omni/Demos/SolarSystem/Materials/"+body+".mat");
            Assert.That(source,Is.Not.Null);
            globe=new Material(source){name=body.ToString()};renderer.sharedMaterial=globe;
            return globe;
        }

        [TestCase(SolarBody.Mercury,"mercury-usgs-messenger-colour665")]
        [TestCase(SolarBody.Mars,"mars-esa-omega-albedo-r1080")]
        [TestCase(SolarBody.Moon,"moon-lroc-svs4720-16k")]
        [TestCase(SolarBody.Europa,"europa-deshaded-dfd760d0bab63326")]
        [TestCase(SolarBody.Ganymede,"ganymede-deshaded-7a5496b4622d")]
        [TestCase(SolarBody.Callisto,"callisto-deshaded-9c8c4dc8b920")]
        [TestCase(SolarBody.Enceladus,"enceladus-deshaded-c1ce1913d5be")]
        [TestCase(SolarBody.Tethys,"tethys-deshaded-53ac9a12af8e")]
        [TestCase(SolarBody.Dione,"dione-deshaded-875fb69b19fb")]
        public void CanonicalSphereMapEnablesOnlyForMatchingStreamedBody(SolarBody body,string expectedSource){
            Assert.That(SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition),Is.True);
            Assert.That(definition.LocalTerrain,Is.False);
            Assert.That(definition.AlbedoSourceId,Is.EqualTo(expectedSource));
            Material globe=MakeOwner(body);
            Assert.That(globe,Is.Not.Null);
            Texture2D map=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/"+body+".jpg");
            Assert.That(map,Is.Not.Null);
            Assert.That(globe.GetTexture("_BaseMap"),Is.SameAs(map),"the target sphere material must reference its canonical display map");
            globe.SetTexture("_BaseMap",map);
            globe.SetTextureScale("_BaseMap",Vector2.one);
            globe.SetTextureOffset("_BaseMap",Vector2.zero);
            Color tileTint=terrain.GetColor("_BaseColor");
            Vector4 bodyState=new Vector4((int)body,0,1,0);terrain.SetVector("_SolarBody",bodyState);
            string texturePath=AssetDatabase.GetAssetPath(map);
            TextureImporter importer=AssetImporter.GetAtPath(texturePath) as TextureImporter;
            Assert.That(importer,Is.Not.Null);
            Assert.That(importer.sRGBTexture,Is.True);
            Assert.That(importer.wrapModeU,Is.EqualTo(TextureWrapMode.Repeat));
            Assert.That(importer.wrapModeV,Is.EqualTo(TextureWrapMode.Clamp));

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(body,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.True,reason);
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(1f));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(map));
            Assert.That(terrain.GetTextureScale("_SolarGlobalMap"),Is.EqualTo(globe.GetTextureScale("_BaseMap")));
            Assert.That(terrain.GetTextureOffset("_SolarGlobalMap"),Is.EqualTo(globe.GetTextureOffset("_BaseMap")));
            Assert.That(terrain.GetColor("_BaseColor"),Is.EqualTo(tileTint));
            Assert.That(terrain.GetVector("_SolarBody"),Is.EqualTo(bodyState));
        }

        // Helper-level regression only; this does not run BeginStreamedSession or prove an actual render.
        [Test]
        public void RuntimeCloneMaterialNameDoesNotBlockFallbackWhenShaderAndMapMatch(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            Material runtimeClone=MakeOwner(SolarBody.Moon);
            runtimeClone.name="Moon (Omni Runtime)";
            runtimeClone.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/Moon.jpg"));
            Assert.That(runtimeClone.shader.name,Is.EqualTo("Omni/SolarSystem/SolarBodyLit"));

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.True,reason);
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(1f));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(runtimeClone.GetTexture("_BaseMap")));
            Assert.That(terrain.GetColor("_BaseColor"),Is.EqualTo(Color.white));
        }

        [Test]
        // The tile array is an HLSL-only uniform, not a ShaderLab material property; Material.GetTexture cannot verify its binding.
        // This CPU test checks fail-closed and material state only. Tile priority requires a rendered/GPU test.
        public void MismatchedShaderDisablesFallbackAndPreservesTintAndBodyVector(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            MakeOwner(SolarBody.Moon);
            Shader wrongShader=Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(wrongShader,Is.Not.Null,"a distinct lit shader must be available for this contract test");
            Object.DestroyImmediate(globe);
            globe=new Material(wrongShader){name="Moon (Omni Runtime)"};
            ownerObject.GetComponent<MeshRenderer>().sharedMaterial=globe;
            var moonMap=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/Moon.jpg");
            if(globe.HasProperty("_BaseMap")){globe.SetTexture("_BaseMap",moonMap);}
            Color tileTint=new Color(0.7f,0.8f,0.9f,1f);terrain.SetColor("_BaseColor",tileTint);
            Vector4 bodyState=new Vector4((int)SolarBody.Moon,0,1,0);terrain.SetVector("_SolarBody",bodyState);
            terrain.SetFloat("_SolarGlobalMapFallback",1f);
            Vector2 mapScale=new Vector2(0.75f,0.5f),mapOffset=new Vector2(0.125f,-0.25f);
            terrain.SetTextureScale("_SolarGlobalMap",mapScale);terrain.SetTextureOffset("_SolarGlobalMap",mapOffset);

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.False);
            Assert.That(reason,Does.Contain("shader"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            Assert.That(terrain.GetColor("_BaseColor"),Is.EqualTo(tileTint));
            Assert.That(terrain.GetVector("_SolarBody"),Is.EqualTo(bodyState));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(sentinel));
            Assert.That(terrain.GetTextureScale("_SolarGlobalMap"),Is.EqualTo(mapScale));
            Assert.That(terrain.GetTextureOffset("_SolarGlobalMap"),Is.EqualTo(mapOffset));
        }

        [Test]
        public void MissingMapDisablesFallbackWithReason(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            Material mapMaterial=MakeOwner(SolarBody.Moon);mapMaterial.SetTexture("_BaseMap",null);

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.False);
            Assert.That(reason,Does.Contain("_BaseMap is missing"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(sentinel));
        }

        [Test]
        public void WrongWrapModeDisablesFallbackWithReason(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            Material mapMaterial=MakeOwner(SolarBody.Moon);
            var map=new Texture2D(4,4,TextureFormat.RGBA32,false,true){name="Moon",wrapModeU=TextureWrapMode.Clamp,wrapModeV=TextureWrapMode.Clamp};mapMaterial.SetTexture("_BaseMap",map);
            try{
                bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);
                Assert.That(configured,Is.False);
                Assert.That(reason,Does.Contain("wrap modes"));
                Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            }finally{Object.DestroyImmediate(map);}
        }

        [TestCase(0.5f,1f,0f,0f,"not identity")]
        [TestCase(float.NaN,1f,0f,0f,"non-finite")]
        [TestCase(1f,1f,float.PositiveInfinity,0f,"non-finite")]
        public void UnsupportedMapTransformDisablesFallback(float sx,float sy,float ox,float oy,string expectedReason){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            Material mapMaterial=MakeOwner(SolarBody.Moon);
            Texture2D map=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/Moon.jpg");mapMaterial.SetTexture("_BaseMap",map);
            mapMaterial.SetTextureScale("_BaseMap",new Vector2(sx,sy));mapMaterial.SetTextureOffset("_BaseMap",new Vector2(ox,oy));

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.False);
            Assert.That(reason,Does.Contain(expectedReason));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(sentinel));
        }

        [TestCase(SolarBody.Mercury)]
        [TestCase(SolarBody.Mars)]
        [TestCase(SolarBody.Moon)]
        [TestCase(SolarBody.Europa)]
        [TestCase(SolarBody.Ganymede)]
        [TestCase(SolarBody.Callisto)]
        [TestCase(SolarBody.Enceladus)]
        [TestCase(SolarBody.Tethys)]
        [TestCase(SolarBody.Dione)]
        public void WrongSourceDefinitionClearsFallbackAndPreservesMap(SolarBody body){
            Material globe=MakeOwner(body);Assert.That(globe,Is.Not.Null);
            globe.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/"+body+".jpg"));
            SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition canonical);
            var wrongDefinition=new SolarSurfaceDefinition{Body=body,LocalTerrain=false,AlbedoSourceId="wrong-source"};
            terrain.SetFloat("_SolarGlobalMapFallback",1f);
            Texture previous=terrain.GetTexture("_SolarGlobalMap");

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(body,wrongDefinition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.False);
            Assert.That(reason,Does.Contain("source ID"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(previous));
            Assert.That(canonical.AlbedoSourceId,Is.Not.EqualTo(wrongDefinition.AlbedoSourceId));
        }

        [Test]
        public void LocalEarthAndVenusNeverEnableStreamedFallback(){
            foreach(SolarBody body in new[]{SolarBody.Earth,SolarBody.Venus}){
                SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition);
                Assert.That(definition.LocalTerrain,Is.True);
                terrain.SetFloat("_SolarGlobalMapFallback",1f);
                Texture previous=terrain.GetTexture("_SolarGlobalMap");
                bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(body,definition,terrain,null,null,out string _);
                Assert.That(configured,Is.False);
                Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
                Assert.That(terrain.GetTexture("_SolarGlobalMap"),Is.SameAs(previous));
            }
        }

        [Test]
        public void WrongSphereOwnerOrDifferentBodyMapFailsClosed(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition definition);
            Material moonMaterial=MakeOwner(SolarBody.Moon);
            moonMaterial.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/Mars.jpg"));
            bool wrongMap=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string mapReason);
            Assert.That(wrongMap,Is.False);
            Assert.That(mapReason,Does.Contain("name does not match"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));

            Object.DestroyImmediate(ownerObject);ownerObject=null;Object.DestroyImmediate(globe);globe=null;
            Material marsMaterial=MakeOwner(SolarBody.Mars);
            marsMaterial.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Omni/Demos/SolarSystem/Textures/Mars.jpg"));
            bool wrongOwner=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Moon,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string ownerReason);
            Assert.That(wrongOwner,Is.False);
            Assert.That(ownerReason,Does.Contain("owner does not match"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
        }

        [Test]
        public void NonWhiteTintDisablesFallbackWithoutChangingSharedTileColor(){
            SolarSurfaceCatalog.TryGet(SolarBody.Europa,out SolarSurfaceDefinition definition);
            Material europa=MakeOwner(SolarBody.Europa);
            europa.SetColor("_BaseColor",new Color(0.8f,0.9f,1f,1f));
            Color tileColor=terrain.GetColor("_BaseColor");

            bool configured=SolarSurfaceController.ConfigureStreamedGlobalMapFallback(SolarBody.Europa,definition,terrain,ownerObject.GetComponent<SolarSystemBody>(),ownerObject.GetComponent<MeshRenderer>(),out string reason);

            Assert.That(configured,Is.False);
            Assert.That(reason,Does.Contain("_BaseColor is not white"));
            Assert.That(terrain.GetFloat("_SolarGlobalMapFallback"),Is.EqualTo(0f));
            Assert.That(terrain.GetColor("_BaseColor"),Is.EqualTo(tileColor));
        }
    }
}
