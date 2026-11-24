using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Omni.Celestial;
using Omni.SolarSystem.Ephemeris;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem.unity の読み取り専用の検査（SolarSystemAutomation の validate とテストから使います）。Scene を変更・保存しません。
    /// 検査項目: 天体・カメラの階層と Logical 値、直径と共有カタログの整合、全 Renderer が SolarSystem の Radial Lit 材質であること、
    /// カメラの Radial 設定、照明と Scene 設定、Build Settings 未登録、テクスチャが派生 manifest に sha256 付きで NASA 出典として記録されていること。
    /// </summary>
    public static class SolarSystemValidation{
        /// <summary>IAU 三軸半径の体積平均直径と、共有カタログ（平均直径）の許容差。</summary>
        public const double DiameterTolerance=0.005;
        /// <summary>派生 manifest の環の半径と、NASA の環の表（SaturnRingTable）の許容差。</summary>
        public const double RingTolerance=0.05;

        public static string Run(){
            var failures=new List<string>();var notes=new List<string>();
            Scene scene=SceneManager.GetSceneByPath(SolarSystemSceneBuilder.ScenePath);
            bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){
                if(!File.Exists(SolarSystemSceneBuilder.ScenePath)){throw new FileNotFoundException("SolarSystem.unity がありません（build を実行してください）。");}
                scene=EditorSceneManager.OpenScene(SolarSystemSceneBuilder.ScenePath,OpenSceneMode.Additive);opened=true;
            }
            try{
                CheckScene(scene,failures,notes);
                CheckCatalog(failures,notes);
                CheckTextures(failures,notes);
                if(EditorBuildSettings.scenes.Any(s=>s.path==SolarSystemSceneBuilder.ScenePath)){failures.Add("SolarSystem.unity が Build Settings に登録されています（製品デモの先頭は EarthToMoon のまま）。");}
            }finally{
                if(opened){EditorSceneManager.CloseScene(scene,true);}
            }
            string report=string.Join("\n",notes);
            if(failures.Count>0){throw new InvalidOperationException("SolarSystem の検査に失敗しました:\n"+string.Join("\n",failures)+"\n---\n"+report);}
            return "validation passed\n"+report;
        }

        private static void CheckScene(Scene scene,List<string> failures,List<string> notes){
            GameObject world=scene.GetRootGameObjects().FirstOrDefault(r=>Role(r)=="LogicalWorld");
            if(world==null||world.GetComponent<L.Transform>()==null){failures.Add("LogicalWorld（Logical Transform）がありません。");return;}
            Shader bodyShader=AssetDatabase.LoadAssetAtPath<Shader>(SolarSystemSceneBuilder.BodyShaderPath);
            Shader ringShader=AssetDatabase.LoadAssetAtPath<Shader>(SolarSystemSceneBuilder.RingShaderPath);
            if(bodyShader==null||ringShader==null){failures.Add("SolarBodyLit / SolarRing シェーダーがありません。");}
            foreach(SolarBody body in SolarBodies.All){
                Transform t=world.transform.Cast<Transform>().FirstOrDefault(c=>Role(c.gameObject)==body.ToString());
                if(t==null){failures.Add("天体がありません: "+body);continue;}
                var component=t.GetComponent<SolarSystemBody>();
                if(component==null||component.Body!=body){failures.Add("SolarSystemBody が不正です: "+body);}
                var pose=t.GetComponent<L.Transform>();
                if(pose==null){failures.Add("Logical Transform がありません: "+body);continue;}
                if(!pose.LocalScale.Equals(SolarSystemBody.DiameterScale(body))){failures.Add("直径の Logical 値が IAU の三軸半径と一致しません: "+body);}
                if(AssetDatabase.LoadAssetAtPath<Texture2D>(SolarSystemSceneBuilder.BodyTexturePath(body))==null){failures.Add("表面の画像がありません（地球はデモ共通の資産（Demos/Shared/Earth）を使い、他の天体は Tools/PrepareSolarSystemTextures.py が作ります）: "+SolarSystemSceneBuilder.BodyTexturePath(body));}
            }
            foreach(MeshRenderer renderer in world.GetComponentsInChildren<MeshRenderer>(true)){
                foreach(Material material in renderer.sharedMaterials){
                    string path=material!=null?AssetDatabase.GetAssetPath(material):"(null)";
                    if(material==null||!path.StartsWith(SolarSystemSceneBuilder.Folder+"/Materials/",StringComparison.Ordinal)){failures.Add("SolarSystem の材質以外が使われています: "+renderer.name+" "+path);continue;}
                    bool ring=renderer.gameObject.name=="SaturnRing";
                    if(material.shader!=(ring?ringShader:bodyShader)){failures.Add((ring?"SolarRing":"SolarBodyLit")+" 以外のシェーダーです: "+path);}
                    else{
                        Vector4 id=material.GetVector("_SolarBody");
                        SolarSystemBody owner=renderer.GetComponentInParent<SolarSystemBody>();
                        if(owner!=null&&Mathf.RoundToInt(id.x)!=(int)owner.Body){failures.Add("材質の _SolarBody.x が天体の SolarBody と一致しません: "+path);}
                    }
                    if(!material.HasProperty("_RadialGlobal_UseRadialTransform")){failures.Add("Radial の変換プロパティがありません: "+path);}
                }
                if(renderer.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.Off){failures.Add("影を落とす設定です: "+renderer.name);}
            }
            Transform cameraTransform=world.transform.Cast<Transform>().FirstOrDefault(c=>Role(c.gameObject)=="Main Camera");
            if(cameraTransform==null){failures.Add("Main Camera が LogicalWorld の直下にありません。");}
            else{
                var radial=cameraTransform.GetComponent<RadialCamera>();var camera=cameraTransform.GetComponent<Camera>();
                if(camera==null||camera.orthographic){failures.Add("Main Camera は透視投影の Camera が必要です。");}
                if(radial==null){failures.Add("RadialCamera がありません。");}
                else if(!((L.Scalar)radial.farClip).Equals(L.Scalar.MaxValue)){failures.Add("RadialCamera の far が上限ではありません（太陽系全体が入らない）。");}
            }
            if(scene.GetRootGameObjects().Any(r=>Role(r)=="Sunlight")){failures.Add("Sunlight（Directional Light）は撤去済みです。照明は SolarSystemShading が天体ごとに求めます。");}
            if(!scene.GetRootGameObjects().Any(r=>r.GetComponent<SolarSystemShading>()!=null)){failures.Add("SolarSystem Shading（SolarSystemShading）がありません。");}
            if(scene.GetRootGameObjects().Any(r=>r.GetComponentInChildren<Light>(true)!=null)){failures.Add("Scene に Light があります（照明は Light を使いません）。");}
            var director=scene.GetRootGameObjects().Select(r=>r.GetComponent<SolarSystemDirector>()).FirstOrDefault(d=>d!=null);
            if(director==null){failures.Add("SolarSystem Director がありません。");}
            else if(director.Bodies==null||director.Bodies.Length!=SolarBodies.Count||director.Bodies.Any(b=>b==null)||director.RenderCamera==null||director.CameraPose==null){failures.Add("SolarSystem Director の参照が不足しています。");}
            notes.Add("scene: bodies="+SolarBodies.Count+" renderers="+world.GetComponentsInChildren<MeshRenderer>(true).Length);
        }

        private static void CheckCatalog(List<string> failures,List<string> notes){
            CelestialCatalogSnapshot catalog=CelestialCatalogRuntime.GetSnapshotOrThrow(global::Omni.Demos.Celestial.DemoCelestialCatalog.LoadForEditor());
            foreach(SolarBody body in SolarBodies.Primary){
                if(!catalog.TryGet(body.ToString(),out CelestialBodySnapshot snapshot)){failures.Add("共有カタログに天体がありません: "+body);continue;}
                double catalogDiameter=SolarSystemMath.Read(snapshot.Physical.DiameterMeters);
                Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
                double mean=2*Math.Pow(radii.X*radii.Y*radii.Z,1.0/3.0);
                double error=Math.Abs(mean-catalogDiameter)/catalogDiameter;
                if(error>DiameterTolerance){failures.Add(FormattableString.Invariant($"{body}: IAU の体積平均直径 {mean:0} m と共有カタログ {catalogDiameter:0} m の差 {error:P2}"));}
                notes.Add(FormattableString.Invariant($"{body}: IAU mean diameter {mean/1000:0.0} km, catalog {catalogDiameter/1000:0.0} km ({error:P3})"));
            }
            SolarSystemSceneBuilder.RingRadii(out double inner,out double outer);
            // NASA の環の表（SaturnRingTable、NSSDCA Saturnian Rings Fact Sheet）の C 環の内縁と F 環の半径と比べる。共有カタログの環定義は開発環境にしかない。
            double equatorial=SaturnRingTable.EquatorialRadiusKm;
            double tableInner=SaturnRingTable.CRingInnerEdgeKm/equatorial,tableOuter=SaturnRingTable.FRingKm/equatorial;
            string ringNote=FormattableString.Invariant($"ring: NASA model {inner:0.000}-{outer:0.000} Req, NASA fact sheet C inner edge - F ring {tableInner:0.000}-{tableOuter:0.000} Req");
            notes.Add(ringNote);
            if(Math.Abs(inner-tableInner)/tableInner>RingTolerance){failures.Add("環の内縁が NASA の表と大きく異なります: "+ringNote);}
            if(Math.Abs(outer-tableOuter)/tableOuter>RingTolerance){failures.Add("環の外縁が NASA の表と大きく異なります: "+ringNote);}
        }

        private static void CheckTextures(List<string> failures,List<string> notes){
            string manifest=File.ReadAllText(SolarSystemSceneBuilder.DerivedManifestPath);
            string sources=File.ReadAllText("ExternalData/SolarSystem/sources.json");
            foreach(string path in Directory.GetFiles(SolarSystemTextureImport.Folder).Where(p=>!p.EndsWith(".meta",StringComparison.Ordinal))){
                string asset=path.Replace('\\','/');
                Match row=Regex.Match(manifest,"\"path\"\\s*:\\s*\""+Regex.Escape(asset)+"\"\\s*,\\s*\"bytes\"\\s*:\\s*(\\d+)\\s*,\\s*\"sha256\"\\s*:\\s*\"([0-9a-f]{64})\"(.*?)\"script\"",RegexOptions.Singleline);
                if(!row.Success){failures.Add("派生 manifest に記録のないテクスチャです: "+asset);continue;}
                string sha;using(var stream=File.OpenRead(path)){sha=BitConverter.ToString(SHA256.Create().ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
                if(sha!=row.Groups[2].Value){failures.Add("テクスチャの sha256 が manifest と一致しません: "+asset);}
                foreach(Match id in Regex.Matches(row.Groups[3].Value,"\"([a-z0-9-]+)\"")){
                    Match source=Regex.Match(sources,"\"id\"\\s*:\\s*\""+Regex.Escape(id.Groups[1].Value)+"\"\\s*,\\s*\"provider\"\\s*:\\s*\"([a-z-]+)\"");
                    if(!source.Success){continue;}
                    if(source.Groups[1].Value!="nasa"&&source.Groups[1].Value!="nasa-jpl"&&source.Groups[1].Value!="usgs"){failures.Add("NASA／JPL／USGS 以外の出典のテクスチャです: "+asset+" <- "+id.Groups[1].Value);}
                }
            }
            notes.Add("textures: "+Directory.GetFiles(SolarSystemTextureImport.Folder).Count(p=>!p.EndsWith(".meta",StringComparison.Ordinal))+" files verified against "+SolarSystemSceneBuilder.DerivedManifestPath);
        }

        private static string Role(GameObject g){var role=g.GetComponent<SolarSystemGeneratedRole>();return role!=null?role.Id:null;}
    }
}
