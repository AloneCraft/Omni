using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Omni.SolarSystem.Candidate;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;
using Debug=UnityEngine.Debug;

namespace Omni.SolarSystem.Editor{
    /// <summary>Europa の pending 入力から最終 height provider / CPU mesh 入力までを、非描画 preview fixture で検査する明示専用 gate。</summary>
    public static class SolarEuropaProviderGate{
        private const string Execution="TestResults/ChatConsolidation/20261026-163640/Execution02/";
        private const string AuditPin="aea981f807d84d01af91368585c1a58299a5c2b280816d5d519dc770eca5942a";
        private const double Numeric=1e-5;
        [Serializable]private sealed class Audit{public string heightBinarySha256,heightMetadataSha256;}
        [Serializable]private sealed class Prepared{public int width,height;public string binarySha256;}
        [Serializable]private sealed class Evidence{
            public string status="Running",phase,error,startedUtc,endedUtc,auditSha256,preparedSha256,manifestSha256;
            public string scope="LocalProviderAndCpuMeshFixtureOnly",scientificEvidence="ImageEstimated";
            public bool ready=false,finalProviderAssignedToTerrain,pendingCatalogRejected,pendingGroundRadiusRejected;
            public int editorPid,pinnedCount,hostTransfers;
            public double texelMeters,spacingL4,spacingL5,quantizationNodeBound=.25,catmullQuantizationWorstBound=.390625;
            public List<NodeEvidence> nodes=new List<NodeEvidence>();
            public List<PointEvidence> points=new List<PointEvidence>();
            public List<MeshEvidence> meshes=new List<MeshEvidence>();
            public List<string> errors=new List<string>(),warnings=new List<string>();
        }
        [Serializable]private sealed class NodeEvidence{
            public string key;public int level,count;
            public double maximumQuantizationError,maximumBandlimitDelta;
        }
        [Serializable]private sealed class PointEvidence{
            public string label,key,parentKey;public double x,y,z,sourceRaw,originalGridBilinear,sourceFiltered,unquantizedCubeInterpolation,localQuantizedInterpolation,finalProvider,terrainSample;
            public double sourceReaderDelta,bandlimitDelta,resamplingInterpolationDelta,quantizationDelta,quantizationBound,weightL1,chainDelta,sourceTotalDelta,parentInterpolation,parentUnquantized,parentFiltered,parentQuantizationDelta,parentQuantizationBound,parentResamplingInterpolationDelta,parentChildDelta;
        }
        [Serializable]private sealed class MeshEvidence{
            public string key,sourceStatus;public int vertices,samples;
            public double maximumPositionDelta,maximumNormalDelta;
            public bool builtFromFinalProvider,builtFromIndependentLocalGrid,builtFromStreamedRing;
            public float heightShift;
        }
        private sealed class LocalGrid{public StreamKey Key;public CellHeightGrid Grid;public double[] SourceNodes;}
        private sealed class Reference{public StreamKey Key;public double Quantized,Unquantized,WeightL1;}
        private readonly struct Direction{
            public readonly string Label;public readonly double X,Y,Z;
            public Direction(string label,double x,double y,double z){double length=Math.Sqrt(x*x+y*y+z*z);Label=label;X=x/length;Y=y/length;Z=z/length;}
        }
        private static IEnumerator s_Routine;
        private static Evidence s_Result;
        private static string s_Output;
        private static double s_Started;
        public static bool Running=>s_Routine!=null;

        /// <summary>未使用 run id と所有 Editor PID を指定する。製品 catalog / Scene / Material / GPU は変更しない。</summary>
        public static string Start(string runId,int expectedEditorPid){
            Require(!Running,"A Europa provider gate is already running.");
            Require(Regex.IsMatch(runId??"","^[A-Za-z0-9-]{1,64}$"),"Invalid run id.");
            Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor must be idle in Edit Mode.");
            Require(Process.GetCurrentProcess().Id==expectedEditorPid,"Editor PID ownership differs.");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"This gate is fixed to the authorized G checkout.");
            s_Output=Path.Combine(project,Execution,"EuropaProviderGate/runs",runId);
            Require(!Directory.Exists(s_Output)&&!File.Exists(s_Output),"Refusing an existing run.");
            Directory.CreateDirectory(s_Output);
            s_Result=new Evidence{editorPid=expectedEditorPid,startedUtc=DateTime.UtcNow.ToString("O")};
            s_Started=EditorApplication.timeSinceStartup;s_Routine=Run(project);
            Application.logMessageReceived+=OnLog;AssemblyReloadEvents.beforeAssemblyReload+=OnReload;EditorApplication.quitting+=OnQuit;EditorApplication.update+=Tick;
            return "started; result="+Path.Combine(s_Output,"result.json");
        }
        /// <summary>この fixture のみを破棄する。Editor の終了や server 操作はしない。</summary>
        public static string Cancel(){if(Running){Finish("Cancelled","Explicit cancellation.");}return "Europa provider fixture stopped";}
        private static void Require(bool value,string message){if(!value){throw new InvalidOperationException(message);}}
        private static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        private static string Hash(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}}
        private static double Spacing(double radius,int level)=>Math.PI*.5*radius*Math.Pow(2,-level)/PlanetLayerSource.CellQuads;
        private static PlanetCellFrame Frame(StreamKey key,double radius){
            PlanetCellKey cell=CellKeyMap.ToCellKey(in key);
            Require(L.Scalar.TryFromFloat((float)radius,out L.Scalar logicalRadius),"Radius conversion failed.");
            Require(PlanetCellFrame.TryCreate(in cell,in logicalRadius,out PlanetCellFrame frame),"Frame creation failed: "+key);return frame;
        }
        private static PlanetAmplifiedHeightProvider Chain(StreamedPlanetHeightProvider basis,SolarSurfaceDefinition definition){
            // SolarSurfaceController.BeginSession と同じ順・同じ引数。製品側へ共通化する変更はこの候補の範囲外。
            double radius=definition.ReferenceRadiusMeters;
            var detail=new PlanetAmplifiedHeightProvider(basis,radius,2*definition.QuadArcMeters(definition.PackMaximumLevel),definition.DetailAmplitudeMeters,
                definition.DetailHurst,definition.MinimumWavelengthMeters,definition.DetailSeed);
            return new PlanetAmplifiedHeightProvider(detail,radius,definition.RegolithWavelengthMeters,definition.RegolithAmplitudeMeters,
                definition.RegolithHurst,definition.MinimumWavelengthMeters,definition.RegolithSeed);
        }

        private static IEnumerator Run(string project){
            s_Result.phase="identity-and-production-prepared-reader";
            string prepared=Path.Combine(project,Execution,"SolarGroundAdapter/prepared-01");
            string baked=Path.Combine(project,Execution,"SolarEuropaFullGate/full-bake-01/Europa");
            s_Result.auditSha256=Hash(Path.Combine(prepared,"adapter-result.json"));
            Require(s_Result.auditSha256==AuditPin&&Hash(Path.Combine(baked,"input-adapter-result.json"))==AuditPin,"Prepared audit pin differs.");
            s_Result.manifestSha256=Hash(Path.Combine(project,Execution,"SolarEuropaFullGate/content-01/content.json"));
            Prepared info=JsonUtility.FromJson<Prepared>(File.ReadAllText(Path.Combine(prepared,"europa-height.json")));
            Require(info.width==8192&&info.height==4096,"Prepared source resolution differs.");
            Audit audit=JsonUtility.FromJson<Audit>(File.ReadAllText(Path.Combine(prepared,"adapter-result.json")));
            Require(Hash(Path.Combine(prepared,"europa-height.json"))==audit.heightMetadataSha256,"Prepared metadata differs from the pinned audit.");
            string binary=Path.Combine(prepared,"europa-height.f32");s_Result.preparedSha256=Hash(binary);
            Require(s_Result.preparedSha256==info.binarySha256&&s_Result.preparedSha256==audit.heightBinarySha256,"Prepared binary hash differs.");
            var definition=SolarEuropaPendingDefinition.Create(8901,.5f,.29761771231987083,5,4);
            Require(!definition.Ready&&definition.DetailAmplitudeMeters==0&&definition.RegolithAmplitudeMeters==0,"The pending fixture must remain Ready=false without invented detail.");
            // 非公開 reader の1回の呼出しだけを許す。製品の静的prepared状態やcatalogを書き換えない。
            MethodInfo load=typeof(SolarSurfacePackBuilder).GetMethod("LoadPrepared",BindingFlags.NonPublic|BindingFlags.Static);
            Require(load!=null&&load.GetParameters().Length==4,"Production prepared reader signature changed.");
            object[] args={SolarBody.Europa,definition,prepared,null};
            var sourceProvider=load.Invoke(null,args) as PlanetEquirectangularHeightProvider;
            Require(sourceProvider!=null,"Production reader returned another provider.");
            s_Result.texelMeters=sourceProvider.TexelMeters;s_Result.spacingL4=Spacing(definition.ReferenceRadiusMeters,4);s_Result.spacingL5=Spacing(definition.ReferenceRadiusMeters,5);
            Require(Math.Abs(s_Result.spacingL5/sourceProvider.TexelMeters-1)<1e-12,"L5 source resolution relation changed.");
            File.WriteAllText(Path.Combine(s_Output,"start-identity.json"),JsonUtility.ToJson(s_Result,true));
            yield return null;

            s_Result.phase="pending-fixture-provider-chain";
            var pool=new ArrayBufferPool(0);var files=new FileByteSource();var catalog=new PackSetCatalog();var packs=new PackFile[6];
            for(int face=0;face<6;face++){
                string path=Path.Combine(baked,definition.HeightPackName(face));int container=files.Add(path);
                catalog.Add(definition.HeightLayer,face,new PackCatalog(files,pool,container));
                packs[face]=new PackFile(File.ReadAllBytes(path));
                Require(packs[face].Header.MaxLevel==5&&packs[face].Header.Face==face,"Local height pack face/level differs.");
            }
            var config=new StreamingHostConfig{Catalog=catalog,Source=files,Store=new MemoryStore(32L*1024*1024),Pool=pool,Options=StreamingDefaults.Options()};
            config.Decoders.Add(new CellHeightGridDecoder());
            Scene preview=EditorSceneManager.NewPreviewScene();GameObject fixture=null;
            try{
                fixture=new GameObject("EuropaProviderGate (inactive)"){hideFlags=HideFlags.HideAndDontSave};fixture.SetActive(false);SceneManager.MoveGameObjectToScene(fixture,preview);
                var terrain=fixture.AddComponent<PlanetHeightTerrainSource>();var controller=fixture.AddComponent<SolarSurfaceController>();
                using(var raw=new BinaryReader(File.OpenRead(binary)))
                using(var host=new StreamingHost(config))
                using(var cells=new StreamedCellHeightSource(host,definition.HeightLayer,5)){
                    host.InternalError+=error=>s_Result.errors.Add("host: "+error);host.KeyFailed+=(key,error)=>s_Result.errors.Add(key+": "+error);
                    host.TransferFinished+=transfer=>{Require(transfer.Success,"File-host transfer failed: "+transfer.Error);s_Result.hostTransfers++;};
                    var basis=new StreamedPlanetHeightProvider(cells,definition.HeightMaximumMeters);
                    var final=Chain(basis,definition);terrain.CellHeights=cells;terrain.Configure(final,(float)definition.ReferenceRadiusMeters,definition.MaximumLevel,definition.TargetPixels);
                    Require(terrain.GridQuads==64&&!terrain.isActiveAndEnabled&&!fixture.activeInHierarchy,"Fixture must remain inactive.");
                    s_Result.finalProviderAssignedToTerrain=ReferenceEquals(terrain.Heights,final)&&ReferenceEquals(((PlanetAmplifiedHeightProvider)final.Basis).Basis,basis);
                    Require(s_Result.finalProviderAssignedToTerrain,"Terrain does not own the exact final provider instance.");
                    s_Result.pendingCatalogRejected=!SolarSurfaceCatalog.TryGet(SolarBody.Europa,out _);
                    s_Result.pendingGroundRadiusRejected=!controller.TryGroundRadius(SolarBody.Europa,new Double3(1,0,0),out _);
                    Require(s_Result.pendingCatalogRejected&&s_Result.pendingGroundRadiusRejected,"Pending Europa escaped the product catalog guard.");
                    Require(double.IsNaN(final.SampleHeightMeters(1,0,0,.05)),"Unpinned provider must fail closed with NaN.");
                    var grids=new Dictionary<StreamKey,LocalGrid>();int frame=0;
                    foreach(Direction direction in Directions()){
                        s_Result.phase="provider-point-"+direction.Label;
                        IEnumerator warm=Warm(cells,host,new[]{direction},()=>++frame);
                        try{while(warm.MoveNext()){yield return warm.Current;}}finally{(warm as IDisposable)?.Dispose();}
                        Reference reference=Evaluate(direction,5,definition,packs,sourceProvider,grids);
                        double source0=sourceProvider.SampleHeightMeters(direction.X,direction.Y,direction.Z,0);
                        double filtered=sourceProvider.SampleHeightMeters(direction.X,direction.Y,direction.Z,s_Result.spacingL5);
                        double gridRaw=OriginalBilinear(raw,info.width,info.height,direction);
                        double actual=terrain.Heights.SampleHeightMeters(direction.X,direction.Y,direction.Z,.05);
                        Require(Finite(actual)&&Math.Abs(actual-reference.Quantized)<Numeric,"Final provider differs from the independent quantized-grid interpolation: "+direction.Label);
                        Require(Math.Abs(source0-gridRaw)<Numeric,"Production prepared reader differs from the original float32 bilinear sample.");
                        double quantBound=.25*reference.WeightL1;
                        Require(reference.WeightL1<=1.5625+1e-9&&Math.Abs(reference.Quantized-reference.Unquantized)<=quantBound+Numeric,"Interpolated quantization bound failed.");
                        Require(L.Scalar.TryFromDouble(direction.X,out L.Scalar lx)&L.Scalar.TryFromDouble(direction.Y,out L.Scalar ly)&L.Scalar.TryFromDouble(direction.Z,out L.Scalar lz),"Logical direction conversion failed.");
                        var logical=new L.Vector3(in lx,in ly,in lz);Require(terrain.TrySampleHeight(in logical,out double terrainHeight),"Terrain sampling rejected the final provider.");
                        Require(Math.Abs(terrainHeight-actual)<Numeric,"Terrain and final provider sample differ.");
                        Reference parent=Evaluate(direction,4,definition,packs,sourceProvider,grids);
                        double parentFiltered=sourceProvider.SampleHeightMeters(direction.X,direction.Y,direction.Z,s_Result.spacingL4);
                        Require(Math.Abs(parent.Quantized-parent.Unquantized)<=.25*parent.WeightL1+Numeric,"Parent interpolated quantization bound failed.");
                        s_Result.points.Add(new PointEvidence{label=direction.Label,key=reference.Key.ToString(),parentKey=parent.Key.ToString(),x=direction.X,y=direction.Y,z=direction.Z,
                            sourceRaw=source0,originalGridBilinear=gridRaw,sourceFiltered=filtered,unquantizedCubeInterpolation=reference.Unquantized,localQuantizedInterpolation=reference.Quantized,
                            finalProvider=actual,terrainSample=terrainHeight,sourceReaderDelta=source0-gridRaw,bandlimitDelta=filtered-source0,resamplingInterpolationDelta=reference.Unquantized-filtered,
                            quantizationDelta=reference.Quantized-reference.Unquantized,quantizationBound=quantBound,weightL1=reference.WeightL1,chainDelta=actual-reference.Quantized,sourceTotalDelta=actual-source0,
                            parentInterpolation=parent.Quantized,parentUnquantized=parent.Unquantized,parentFiltered=parentFiltered,parentQuantizationDelta=parent.Quantized-parent.Unquantized,parentQuantizationBound=.25*parent.WeightL1,parentResamplingInterpolationDelta=parent.Unquantized-parentFiltered,parentChildDelta=reference.Quantized-parent.Quantized});
                        yield return null;
                    }
                    CheckWrap();
                    // pack上限を超えるL6はNotProvided経由で同じ最終providerを使う。CPU builderの両入口へ進める。
                    for(int face=0;face<6;face++){
                        var key=new StreamKey(definition.HeightLayer,face,6,32,32);PlanetCellFrame cellFrame=Frame(key,definition.ReferenceRadiusMeters);
                        var builder=new PlanetCellMeshBuilder(64);int count=builder.RingSide*builder.RingSide;var xs=new double[count];var ys=new double[count];var zs=new double[count];
                        builder.GridDirections(in cellFrame,definition.ReferenceRadiusMeters,xs,ys,zs);
                        var needed=new Direction[count];for(int i=0;i<count;i++){needed[i]=new Direction("mesh",xs[i],ys[i],zs[i]);}
                        IEnumerator warm=Warm(cells,host,needed,()=>++frame);
                        try{while(warm.MoveNext()){yield return warm.Current;}}finally{(warm as IDisposable)?.Dispose();}
                        // L4/L5の実際のReady ring入口も同じhostで比較し、LOD間の帯域差と量子化を混同しない。
                        for(int bakedLevel=4;bakedLevel<=5;bakedLevel++){
                            uint coordinate=1u<<(bakedLevel-1);
                            var bakedKey=new StreamKey(definition.HeightLayer,face,bakedLevel,coordinate,coordinate);PlanetCellKey bakedCell=CellKeyMap.ToCellKey(in bakedKey);
                            var streamedRing=new double[count];PlanetCellHeightStatus bakedStatus;
                            while(true){
                                bakedStatus=cells.TryGetRingHeights(in bakedCell,1,streamedRing,null,out _);
                                Require(bakedStatus!=PlanetCellHeightStatus.Unavailable,"Baked ring input unavailable.");
                                if(bakedStatus==PlanetCellHeightStatus.Ready){break;}
                                cells.PublishInterest(++frame);host.Tick(StreamingDefaults.DefaultFrameBudget());Require(s_Result.errors.Count==0,"Baked ring host failed.");yield return null;
                            }
                            LocalGrid bakedGrid=GetGrid(bakedKey,definition,packs,sourceProvider,grids);var localRing=new double[count];
                            for(int i=0;i<count;i++){localRing[i]=bakedGrid.Grid.Heights[i]*bakedGrid.Grid.Step;Require(streamedRing[i]==localRing[i],"Streamed ring differs from the local decoded grid.");}
                            PlanetCellFrame bakedFrame=Frame(bakedKey,definition.ReferenceRadiusMeters);var bakedActual=new VirtualGeometryPackedVertex[builder.SlotVertexCount];var bakedExpected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                            var bakedRecord=new MeshEvidence{key=bakedKey.ToString(),sourceStatus=bakedStatus.ToString(),vertices=bakedActual.Length};
                            var bakedRange=new Vector4(.5f,.5f,1f/(1<<bakedLevel),0);
                            bakedRecord.builtFromStreamedRing=builder.BuildFromHeights(in bakedFrame,definition.ReferenceRadiusMeters,streamedRing,default,0,bakedRange,bakedActual,0,out _,out _,out _);
                            bakedRecord.builtFromIndependentLocalGrid=builder.BuildFromHeights(in bakedFrame,definition.ReferenceRadiusMeters,localRing,default,0,bakedRange,bakedExpected,0,out _,out _,out _);
                            CompareVertices(bakedActual,bakedExpected,bakedRecord);Require(bakedRecord.builtFromStreamedRing&&bakedRecord.builtFromIndependentLocalGrid,"Baked CPU mesh build failed.");s_Result.meshes.Add(bakedRecord);
                        }
                        var heights=new double[count];for(int i=0;i<count;i++){heights[i]=Evaluate(needed[i],5,definition,packs,sourceProvider,grids).Quantized;}
                        double centerHeight=PlanetCellMeshBuilder.CenterHeight(in cellFrame,terrain.Heights,Spacing(definition.ReferenceRadiusMeters,6));
                        if(Math.Abs(centerHeight)>=terrain.HeightShiftThreshold){Require(cellFrame.TryWithHeightShift((float)centerHeight,out PlanetCellFrame shifted),"Height shift failed.");cellFrame=shifted;}
                        PlanetCellKey cell=CellKeyMap.ToCellKey(in key);
                        PlanetCellHeightStatus status=cells.TryGetRingHeights(in cell,1,new double[count],null,out _);
                        Require(status==PlanetCellHeightStatus.NotProvided,"L6 must delegate to the final provider after pinning L5.");
                        var actual=new VirtualGeometryPackedVertex[builder.SlotVertexCount];var expected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                        var record=new MeshEvidence{key=key.ToString(),sourceStatus=status.ToString(),vertices=actual.Length,heightShift=cellFrame.HeightShift};
                        Vector4 range=new Vector4(.5f,.5f,1f/64,0);
                        record.builtFromFinalProvider=builder.Build(in cellFrame,definition.ReferenceRadiusMeters,terrain.Heights,Spacing(definition.ReferenceRadiusMeters,6),0,range,actual,0,out _,out _,out _);
                        record.samples=builder.LastSamples;
                        record.builtFromIndependentLocalGrid=builder.BuildFromHeights(in cellFrame,definition.ReferenceRadiusMeters,heights,heights,0,range,expected,0,out _,out _,out _);
                        Require(record.builtFromFinalProvider&&record.builtFromIndependentLocalGrid,"CPU mesh builder rejected a prepared final provider.");
                        CompareVertices(actual,expected,record);
                        s_Result.meshes.Add(record);yield return null;
                    }
                    s_Result.pinnedCount=cells.PinnedCount;
                    Require(s_Result.points.Count==36&&s_Result.meshes.Count==18&&s_Result.hostTransfers>0,"Fixture acceptance counts are incomplete.");
                }
            }finally{
                if(fixture!=null){UnityEngine.Object.DestroyImmediate(fixture);}
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Require(s_Result.errors.Count==0,"Editor error/exception/assert occurred during the fixture.");
        }

        private static void CompareVertices(VirtualGeometryPackedVertex[] actual,VirtualGeometryPackedVertex[] expected,MeshEvidence record){
            for(int i=0;i<actual.Length;i++){
                record.maximumPositionDelta=Math.Max(record.maximumPositionDelta,(actual[i].Position-expected[i].Position).magnitude);
                record.maximumNormalDelta=Math.Max(record.maximumNormalDelta,(actual[i].Normal-expected[i].Normal).magnitude);
            }
            Require(record.maximumPositionDelta<=1e-4&&record.maximumNormalDelta<=1e-5,"CPU mesh differs between production input and independently sampled pack input.");
        }

        private static IEnumerator Warm(StreamedCellHeightSource source,StreamingHost host,IReadOnlyList<Direction> directions,Func<int> nextFrame){
            while(true){
                bool ready=true;
                foreach(Direction point in directions){PlanetCellHeightStatus status=source.RequestGridAt(point.X,point.Y,point.Z,1);Require(status!=PlanetCellHeightStatus.Unavailable,"Pin request is unavailable.");ready&=status==PlanetCellHeightStatus.Ready;}
                source.PublishInterest(nextFrame());host.Tick(StreamingDefaults.DefaultFrameBudget());Require(s_Result.errors.Count==0,"Host or Editor error while pinning.");
                if(ready){yield break;}yield return null;
            }
        }

        private static LocalGrid GetGrid(StreamKey key,SolarSurfaceDefinition definition,PackFile[] packs,PlanetEquirectangularHeightProvider original,Dictionary<StreamKey,LocalGrid> cache){
            if(cache.TryGetValue(key,out LocalGrid found)){return found;}
            PackFile pack=packs[key.Face];Require(pack.TryFind(key.Level,key.X,key.Y,out PackEntry entry)&&entry.Kind==CellHeightGridCodec.Kind,"Missing or unexpected local height entry.");
            var grid=CellHeightGridCodec.Decode(pack.Content(in entry));Require(grid.Step==.5f&&grid.Side==67&&!grid.HasShading,"Pending height grid contract changed.");
            int count=grid.Heights.Length;var xs=new double[count];var ys=new double[count];var zs=new double[count];var source=new double[count];
            PlanetCellFrame frame=Frame(key,definition.ReferenceRadiusMeters);new PlanetCellMeshBuilder(64).GridDirections(in frame,definition.ReferenceRadiusMeters,xs,ys,zs);
            var record=new NodeEvidence{key=key.ToString(),level=key.Level,count=count};double spacing=Spacing(definition.ReferenceRadiusMeters,key.Level);
            for(int i=0;i<count;i++){
                source[i]=original.SampleHeightMeters(xs[i],ys[i],zs[i],spacing);double decoded=grid.Heights[i]*grid.Step;
                record.maximumQuantizationError=Math.Max(record.maximumQuantizationError,Math.Abs(decoded-source[i]));
                record.maximumBandlimitDelta=Math.Max(record.maximumBandlimitDelta,Math.Abs(source[i]-original.SampleHeightMeters(xs[i],ys[i],zs[i],0)));
            }
            Require(record.maximumQuantizationError<=.25+Numeric,"Decoded pack node exceeds its quantization bound: "+key);
            found=new LocalGrid{Key=key,Grid=grid,SourceNodes=source};cache.Add(key,found);s_Result.nodes.Add(record);return found;
        }

        // 独立参照式はCatmull-Romの基底重みの積で評価し、実providerのprivate Interpolateは呼ばない。
        private static Reference Evaluate(Direction point,int level,SolarSurfaceDefinition definition,PackFile[] packs,PlanetEquirectangularHeightProvider original,Dictionary<StreamKey,LocalGrid> cache){
            CubeGridMap.FromDirection(point.X,point.Y,point.Z,level,64,out int face,out uint x,out uint y,out double u,out double v);
            var key=new StreamKey(definition.HeightLayer,face,level,x,y);LocalGrid local=GetGrid(key,definition,packs,original,cache);
            int i0=Math.Clamp((int)Math.Floor(u),-1,64),j0=Math.Clamp((int)Math.Floor(v),-1,64);double[] wx=Weights(u-i0),wy=Weights(v-j0);var result=new Reference{Key=key};
            for(int j=0;j<4;j++)for(int i=0;i<4;i++){
                int at=(Math.Clamp(j0-1+j,-1,65)+1)*67+Math.Clamp(i0-1+i,-1,65)+1;double w=wx[i]*wy[j];
                result.WeightL1+=Math.Abs(w);result.Quantized+=w*local.Grid.Heights[at]*local.Grid.Step;result.Unquantized+=w*local.SourceNodes[at];
            }
            return result;
        }
        private static double[] Weights(double t){double t2=t*t,t3=t2*t;return new[]{-.5*t+t2-.5*t3,1-2.5*t2+1.5*t3,.5*t+2*t2-1.5*t3,-.5*t2+.5*t3};}
        private static double OriginalBilinear(BinaryReader reader,int width,int height,Direction point){
            double u=Math.Atan2(point.Z,point.X)/(2*Math.PI)+.5,v=.5-Math.Asin(Math.Clamp(point.Y,-1,1))/Math.PI;
            double x=u*width-.5,y=v*height-.5;int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);double tx=x-Math.Floor(x),ty=y-Math.Floor(y);
            double a=Raw(reader,width,height,ix,iy),b=Raw(reader,width,height,ix+1,iy),c=Raw(reader,width,height,ix,iy+1),d=Raw(reader,width,height,ix+1,iy+1);
            return (a+(b-a)*tx)*(1-ty)+(c+(d-c)*tx)*ty;
        }
        private static float Raw(BinaryReader reader,int width,int height,int x,int y){x=((x%width)+width)%width;y=Math.Clamp(y,0,height-1);reader.BaseStream.Position=((long)y*width+x)*4;return reader.ReadSingle();}
        private static List<Direction> Directions(){
            var result=new List<Direction>();
            for(int face=0;face<6;face++){
                Vector3Int n=CubeSphere.Normal(face);result.Add(new Direction("face-center-"+face,n.x,n.y,n.z));
                CubeGridMap.DirectionFromCell(face,5,16,16,.37,.61,out double x,out double y,out double z);result.Add(new Direction("off-grid-"+face,x,y,z));
            }
            for(int axis=0;axis<3;axis++)for(int a=-1;a<=1;a+=2)for(int b=-1;b<=1;b+=2){result.Add(new Direction("edge-"+axis+"-"+a+"-"+b,axis==0?0:a,axis==1?0:(axis==0?a:b),axis==2?0:b));}
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2){result.Add(new Direction("corner-"+x+"-"+y+"-"+z,x,y,z));}
            result.Add(new Direction("wrap-positive",-1,0,0.0));result.Add(new Direction("wrap-negative",-1,0,-0.0));
            result.Add(new Direction("wrap-west-near",-1,0,1e-8));result.Add(new Direction("wrap-east-near",-1,0,-1e-8));return result;
        }
        private static void CheckWrap(){
            PointEvidence a=s_Result.points.Find(p=>p.label=="wrap-positive"),b=s_Result.points.Find(p=>p.label=="wrap-negative");
            Require(a!=null&&b!=null&&Math.Abs(a.sourceRaw-b.sourceRaw)<Numeric&&Math.Abs(a.finalProvider-b.finalProvider)<Numeric,"Exact longitude wrap differs.");
        }
        private static void OnLog(string message,string stack,LogType type){if(type==LogType.Warning){s_Result.warnings.Add(message);}else if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert){s_Result.errors.Add(type+": "+message);}}
        private static void Tick(){try{
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating){Finish("Unavailable","Editor state changed.");return;}
            Require(EditorApplication.timeSinceStartup-s_Started<240,"Provider gate exceeded 240 seconds at "+s_Result.phase);
            if(!s_Routine.MoveNext()){Finish("Passed",null);}
        }catch(Exception error){Finish("Failed",error.ToString());}}
        private static void OnReload()=>Finish("Unavailable","Assembly reload interrupted the fixture.");
        private static void OnQuit()=>Finish("Unavailable","Editor quit interrupted the fixture.");
        private static void Finish(string status,string error){
            if(s_Routine==null){return;}EditorApplication.update-=Tick;Application.logMessageReceived-=OnLog;AssemblyReloadEvents.beforeAssemblyReload-=OnReload;EditorApplication.quitting-=OnQuit;
            IEnumerator routine=s_Routine;s_Routine=null;try{(routine as IDisposable)?.Dispose();}catch(Exception cleanup){status="Failed";error=(error??"")+"\ncleanup: "+cleanup;}
            s_Result.status=status;s_Result.error=error;s_Result.endedUtc=DateTime.UtcNow.ToString("O");
            string pending=Path.Combine(s_Output,"result.pending.json");File.WriteAllText(pending,JsonUtility.ToJson(s_Result,true));File.Move(pending,Path.Combine(s_Output,"result.json"));
            Debug.Log("[SolarEuropaProviderGate] "+status+" result="+Path.Combine(s_Output,"result.json"));
        }
    }
}
