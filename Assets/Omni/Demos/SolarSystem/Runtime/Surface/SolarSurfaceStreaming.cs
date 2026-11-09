using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEngine;
using VirtualGeometry.Streaming;

namespace Omni.SolarSystem.Surface{
    /// <summary>
    /// 1 天体の地表のストリーミング一式(host・取得元・カタログ・ストア)。Moon デモの MoonStreaming を天体の定義でパラメータ化したもの
    /// (デモ間でコードを共有しない方針なので写した)。場所が URL なら <see cref="HttpByteSource"/>(WebGL も同じ)、フォルダなら <see cref="FileByteSource"/>。
    /// ストアはメモリ(LRU)とディスク(persistentDataPath、WebGL は IndexedDB)の 2 段。ディスクの場所は天体ごと("SolarSystem-" + 天体名)。
    /// </summary>
    public sealed partial class SolarSurfaceStreaming:IDisposable{
        public const int ConcurrentRequests=4;
        public const int MemoryBudgetMegabytes=64,DiskCacheMegabytes=256;
        public const string ContentArgument="solar-content=";
        /// <summary>起動引数・URL のクエリで、地表の pack の親の場所を上書きする(その下の天体名のフォルダを読む)。</summary>
        public const string LocationArgument="solar-surfaces=";

        private readonly List<PackCatalog> m_HeightCatalogs=new List<PackCatalog>();
        private SolarContentSource m_ContentSource;
        private MemoryStore m_Memory;
        private SolarTrackedByteSource m_Tracked;
        private SolarSurfaceStreaming(StreamingOptions options=null){this.Options=options??StreamingDefaults.Options();}

        public StreamingHost Host{get;private set;}
        public string Location{get;private set;}
        public bool IsHttp{get;private set;}
        public FrameBudget FrameBudget{get;private set;}
        public readonly StreamingOptions Options;

        public static SolarSurfaceStreaming Create(SolarSurfaceDefinition definition){
            if(definition==null){throw new ArgumentNullException(nameof(definition));}
            string content=SolarSystemDirector.FindArgumentValue(ContentArgument,Environment.GetCommandLineArgs(),Application.absoluteURL);
            if(content!=null){return Create(definition,content);}
            var result=new SolarSurfaceStreaming();
            var pool=new ArrayBufferPool();
            string location=ResolveLocation(definition);
            result.Location=location;
            bool http=location.Contains("://");
            result.IsHttp=http;
            IByteSource source;
            var heights=new int[definition.FaceCount];
            var albedos=new int[definition.FaceCount];
            if(http){
                var httpSource=new HttpByteSource(ConcurrentRequests);
                for(int face=0;face<heights.Length;face++){
                    heights[face]=httpSource.Add(location+definition.HeightPackName(face));
                    albedos[face]=httpSource.Add(location+definition.AlbedoPackName(face));
                }
                source=httpSource;
            }else{
                var fileSource=new FileByteSource();
                for(int face=0;face<heights.Length;face++){
                    heights[face]=fileSource.Add(Path.Combine(location,definition.HeightPackName(face)));
                    albedos[face]=fileSource.Add(Path.Combine(location,definition.AlbedoPackName(face)));
                }
                source=result.m_Tracked=new SolarTrackedByteSource(fileSource);
            }
            var catalog=new PackSetCatalog();
            for(int face=0;face<heights.Length;face++){
                var height=new PackCatalog(source,pool,heights[face]);
                result.m_HeightCatalogs.Add(height);
                catalog.Add(definition.HeightLayer,face,height);
                catalog.Add(definition.AlbedoLayer,face,new PackCatalog(source,pool,albedos[face]));
            }
            result.m_Memory=new MemoryStore(MemoryBudgetMegabytes*1024L*1024L);
            IContentStore store=result.m_Memory;
            try{
                FileStore disk=StreamingDefaults.CreateDiskStore("SolarSystem-"+definition.Body,DiskCacheMegabytes*1024L*1024L,pool);
                store=new TieredStore((MemoryStore)store,disk);
            }catch(Exception error){
                // ディスクが使えなくてもメモリだけで動く(キャッシュなので)。
                Debug.LogWarning("[SolarSurface] The disk cache is unavailable: "+error.Message);
            }
            result.Options.MaximumInFlightRequests=Math.Min(result.Options.MaximumInFlightRequests,ConcurrentRequests);
            var config=new StreamingHostConfig{Catalog=catalog,Source=source,Store=store,Options=result.Options,Pool=pool};
            config.Decoders.Add(new CellHeightGridDecoder());
            config.Decoders.Add(new ImageTileDecoder(definition.AlbedoTileSize*definition.AlbedoTileSize));
            result.Host=new StreamingHost(config);
            result.FrameBudget=StreamingDefaults.DefaultFrameBudget();
            return result;
        }

        /// <summary>content.json を明示したときだけ、pack を検証済み chunk から読む。テストでもこの入口を使う。</summary>
        public static SolarSurfaceStreaming Create(SolarSurfaceDefinition definition,string contentManifestLocation){
            if(definition==null){throw new ArgumentNullException(nameof(definition));}
            if(string.IsNullOrWhiteSpace(contentManifestLocation)){throw new ArgumentException("A content manifest location is required.",nameof(contentManifestLocation));}
            string location=ResolveContentLocation(contentManifestLocation);
            var result=new SolarSurfaceStreaming{Location=location,IsHttp=Uri.TryCreate(location,UriKind.Absolute,out Uri uri)&&
                (uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps)};
            var pool=new ArrayBufferPool();
            var names=new string[definition.FaceCount*2];
            var heights=new int[definition.FaceCount];
            var albedos=new int[definition.FaceCount];
            for(int face=0;face<definition.FaceCount;face++){
                heights[face]=face*2;albedos[face]=face*2+1;
                names[heights[face]]=definition.Body+"/"+definition.HeightPackName(face);
                names[albedos[face]]=definition.Body+"/"+definition.AlbedoPackName(face);
            }
            var content=new SolarContentSource(location,names);
            result.m_ContentSource=content;
            try{
                var catalog=new PackSetCatalog();
                for(int face=0;face<definition.FaceCount;face++){
                    var height=new PackCatalog(content,pool,heights[face]);
                    result.m_HeightCatalogs.Add(height);
                    catalog.Add(definition.HeightLayer,face,height);
                    catalog.Add(definition.AlbedoLayer,face,new PackCatalog(content,pool,albedos[face]));
                }
                result.m_Memory=new MemoryStore(32L*1024*1024);
                IContentStore store=result.m_Memory;
                try{
                    FileStore disk=StreamingDefaults.CreateDiskStore("SolarSystem-"+definition.Body,DiskCacheMegabytes*1024L*1024L,pool);
                    store=new TieredStore((MemoryStore)store,disk);
                }catch(Exception error){Debug.LogWarning("[SolarSurface] The disk cache is unavailable: "+error.Message);}
                result.Options.MaximumInFlightRequests=Math.Min(result.Options.MaximumInFlightRequests,ConcurrentRequests);
                var config=new StreamingHostConfig{Catalog=catalog,Source=content,Store=store,Options=result.Options,Pool=pool};
                config.Decoders.Add(new CellHeightGridDecoder());
                config.Decoders.Add(new ImageTileDecoder(definition.AlbedoTileSize*definition.AlbedoTileSize));
                result.Host=new StreamingHost(config);
                result.FrameBudget=StreamingDefaults.DefaultFrameBudget();
                return result;
            }catch{content.Dispose();throw;}
        }

        private static string ResolveContentLocation(string value){
            string location=value.Trim();
            if((location.StartsWith("./",StringComparison.Ordinal)||location.StartsWith("../",StringComparison.Ordinal))&&!string.IsNullOrEmpty(Application.absoluteURL)){
                location=new Uri(new Uri(Application.absoluteURL),location).AbsoluteUri;
            }
            const string streamingAssets="StreamingAssets/";
            if(location.StartsWith(streamingAssets,StringComparison.OrdinalIgnoreCase)){
                location=Application.streamingAssetsPath.TrimEnd('/','\\')+"/"+location.Substring(streamingAssets.Length);
            }
            return location;
        }

        /// <summary>
        /// 高さの pack の内容(半径・Cell の格子の数)を定義と照合する。全面の目録が読めるまでは null、一致すれば true、
        /// 違う・読めなければ false と理由(違う pack を正しい天体のものとして描かない)。
        /// </summary>
        public bool? ValidateHeights(SolarSurfaceDefinition definition,out string reason){
            reason=null;
            foreach(PackCatalog catalog in this.m_HeightCatalogs){
                if(catalog.State==PackCatalog.InitState.Failed){reason="高さの pack を読めません: "+catalog.Error;return false;}
                if(catalog.State!=PackCatalog.InitState.Ready){return null;}
                IReadOnlyDictionary<string,string> metadata=catalog.Metadata;
                if(metadata==null||!metadata.TryGetValue("radius",out string radiusText)||
                    !double.TryParse(radiusText,NumberStyles.Float,CultureInfo.InvariantCulture,out double radius)){
                    reason="高さの pack に半径がありません。";return false;
                }
                if(Math.Abs(radius-definition.ReferenceRadiusMeters)>1e-6*definition.ReferenceRadiusMeters){
                    reason="高さの pack の半径 "+radiusText+" m が定義の "+definition.ReferenceRadiusMeters.ToString("R",CultureInfo.InvariantCulture)+" m と違います。";return false;
                }
                if(!metadata.TryGetValue("cellQuads",out string quads)||quads!=VirtualGeometry.World.PlanetLayerSource.CellQuads.ToString(CultureInfo.InvariantCulture)){
                    reason="高さの pack の Cell の格子の数が違います。";return false;
                }
            }
            return true;
        }

        /// <summary>実際の場所(StreamingAssets と相対 URL を展開し、末尾に区切りを付ける)。</summary>
        public static string ResolveLocation(SolarSurfaceDefinition definition){
            string location;
            string overridden=SolarSystemDirector.FindArgumentValue(LocationArgument,Environment.GetCommandLineArgs(),Application.absoluteURL);
            if(!string.IsNullOrEmpty(overridden)){
                location=overridden.TrimEnd('/')+"/"+definition.Body;
            }else if(Application.platform==RuntimePlatform.WebGLPlayer){
                location=definition.WebLocation;
            }else if(Application.isEditor){
                location=definition.EditorLocation;
            }else{
                location=definition.PlayerLocation;
            }
            location=(location??string.Empty).Trim();
            if((location.StartsWith("./",StringComparison.Ordinal)||location.StartsWith("../",StringComparison.Ordinal))&&!string.IsNullOrEmpty(Application.absoluteURL)){
                location=new Uri(new Uri(Application.absoluteURL),location).AbsoluteUri;
            }
            const string streamingAssets="StreamingAssets/";
            if(location.StartsWith(streamingAssets,StringComparison.OrdinalIgnoreCase)||string.Equals(location,"StreamingAssets",StringComparison.OrdinalIgnoreCase)){
                string rest=location.Length>streamingAssets.Length?location.Substring(streamingAssets.Length):string.Empty;
                location=Application.streamingAssetsPath.TrimEnd('/','\\')+"/"+rest;
            }
            if(!location.EndsWith("/",StringComparison.Ordinal)&&!location.EndsWith("\\",StringComparison.Ordinal)){location+="/";}
            return location;
        }

        public void Dispose(){
            this.Host?.Dispose();
            this.Host=null;
            this.m_ContentSource?.Dispose();
            this.m_ContentSource=null;
            this.m_Tracked?.Dispose();this.m_Tracked=null;
            this.m_LocalIo?.Dispose();this.m_LocalIo=null;
            this.m_Memory?.Clear();this.m_Memory=null;
            this.m_HeightCatalogs.Clear();
        }
    }
}
