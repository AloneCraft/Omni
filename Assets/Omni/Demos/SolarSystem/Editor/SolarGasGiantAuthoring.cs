using System;
using System.Collections.Generic;
using System.IO;
using Omni.GasGiants;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualizedGeometry.Editor;

namespace Omni.SolarSystem.Editor
{
    /// <summary>共通密度場から雲塊の等値面を作り、既存VG Builderで階層を生成する。</summary>
    [InitializeOnLoad]
    internal static class SolarGasGiantAuthoring
    {
        private const string Folder="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/";
        [MenuItem("Omni/Solar System/Build Gas Giant Clouds")]
        internal static void Build()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode required");
            BuildProfile("Saturn",new Color(.89f,.79f,.61f),new Color(.48f,.29f,.12f),173,80,1);
            BuildProfile("Jupiter",new Color(.86f,.77f,.65f),new Color(.55f,.25f,.11f),319,110,1.2f);
            BuildProfile("Uranus",new Color(.60f,.88f,.87f),new Color(.15f,.40f,.44f),521,70,.35f);
            BuildProfile("Neptune",new Color(.43f,.64f,.91f),new Color(.09f,.20f,.47f),727,160,.7f);
            var positions=new List<Vector3>();var normals=new List<Vector3>();var indices=new List<int>();
            const int n=24;const float step=1.2f/n;
            int[,] tetra={{0,5,1,6},{0,1,2,6},{0,2,3,6},{0,3,7,6},{0,7,4,6},{0,4,5,6}};
            var offsets=new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(1,1,0),new Vector3(0,1,0),new Vector3(0,0,1),new Vector3(1,0,1),new Vector3(1,1,1),new Vector3(0,1,1)};
            var p=new Vector3[8];var d=new float[8];var crossings=new List<Vector3>(4);
            int[,] edges={{0,1},{0,2},{0,3},{1,2},{1,3},{2,3}};
            Vector3 Normal(Vector3 point)
            {
                const float e=.0002f;
                return new Vector3(GasGiantCloudField.Sdf(point+Vector3.right*e)-GasGiantCloudField.Sdf(point-Vector3.right*e),GasGiantCloudField.Sdf(point+Vector3.up*e)-GasGiantCloudField.Sdf(point-Vector3.up*e),GasGiantCloudField.Sdf(point+Vector3.forward*e)-GasGiantCloudField.Sdf(point-Vector3.forward*e)).normalized;
            }
            void Triangle(Vector3 a,Vector3 b,Vector3 c)
            {
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),Normal((a+b+c)/3))<0){var swap=b;b=c;c=swap;}
                foreach(var point in new[]{a,b,c}){indices.Add(positions.Count);positions.Add(point);normals.Add(Normal(point));}
            }
            for(int z=0;z<n;z++)for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                for(int j=0;j<8;j++){p[j]=(new Vector3(x,y,z)+offsets[j])*step-Vector3.one*.6f;d[j]=GasGiantCloudField.Sdf(p[j]);}
                for(int t=0;t<6;t++)
                {
                    crossings.Clear();
                    for(int e=0;e<6;e++){int a=tetra[t,edges[e,0]],b=tetra[t,edges[e,1]];if((d[a]<0)==(d[b]<0))continue;crossings.Add(Vector3.Lerp(p[a],p[b],d[a]/(d[a]-d[b])));}
                    if(crossings.Count<3)continue;
                    var center=Vector3.zero;foreach(var q in crossings)center+=q;center/=crossings.Count;
                    var normal=Normal(center);var right=(crossings[0]-center).normalized;var up=Vector3.Cross(normal,right);
                    crossings.Sort((a,b)=>Mathf.Atan2(Vector3.Dot(a-center,up),Vector3.Dot(a-center,right)).CompareTo(Mathf.Atan2(Vector3.Dot(b-center,up),Vector3.Dot(b-center,right))));
                    for(int i=1;i<crossings.Count-1;i++)Triangle(crossings[0],crossings[i],crossings[i+1]);
                }
            }
            var result=VirtualGeometryBuilder.Build(new VirtualGeometryMeshInput(positions.ToArray(),normals.ToArray(),new Vector2[positions.Count],new[]{indices.ToArray()}),new VirtualGeometryBuildSettings{GenerateHierarchy=true,GenerateStreamingPages=false,MaxTrianglesPerCluster=128,PositionQuantizationBits=16});
            File.WriteAllBytes(Folder+"GasCloudPage.bytes",result.PageBytes);AssetDatabase.ImportAsset(Folder+"GasCloudPage.bytes",ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();Debug.Log("Gas clouds generated: "+indices.Count/3+" triangles, "+result.Page.Nodes.Length+" VG nodes; four planet profiles");
        }
        private const string DiagnosticKey="Omni.GasDiagnostic.Output";
        static SolarGasGiantAuthoring(){EditorApplication.update+=PollDiagnostic;}
        public static void DiagnosticCommandLine(){
            var args=Environment.GetCommandLineArgs();
            string output=SolarSystemDirector.FindArgumentValue("gas-output=",args,"");
            if(string.IsNullOrWhiteSpace(output)||SolarSystemDirector.FindArgumentValue("gas-probe=",args,"")!="1")throw new InvalidOperationException("Explicit gas-probe and gas-output arguments required");
            output=Path.GetFullPath(output);if(File.Exists(Path.Combine(output,"gas-report.json")))throw new InvalidOperationException("Fresh diagnostic output required");
            Build();Directory.CreateDirectory(output);SessionState.SetString(DiagnosticKey,output);SessionState.SetFloat(DiagnosticKey+".start",(float)EditorApplication.timeSinceStartup);
            // CLIの所有Editorでは完全なScene/Domain Reloadを使い、更新直後の再生を同一コールスタックで始めない。
            EditorSettings.enterPlayModeOptions=EnterPlayModeOptions.None;EditorSettings.enterPlayModeOptionsEnabled=false;
            EditorSceneManager.OpenScene("Assets/Omni/Demos/SolarSystem/SolarSystem.unity");
            SessionState.SetBool(DiagnosticKey+".pendingPlay",true);
        }
        private static void PollDiagnostic(){
            string output=SessionState.GetString(DiagnosticKey,"");if(string.IsNullOrEmpty(output))return;
            if(SessionState.GetBool(DiagnosticKey+".pendingPlay",false)){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
                SessionState.SetBool(DiagnosticKey+".pendingPlay",false);
                SessionState.SetFloat(DiagnosticKey+".start",(float)EditorApplication.timeSinceStartup);
                Debug.Log("Gas diagnostic entering full-reload Play after asset update completion");
                EditorApplication.isPlaying=true;return;
            }
            string result=Path.Combine(output,"gas-report.json");
            if(File.Exists(result)){
                if(EditorApplication.isPlaying){EditorApplication.isPlaying=false;return;}
                bool passed=File.ReadAllText(result).Contains("\"completed\": true");SessionState.EraseString(DiagnosticKey);EditorApplication.Exit(passed?0:2);return;
            }
            if(EditorApplication.timeSinceStartup-SessionState.GetFloat(DiagnosticKey+".start",0)>600){SessionState.EraseString(DiagnosticKey);EditorApplication.Exit(3);}
        }
        private static void BuildProfile(string name,Color cloud,Color deep,int seed,float wind,float lightning)
        {
            string path=Folder+name+"GasCloud.asset";var profile=AssetDatabase.LoadAssetAtPath<GasGiantCloudProfile>(path);
            if(profile==null){profile=ScriptableObject.CreateInstance<GasGiantCloudProfile>();AssetDatabase.CreateAsset(profile,path);}
            profile.CloudColor=cloud;profile.DeepColor=deep;profile.Seed=seed;profile.WindMetersPerSecond=wind;profile.Lightning=lightning;
            EditorUtility.SetDirty(profile);
        }
    }
}
