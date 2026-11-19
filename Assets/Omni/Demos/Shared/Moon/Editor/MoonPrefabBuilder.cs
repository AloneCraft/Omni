using System;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Moon.Editor{
    /// <summary>
    /// デモ共通の月の Prefab(<see cref="PrefabPath"/>)を作ります。中身は 1 つの GameObject で、月の地形(VG の <see cref="PlanetHeightTerrainSource"/> と
    /// <see cref="global::VirtualGeometry.Omni.OmniPlanetPlacement"/>)と月の部品(<see cref="MoonSurface"/>)を持ちます。Scene の中の物は参照しません。
    /// 視点(カメラ)は使う側が渡します。渡さなければ Main Camera を使います。場所の固有の高さは <see cref="IMoonSurfaceHeights"/> を Prefab の写しへ足します。
    /// Scene を作る道具(EarthToMoon・Moon・CosmicScale)が呼びます。同じ入力からは同じ Prefab ができます。
    /// </summary>
    public static class MoonPrefabBuilder{
        public const string Folder="Assets/Omni/Demos/Shared/Moon";
        public const string PrefabPath=Folder+"/Moon.prefab";
        public const string StreamingSettingsPath=Folder+"/Configuration/MoonStreamingSettings.asset";
        public const string TerrainMaterialPath=Folder+"/Materials/LunarTerrain.mat";
        public const string RockMaterialPath=Folder+"/Materials/LunarSurface.mat";
        public const string RockShapesPath=Folder+"/Data/moon-rock-shapes.json";
        /// <summary>月の地形の Cell の pool。降下は約 1500 個の Cell を使うので、既定の 1024 では足りない。WebGPU は VG 側が上限に収まる数へ減らす。</summary>
        public const int PoolCapacity=3072;
        /// <summary>
        /// 月を照らす太陽(URP の主光源)の強さと色。月の拡散の式(Lunar-Lambert)で、アポロ 11 号の足跡の写真の土の明暗に合わせた値(2026-11-19)。
        /// 強さ 0.8・白で、Moon の 1.7 m は ばらつき 0.207・暗い所 4.1%、1 cm は 0.268・9.1%(置き換える前は 0.213・4.5% と 0.255・8.0%)。
        /// CosmicScale の月も同じ値で、置き換える前の明るさに近い(u=7.55 の明るい画素の中央値 121 に対し、1.6・黄みでは 151)。
        /// </summary>
        public const float SunIntensity=0.8f;
        public static readonly Color SunColor=Color.white;

        /// <summary>Prefab を作り直して返します。</summary>
        public static GameObject Build(){
            var settings=Load<MoonStreamingSettings>(StreamingSettingsPath);
            var terrainMaterial=Load<Material>(TerrainMaterialPath);
            var rockMaterial=Load<Material>(RockMaterialPath);
            var rockShapes=Load<TextAsset>(RockShapesPath);
            var root=new GameObject("Moon");
            try{
                root.AddComponent<L.Transform>();
                var terrain=root.AddComponent<PlanetHeightTerrainSource>();
                var so=new SerializedObject(terrain);
                so.FindProperty("poolCapacity").intValue=PoolCapacity;
                so.ApplyModifiedPropertiesWithoutUndo();
                root.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
                root.AddComponent<MoonSurface>().Configure(settings,terrainMaterial,rockMaterial,null,rockShapes);
                GameObject prefab=PrefabUtility.SaveAsPrefabAsset(root,PrefabPath,out bool saved);
                if(!saved||prefab==null){throw new InvalidOperationException("月の Prefab を保存できません: "+PrefabPath);}
                return prefab;
            }finally{
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>Prefab が無ければ作り、あれば読み込んで返します。</summary>
        public static GameObject LoadOrBuild(){
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            return prefab!=null?prefab:Build();
        }

        /// <summary>
        /// Scene の GameObject を、月の Prefab の写しにします(既に写しなら何もしない)。名前・Logical の位置と向き・子・足した部品は保ちます
        /// (Prefab と違う値は写しの上書きとして残ります)。
        /// </summary>
        public static void ConvertToPrefabInstance(GameObject target){
            if(target==null){throw new ArgumentNullException(nameof(target));}
            GameObject prefab=LoadOrBuild();
            if(PrefabUtility.IsPartOfPrefabInstance(target)&&PrefabUtility.GetCorrespondingObjectFromSource(target)==prefab){return;}
            var conversion=new ConvertToPrefabInstanceSettings{
                componentsNotMatchedBecomesOverride=true,
                gameObjectsNotMatchedBecomesOverride=true,
                recordPropertyOverridesOfMatches=true,
                changeRootNameToAssetName=false,
            };
            PrefabUtility.ConvertToPrefabInstance(target,prefab,conversion,InteractionMode.AutomatedAction);
        }

        private static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new InvalidOperationException("月の Prefab の材料がありません: "+path);}
            return asset;
        }
    }
}
