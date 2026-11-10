using System;
using System.IO;
using System.Security.Cryptography;
using Omni.SolarSystem.Candidate;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem Europaの既存prepared reader/bakerを12rootだけ通すEditor明示入口候補。
    /// 稼働Editorの所有者が既存protocol経由でBuildを呼ぶ。別Editor起動、Scene変更、終了、catalog登録をしない。
    /// </summary>
    public static class SolarEuropaRootBake{
        [Serializable]private sealed class Audit{
            public string status,body,evidence,heightBinarySha256,albedoBinarySha256,heightMetadataSha256,albedoMetadataSha256;
            public bool ready;
            public double heightMaximumMeters,meanLinearAlbedo;
            public float heightStepMeters;
        }
        [Serializable]private sealed class Prepared{
            public string body,evidence,sourceId,binary,binarySha256;
            public int strictInputVersion,width,height,channels;
            public long binaryBytes;
        }

        /// <summary>新規専用prepared folderと不存在の出力rootの絶対pathを渡す。root0は最短gateでfull LODの代替ではない。</summary>
        public static string Build(string preparedFolder,string outputRoot)=>BuildCore(preparedFolder,outputRoot,0,0,false);

        /// <summary>同じprepared入力をsource-resolutionのheight 5 / albedo 4まで焼く。Readyはfalse、既存出力は拒否する。</summary>
        public static string BuildFull(string preparedFolder,string outputRoot)=>BuildCore(preparedFolder,outputRoot,5,4,true);

        private static string BuildCore(string preparedFolder,string outputRoot,int heightLevel,int albedoLevel,bool full){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating){
                throw new InvalidOperationException("Editor is busy; explicit owner handoff required");
            }
            if(!Path.IsPathRooted(preparedFolder)||!Path.IsPathRooted(outputRoot)){throw new ArgumentException("Absolute paths required");}
            preparedFolder=Path.GetFullPath(preparedFolder);outputRoot=Path.GetFullPath(outputRoot);
            if(File.Exists(outputRoot)||Directory.Exists(outputRoot)){throw new IOException("Refusing existing output root");}
            if(!Directory.Exists(Path.GetDirectoryName(outputRoot))){throw new DirectoryNotFoundException("Output parent must be explicit");}
            string auditPath=Path.Combine(preparedFolder,"adapter-result.json");
            // full gateはroot受入済みのauditそのものへ固定し、別prepared入力へのすり替えを拒否する。
            if(full&&Hash(auditPath)!="aea981f807d84d01af91368585c1a58299a5c2b280816d5d519dc770eca5942a"){
                throw new InvalidDataException("Europa full bake requires the accepted prepared-01 audit hash");
            }
            Audit audit=JsonUtility.FromJson<Audit>(File.ReadAllText(auditPath));
            if(audit==null||audit.status!="PassedPreparedAdapterOnly"||audit.body!="Europa"||audit.evidence!="ImageEstimated"||audit.ready){
                throw new InvalidDataException("Not an accepted pending Europa prepared artifact");
            }
            CheckPrepared(preparedFolder,"height","europa-height.f32",SolarEuropaPendingDefinition.HeightSourceId,audit.heightMetadataSha256,audit.heightBinarySha256,4);
            CheckPrepared(preparedFolder,"albedo","europa-albedo.rgb8",SolarEuropaPendingDefinition.AlbedoSourceId,audit.albedoMetadataSha256,audit.albedoBinarySha256,3);
            var definition=SolarEuropaPendingDefinition.Create(audit.heightMaximumMeters,audit.heightStepMeters,audit.meanLinearAlbedo,heightLevel,albedoLevel);
            Directory.CreateDirectory(outputRoot);
            // 実測値はadapter-resultから入り、Readyはfalseを保つ。既存s_PreparedFolderへ書かない。
            string heightReport=SolarSurfacePackBuilder.BuildHeights(definition,heightLevel,outputRoot,preparedFolder);
            string albedoReport=SolarSurfacePackBuilder.BuildAlbedo(definition,albedoLevel,outputRoot,preparedFolder);
            string bodyFolder=Path.Combine(outputRoot,"Europa");
            string[] packs=Directory.GetFiles(bodyFolder,"*.otp");
            if(packs.Length!=12){throw new InvalidDataException("Expected exactly 12 face packs");}
            foreach(string name in new[]{"adapter-result.json","europa-height.json","europa-albedo.json"}){
                File.Copy(Path.Combine(preparedFolder,name),Path.Combine(bodyFolder,"input-"+name),false);
            }
            string report=full
                ?"PassedBakeOnly; Ready=false; height levels=0..5; albedo levels=0..4; face packs=12; HTTP/hash/decode/Unity draw/WebGPU/ground acceptance=NotRun\n"+heightReport+"\n"+albedoReport
                :"PassedBakeOnly; Ready=false; height roots=6; albedo roots=6; Unity draw/WebGPU/ground acceptance=NotRun\n"+heightReport+"\n"+albedoReport;
            File.WriteAllText(Path.Combine(outputRoot,full?"full-bake-report.txt":"root-bake-report.txt"),report);
            return report;
        }

        private static void CheckPrepared(string folder,string layer,string binary,string sourceId,string metadataHash,string payloadHash,int channels){
            string json=Path.Combine(folder,"europa-"+layer+".json");
            if(Hash(json)!=metadataHash){throw new InvalidDataException("Prepared metadata hash mismatch");}
            Prepared p=JsonUtility.FromJson<Prepared>(File.ReadAllText(json));
            if(p==null||p.body!="Europa"||p.evidence!="ImageEstimated"||p.strictInputVersion!=1||p.sourceId!=sourceId||p.width!=8192||p.height!=4096||p.binary!=binary||p.binaryBytes!=8192L*4096*channels||p.binarySha256!=payloadHash){
                throw new InvalidDataException("Prepared schema/identity mismatch");
            }
            if(layer=="albedo"&&p.channels!=3){throw new InvalidDataException("Expected RGB8");}
            string path=Path.Combine(folder,binary);
            if(new FileInfo(path).Length!=p.binaryBytes||Hash(path)!=payloadHash){throw new InvalidDataException("Prepared payload hash mismatch");}
        }

        private static string Hash(string path){
            using(var stream=File.OpenRead(path))using(var hash=SHA256.Create()){
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();
            }
        }
    }
}
