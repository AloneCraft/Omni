using System.Linq;
using NUnit.Framework;
using Omni.Earth.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地球の Prefab(EarthSceneBuilder.BuildPrefab が作る)が、ほかの Scene・デモへ持ち出せる形であること。
    /// Prefab が無ければ失敗する(先に EarthSceneBuilder.BuildCommandLine か BuildPrefabCommandLine を実行する)。
    /// </summary>
    public sealed class EarthPrefabTests{
        /// <summary>地球の Prefab が参照してよい場所(Core・Experimental・デモ共通・地球自身・パッケージ)。</summary>
        private static readonly string[] AllowedPrefixes={
            "Assets/Omni/Core/","Assets/Omni/Experimental/","Assets/Omni/Demos/Shared/",EarthSceneBuilder.Folder+"/","Packages/",
        };

        private static GameObject LoadPrefab(){
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(EarthSceneBuilder.PrefabPath);
            Assert.That(prefab,Is.Not.Null,"地球の Prefab がありません: "+EarthSceneBuilder.PrefabPath);
            return prefab;
        }

        [Test]
        public void PrefabReferencesOnlySharedLayers(){
            LoadPrefab();
            string[] outside=AssetDatabase.GetDependencies(EarthSceneBuilder.PrefabPath,true)
                .Where(path=>path!=EarthSceneBuilder.PrefabPath&&!AllowedPrefixes.Any(path.StartsWith)).ToArray();
            Assert.That(outside,Is.Empty,"許されない場所の資産を参照しています:\n"+string.Join("\n",outside));
        }

        [Test]
        public void PrefabLeavesSceneSocketsEmptyAndLandsByDefault(){
            GameObject prefab=LoadPrefab();
            Assert.That(prefab.activeSelf,Is.True);
            var setup=prefab.GetComponent<EarthSurfaceSetup>();
            var sky=prefab.GetComponent<EarthSkyRenderer>();
            Assert.That(setup,Is.Not.Null);
            Assert.That(sky,Is.Not.Null);
            Assert.That(setup.Usage,Is.EqualTo(EarthUsage.Landing));
            // Scene の物の口は空(置いた側が渡す)。直列化した値を直接読む(口の getter は空のとき Scene の物を返すため)。
            Assert.That(new SerializedObject(setup).FindProperty("viewer").objectReferenceValue,Is.Null);
            Assert.That(new SerializedObject(sky).FindProperty("sun").objectReferenceValue,Is.Null);
            var scatters=prefab.GetComponentsInChildren<EarthGroundScatter>(true);
            Assert.That(scatters.Select(s=>s.Kind),Is.EquivalentTo(new[]{EarthScatterKind.Rocks,EarthScatterKind.Trees,EarthScatterKind.TreesFar}));
            foreach(EarthGroundScatter scatter in scatters){
                var serialized=new SerializedObject(scatter);
                Assert.That(serialized.FindProperty("viewer").objectReferenceValue,Is.Null,scatter.name);
                Assert.That(serialized.FindProperty("surface").objectReferenceValue,Is.SameAs(setup),scatter.name);
            }
        }

        [Test]
        public void PrefabHoldsNoReferencesOutsideItsHierarchyOrAssets(){
            GameObject prefab=LoadPrefab();
            foreach(Component component in prefab.GetComponentsInChildren<Component>(true)){
                var serialized=new SerializedObject(component);
                SerializedProperty property=serialized.GetIterator();
                while(property.Next(true)){
                    if(property.propertyType!=SerializedPropertyType.ObjectReference||property.objectReferenceValue==null){continue;}
                    Object target=property.objectReferenceValue;
                    Assert.That(EditorUtility.IsPersistent(target),Is.True,component.GetType().Name+"."+property.propertyPath+" が資産でない物を指しています");
                    GameObject owner=target is Component c?c.gameObject:target as GameObject;
                    if(owner!=null){
                        Assert.That(owner.transform.root.gameObject,Is.SameAs(prefab),component.GetType().Name+"."+property.propertyPath+" が別の Prefab の中を指しています");
                    }
                }
            }
        }
    }
}
