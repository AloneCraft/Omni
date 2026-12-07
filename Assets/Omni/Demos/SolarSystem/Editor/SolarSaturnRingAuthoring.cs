using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry.Editor;
using Omni.SolarSystem.Exploration;

namespace Omni.SolarSystem.Editor
{
    /// <summary>固定氷を既存VG Builderで変換する。SolarSystemのScene/GUID/Renderer設定を変更しない。</summary>
    [InitializeOnLoad]
    internal static class SolarSaturnRingAuthoring
    {
        [Serializable] private sealed class Data { public float[] positions, normals; public int[] indices; }
        static SolarSaturnRingAuthoring() { EditorApplication.delayCall += SolarSaturnRingRenderer.EnsureParticleAtlas; AssemblyReloadEvents.beforeAssemblyReload+=SolarSaturnRingRenderer.ReleaseParticleAtlas; }
        internal static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { throw new InvalidOperationException("Edit Mode required"); }
            const string source = "Assets/Developer/Prototypes/VirtualGeometry/Tests/Mesh/Fixtures/SharedIceCandidate.json";
            const string target = "Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRingIcePage.bytes";
            var data = JsonUtility.FromJson<Data>(File.ReadAllText(source));
            int nodes=0,triangles=0;var areas=new float[8];
            for(int shape=0;shape<8;shape++){
                var positions = new Vector3[data.positions.Length / 3];float maxRadius=0;
                for(int i=0;i<positions.Length;i++){
                    var p=new Vector3(data.positions[i*3],data.positions[i*3+1],data.positions[i*3+2]);
                    // 元の氷岩の凹凸を残し、形状ごとに伸びと低周波の欠けを変える。
                    float wave=1+.10f*Mathf.Sin(p.x*(9+shape)+p.y*7+shape*1.7f)*Mathf.Cos(p.z*11-shape);
                    p=Vector3.Scale(p,new Vector3(.8f+.04f*shape,1.04f-.025f*shape,.87f+.07f*(shape%3)))*wave;
                    positions[i]=p;maxRadius=Mathf.Max(maxRadius,p.magnitude);
                }
                for(int i=0;i<positions.Length;i++)positions[i]*=.5f/maxRadius;
                double surfaceArea=0;
                for(int t=0;t<data.indices.Length;t+=3)surfaceArea+=Vector3.Cross(positions[data.indices[t+1]]-positions[data.indices[t]],positions[data.indices[t+2]]-positions[data.indices[t]]).magnitude*.5;
                areas[shape]=(float)(surfaceArea/Math.PI);
                var mesh=new Mesh();mesh.vertices=positions;mesh.triangles=data.indices;mesh.RecalculateNormals();
                try{
                    var output = VirtualGeometryBuilder.Build(new VirtualGeometryMeshInput(positions,mesh.normals,new Vector2[positions.Length],new[]{data.indices}),
                        new VirtualGeometryBuildSettings{GenerateHierarchy=true,GenerateStreamingPages=false,MaxTrianglesPerCluster=128,PositionQuantizationBits=16});
                    string path=shape==0?target:target.Replace(".bytes",shape+".bytes");
                    File.WriteAllBytes(path,output.PageBytes);AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                    nodes+=output.Page.Nodes.Length;triangles+=output.Page.Indices.Length/3;
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
            const string stats="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRingShapeStatistics.json";
            File.WriteAllText(stats,JsonUtility.ToJson(new SaturnRingAppearance.Statistics{areas=areas},true));AssetDatabase.ImportAsset(stats);
            SaturnRingAppearance.ReloadStatistics();SolarSaturnRingRenderer.ReleaseParticleAtlas();SolarSaturnRingRenderer.EnsureParticleAtlas();
            BuildNormalAtlas();
            BuildMiddleShader();SolarSystemSceneBuilder.ConfigureSaturnMotionBlur();
            SolarGasGiantAuthoring.Build();
            return "Saturn VG pages generated: shapes=8, nodes="+nodes+", triangles="+triangles;
        }
        // 球面法線へ重ねる岩肌。全距離の粒で同じsliceとseedを使う。
        private static void BuildNormalAtlas(){
            const string path="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRockNormals.asset";
            var atlas=new Texture2DArray(128,64,8,TextureFormat.RGBA32,true,true){name="Saturn ice normals and albedo",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            for(int shape=0;shape<8;shape++){
                var colors=new Color[128*64];
                for(int y=0;y<64;y++)for(int x=0;x<128;x++){
                    float u=x/128f*Mathf.PI*2,v=y/63f*Mathf.PI;
                    var p=new Vector3(Mathf.Cos(u)*Mathf.Sin(v),Mathf.Cos(v),Mathf.Sin(u)*Mathf.Sin(v));
                    float a=Mathf.Sin(p.x*23+p.z*17+shape*2.1f)*.12f,b=Mathf.Cos(p.y*27-p.x*11+shape)*.12f;
                    var n=new Vector3(a,b,1).normalized;
                    colors[y*128+x]=new Color(n.x*.5f+.5f,n.y*.5f+.5f,n.z*.5f+.5f,.5f+.25f*Mathf.Sin(p.x*31+p.y*23+shape));
                }atlas.SetPixels(colors,shape);
            }atlas.Apply(true,false);
            var old=AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
            if(old==null)AssetDatabase.CreateAsset(atlas,path);else{EditorUtility.CopySerialized(atlas,old);EditorUtility.SetDirty(old);UnityEngine.Object.DestroyImmediate(atlas);}
            AssetDatabase.SaveAssets();
        }
        private static void BuildMiddleShader()
        {
            const string source="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SolarSaturnRingRock.shader";
            const string target="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRingParticleField.shader";
            string text=File.ReadAllText(source).Replace("\r\n","\n");
            if(!text.Contains("        ENDHLSL\n        Pass")||!text.Contains("#pragma vertex MinorVertex"))throw new InvalidOperationException("Saturn impostor shader shape changed; do not overwrite the generated shader.");
            text=text.Replace("Omni/SolarSystem/SaturnRingRock","Omni/SolarSystem/SaturnRingParticleField")
                .Replace("float _RingBatch;","float4 _RingFieldEye,_RingFieldWindow; float _RingBatch;")
                .Replace("        struct Attributes","        StructuredBuffer<float4> _RingFieldBlocks;\n        struct Attributes")
                .Replace("        ENDHLSL\n        Pass","        #include \"Assets/Omni/Demos/SolarSystem/Shaders/Common/SaturnRingParticleFieldVertex.hlsl\"\n        ENDHLSL\n        Pass")
                .Replace("#pragma vertex MinorVertex","#pragma vertex RingFieldVertex");
            text="// Generated by SolarSaturnRingAuthoring.Build from SolarSaturnRingRock.shader.\n"+text;
            if(!File.Exists(target)||File.ReadAllText(target)!=text){File.WriteAllText(target,text,new System.Text.UTF8Encoding(false));AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);}
        }
    }
}
