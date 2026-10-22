using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Blender が書く kit.json（Blender~/build_kit.py）の読み取り。寸法・LOD・UV 規約・各ファイルの SHA-256 を持つ。
    /// フィールド名は JSON のキーと同じ（JsonUtility）。
    /// </summary>
    [Serializable]
    public sealed class AsteriaKitManifest{
        [Serializable] public sealed class Lod{public string name;public int triangles;public int vertices;public float[] bounds;public float screenHeight;}
        [Serializable] public sealed class Facade{public int wall;public int top;public int topFloors;public int plinth;public int roof;}
        [Serializable] public sealed class Variant{public string type;public int variant;public string file;public string sha256;public List<Lod> lods;public Facade facade;public float[] refSize;}
        [Serializable] public sealed class Nominal{public float width;public float depth;public float height;}
        [Serializable] public sealed class Scale{public float[] horizontalScale;public float[] verticalScale;}
        [Serializable] public sealed class TypeEntry{public string type;public string description;public Nominal nominal;public Scale fit;public string placement;public List<Variant> variants;}
        [Serializable] public sealed class TextureFile{public string file;public string sha256;}
        [Serializable] public sealed class Sheet{public int resolution;public int bandCount;public float bandHeightMeters;public float widthMeters;public float texelsPerMeter;public float floorHeightMeters;public float bandPad;public float[] bandAlbedo;public List<TextureFile> textures;}

        public int kitVersion;
        public int seed;
        public string blender;
        public Sheet sheet;
        public List<TypeEntry> types;

        public const string ManifestPath=AsteriaKitImport.Folder+"/kit.json";

        public static AsteriaKitManifest Load(){
            string path=ManifestPath;
            if(!File.Exists(path)){throw new FileNotFoundException("キットの kit.json がありません。Blender~/Invoke-BuildKit.ps1 -Install で作ってください。",path);}
            return JsonUtility.FromJson<AsteriaKitManifest>(File.ReadAllText(path));
        }

        public TypeEntry FindType(string type){
            foreach(TypeEntry entry in this.types){if(entry.type==type){return entry;}}
            return null;
        }

        public static string Sha256(string path){
            using(SHA256 sha=SHA256.Create())
            using(FileStream stream=File.OpenRead(path)){
                byte[] hash=sha.ComputeHash(stream);
                var builder=new System.Text.StringBuilder(hash.Length*2);
                foreach(byte b in hash){builder.Append(b.ToString("x2"));}
                return builder.ToString();
            }
        }
    }
}
