// 固定氷メッシュのVG階層生成とLOD選択を明示的に検証する。
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Tests
{
    /// <summary>単一固定氷の階層構築と、codec前後の粗細LOD cutの一致を確認する。GPU/Sceneは使わない。</summary>
    public sealed class IceMeshHierarchyCandidateTests
    {
        private const string Fixture="Assets/Developer/Prototypes/VirtualGeometry/Tests/Mesh/Fixtures/SharedIceCandidate.json";
        private const string FixtureHash="015927b3d5287881128c84f31a816cc71c6e148d4140ca9eafa6c25c4288c52b";
        [Serializable] private sealed class Data { public float[] positions,normals; public int[] indices; }
        [Serializable] private sealed class Report
        {
            public string status="Failed",reason="Test did not complete",fixtureSha256;
            public int nativeVersion,inputTriangles,leafTriangles,nodes,roots,coarseTriangles,fineTriangles,refinedNodes,pageBytes;
            public bool hierarchyEnabled=true,transientPageDeleted,gpuExecuted,sceneOperated;
        }

        /// <summary>既GPU候補と同じ16bit/128tri。既受入q0/q16のleaf変換は繰り返さず、階層1件だけ追加する。</summary>
        [Test,Explicit("Fixed ice hierarchy CPU acceptance; select this method explicitly after source/native baseline checks.")]
        public void FixedIceHierarchyRoundTripsAndPreservesCoarseFineCuts()
        {
            string project=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
            string run=Path.Combine(project,"TestResults/SaturnVgIce/HierarchyCpu",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff"));
            Directory.CreateDirectory(run);string transient=Path.Combine(run,"transient.vgpage");var report=new Report();
            try
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)Unavailable(report,"User Play is active or changing.");
                // この段階だけをdependency前提として分類し、Builder/codec/LODの一般例外をSkipへしない。
                try{report.nativeVersion=MeshOptimizerSimplifier.Version;}
                catch(DllNotFoundException e){Unavailable(report,"Native meshoptimizer unavailable: "+e.Message);}
                catch(BadImageFormatException e){Unavailable(report,"Native meshoptimizer architecture unavailable: "+e.Message);}
                catch(EntryPointNotFoundException e){Unavailable(report,"Native meshoptimizer ABI unavailable: "+e.Message);}
                catch(InvalidOperationException e) when(e.Message.StartsWith("Unsupported meshoptimizer version",StringComparison.Ordinal))
                {Unavailable(report,e.Message);}

                byte[] fixtureBytes=File.ReadAllBytes(Path.Combine(project,Fixture));
                TextAsset imported=AssetDatabase.LoadAssetAtPath<TextAsset>(Fixture);
                Assert.That(imported,Is.Not.Null);CollectionAssert.AreEqual(fixtureBytes,imported.bytes,"Fixture importer changed bytes.");
                string canonical=System.Text.Encoding.UTF8.GetString(fixtureBytes).Replace("\r\n","\n").TrimEnd('\r','\n')+"\n";
                using(var sha=SHA256.Create())report.fixtureSha256=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(canonical))).Replace("-","").ToLowerInvariant();
                Assert.That(report.fixtureSha256,Is.EqualTo(FixtureHash));
                Data source=JsonUtility.FromJson<Data>(canonical);int count=source.positions.Length/3;
                var positions=new Vector3[count];var normals=new Vector3[count];
                for(int i=0;i<count;i++){positions[i]=Read(source.positions,i);normals[i]=Read(source.normals,i);}
                var settings=new VirtualGeometryBuildSettings{GenerateHierarchy=true,GenerateStreamingPages=false,PositionQuantizationBits=16,MaxTrianglesPerCluster=128,HierarchyFanout=8,SimplificationRatio=.5f};
                var output=VirtualGeometryBuilder.Build(new VirtualGeometryMeshInput(positions,normals,new Vector2[count],new[]{source.indices}),settings);
                Assert.That(output.InputTriangleCount,Is.EqualTo(1280));Assert.That(output.LeafTriangleCount,Is.EqualTo(1280));
                Assert.That(output.Nodes.Length,Is.GreaterThan(1),"No parent/child hierarchy was generated for fixed ice.");
                VirtualGeometryPage before=output.Page;
                Assert.That(before.RootNodeIndices.Length,Is.EqualTo(1));uint root=before.RootNodeIndices[0];
                Assert.That(root,Is.LessThan((uint)before.Nodes.Length));Assert.That(before.Nodes[root].ChildCount,Is.GreaterThan(0));
                Assert.That(before.Nodes[root].Level,Is.GreaterThan(0));
                // codec自身の既存DAG検証を通す。親子の検査実装をテストに複製しない。
                byte[] bytes=output.PageBytes;File.WriteAllBytes(transient,bytes);
                VirtualGeometryPage after=VirtualGeometryPageCodec.Read(File.ReadAllBytes(transient));
                CollectionAssert.AreEqual(before.RootNodeIndices,after.RootNodeIndices);
                CollectionAssert.AreEqual(before.GroupLinks,after.GroupLinks);
                Assert.That(after.Nodes.Length,Is.EqualTo(before.Nodes.Length));
                var coarse=Select(before,float.MaxValue);var fine=Select(before,0);
                var coarseDecoded=Select(after,float.MaxValue);var fineDecoded=Select(after,0);
                CollectionAssert.AreEqual(coarse.SelectedClusters,coarseDecoded.SelectedClusters);
                CollectionAssert.AreEqual(coarse.SelectedNodes,coarseDecoded.SelectedNodes);
                CollectionAssert.AreEqual(fine.SelectedClusters,fineDecoded.SelectedClusters);
                CollectionAssert.AreEqual(fine.RefinedNodes,fineDecoded.RefinedNodes);
                Assert.That(coarse.RefinedNodes,Is.Empty);Assert.That(fine.RefinedNodes,Is.Not.Empty);
                Assert.That(coarse.SelectedClusters,Is.Not.Empty);Assert.That(fine.SelectedClusters,Is.Not.Empty);
                // 最粗cutは単一materialのroot出力。最細は実際に三角形を増やす、有用な別表現であること。
                Assert.That(coarse.SelectedClusters.Length,Is.EqualTo((int)before.Nodes[root].ClusterCount));
                int coarseTriangles=Triangles(after,coarseDecoded),fineTriangles=Triangles(after,fineDecoded);
                Assert.That(coarseTriangles,Is.GreaterThan(0));Assert.That(fineTriangles,Is.GreaterThan(coarseTriangles),"Hierarchy exists but does not expose a finer representation.");
                Assert.That(fineTriangles,Is.LessThanOrEqualTo(output.LeafTriangleCount));
                CollectionAssert.AreEqual(fixtureBytes,File.ReadAllBytes(Path.Combine(project,Fixture)),"Fixture source changed.");
                report.inputTriangles=output.InputTriangleCount;report.leafTriangles=output.LeafTriangleCount;report.nodes=after.Nodes.Length;
                report.roots=after.RootNodeIndices.Length;report.coarseTriangles=coarseTriangles;report.fineTriangles=fineTriangles;
                report.refinedNodes=fine.RefinedNodes.Length;report.pageBytes=bytes.Length;report.status="Passed";
                report.reason="Fixed ice hierarchy, codec DAG validation and CPU coarse/fine cuts succeeded; GPU not tested.";
            }
            catch(DllNotFoundException e){Unavailable(report,"Native simplify binding unavailable: "+e.Message);}
            catch(BadImageFormatException e){Unavailable(report,"Native simplify architecture unavailable: "+e.Message);}
            catch(EntryPointNotFoundException e){Unavailable(report,"Native simplify ABI unavailable: "+e.Message);}
            catch(Exception e){if(report.status!="Unavailable")report.status="Failed";report.reason=e.ToString();throw;}
            finally
            {
                try{if(File.Exists(transient))File.Delete(transient);report.transientPageDeleted=!File.Exists(transient);if(!report.transientPageDeleted)throw new IOException("Owned transient page remained.");}
                catch(Exception e){report.status="Failed";report.reason+=" Cleanup failed: "+e;throw;}
                finally{File.WriteAllText(Path.Combine(run,"result.json"),JsonUtility.ToJson(report,true));}
            }
        }

        private static void Unavailable(Report report,string reason){report.status="Unavailable";report.reason=reason;Assert.Ignore("Unavailable: "+reason);}
        private static Vector3 Read(float[] values,int i)=>new Vector3(values[i*3],values[i*3+1],values[i*3+2]);
        private static VirtualGeometryLodSelectionResult Select(VirtualGeometryPage page,float target)
            =>VirtualGeometryCpuReferenceSelector.Select(page,new VirtualGeometryLodSelectionContext(Matrix4x4.identity,new Vector3(0,0,-2),false,40,1,256,.05f,target,0),_=>true,new HashSet<int>());
        private static int Triangles(VirtualGeometryPage page,VirtualGeometryLodSelectionResult selection)
        {int total=0;foreach(int cluster in selection.SelectedClusters)total=checked(total+(int)page.Clusters[cluster].IndexCount/3);return total;}
    }
}
