using System;
using Omni.Streaming.Unity;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// 月の pack(高さと色、<see cref="MoonStreaming"/>)を読み込み、VG の地形へつなぐ共通の部品です。月を描くデモ(Moon・EarthToMoon)が同じ手順で使います。
    /// 用意する物: 読み込み(<see cref="MoonStreaming"/>)、それを毎フレーム進める <see cref="StreamingBehaviour"/>、高さを Cell へ届ける <see cref="StreamedTerrainConnector"/>、
    /// 色のタイルの置き場(<see cref="CellTileCache"/>)、届いた高さの読み出し(<see cref="StreamedPlanetHeightProvider"/>)、任意で常駐する粗い層(<see cref="ResidentCellHeights"/>)。
    /// 部品は <c>owner</c> の GameObject に足します(Edit Mode では、呼び出し側が隠した保存しない GameObject を渡します)。
    /// 届いていない高さは NaN で、偽の高さで埋めません。色のタイルの配列をどこに置くか(global か材質の複製か)は呼び出し側が決めます。
    /// </summary>
    public sealed class MoonSurfaceStreams:IDisposable{
        public MoonStreaming Streaming{get;private set;}
        public StreamingBehaviour Driver{get;private set;}
        public StreamedTerrainConnector Connector{get;private set;}
        public CellTileCache TileCache{get;private set;}
        /// <summary>届いた高さ(VG の向き。届いていない所は NaN)。</summary>
        public StreamedPlanetHeightProvider StreamedHeights{get;private set;}
        /// <summary>常駐する粗い層(作らなかったときは null)。接地などの問い合わせで、細かい格子が届いていない所の予備に使います。</summary>
        public ResidentCellHeights Resident{get;private set;}

        private MoonSurfaceStreams(){}

        /// <summary>
        /// 読み込みを始め、地形へつなぎます。
        /// </summary>
        /// <param name="owner">読み込みを進める部品と、地形へつなぐ部品を足す GameObject。</param>
        /// <param name="settings">pack の場所などの設定(null なら既定の設定)。</param>
        /// <param name="terrain">高さをつなぐ地形。null なら高さの読み出しだけ用意します(汎用の描画で、呼び出し側が Cell を作るとき)。</param>
        /// <param name="backgroundPump">描画の止まった背面のタブでも取得と展開を進めるか(Web 版の Moon デモ)。</param>
        /// <param name="residentLevel">常駐する粗い層の階層。負なら作りません。</param>
        /// <param name="beforeAttach">読み込みを作った直後、進め始める前に呼ぶ処理(初回の色の先読みなど)。null 可。</param>
        public static MoonSurfaceStreams Create(GameObject owner,MoonStreamingSettings settings,PlanetHeightTerrainSource terrain,bool backgroundPump,int residentLevel,Action<MoonStreaming> beforeAttach=null){
            if(owner==null){throw new ArgumentNullException(nameof(owner));}
            var result=new MoonSurfaceStreams();
            try{
                MoonStreamingSettings active=settings!=null?settings:ScriptableObject.CreateInstance<MoonStreamingSettings>();
                result.Streaming=MoonStreaming.Create(active);
                beforeAttach?.Invoke(result.Streaming);
                result.Driver=owner.GetComponent<StreamingBehaviour>();
                if(result.Driver==null){result.Driver=owner.AddComponent<StreamingBehaviour>();}
                result.Driver.Attach(result.Streaming.Host,result.Streaming.FrameBudget);
                if(backgroundPump){result.Driver.BackgroundPump=true;}
                result.Connector=owner.GetComponent<StreamedTerrainConnector>();
                if(result.Connector==null){result.Connector=owner.AddComponent<StreamedTerrainConnector>();}
                if(terrain!=null){result.Connector.Connect(terrain,result.Streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);}
                else{result.Connector.Connect(result.Streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);}
                if(residentLevel>=0){
                    result.Resident=new ResidentCellHeights(result.Streaming.Host,MoonDefinition.HeightLayer,residentLevel,MoonDefinition.HeightMaximumMeters);
                }
                // 色のタイル(Cell ごとの画像。GPU の Texture2DArray)。Cell ごとの slice と変換は Cell の draw の値として渡る。
                result.TileCache=new CellTileCache(MoonDefinition.TileCacheSlices,MoonDefinition.AlbedoTileSize);
                result.Connector.ConnectTiles(result.Streaming.Host,MoonDefinition.AlbedoLayer,MoonDefinition.AlbedoMaximumLevel,result.TileCache,MoonDefinition.AlbedoBorder);
                result.StreamedHeights=new StreamedPlanetHeightProvider(result.Connector.Source,MoonDefinition.HeightMaximumMeters);
                return result;
            }catch{
                result.Dispose();
                throw;
            }
        }

        /// <summary>常駐する粗い層を進めます(毎フレーム)。</summary>
        public void Tick(){this.Resident?.Tick();}

        /// <summary>用意した物を片付けます。足した部品(StreamingBehaviour・StreamedTerrainConnector)は GameObject に残ります(地形とのつながりは切ります)。</summary>
        public void Dispose(){
            this.Resident?.Dispose();this.Resident=null;
            this.Connector?.Disconnect();
            this.TileCache?.Dispose();this.TileCache=null;
            this.Streaming?.Dispose();this.Streaming=null;
            this.StreamedHeights=null;
        }
    }

    /// <summary>
    /// 月の高さに、実データ(pack の階層 <see cref="MoonDefinition.PackMaximumLevel"/>、2 quad の波長)より細かい凸凹を重ねる共通の手順です。
    /// 細部(波長 5 km 付近から)と砂(波長 1 m 以下)の値とシードは、月を描く全てのデモで共通(<see cref="Omni.Demos.Bodies.BodySurfaceProfiles.Moon"/>)。
    /// </summary>
    public static class MoonHeightLayers{
        /// <summary>
        /// <paramref name="measured"/> に細部と砂を重ねます。戻り値は砂まで重ねた高さ、<paramref name="detail"/> は細部だけを重ねた途中の高さです。
        /// </summary>
        /// <param name="regolithMinimumWavelengthMeters">砂の層の最短の波長(m)。目の高さ 1 cm まで寄る Moon デモは <see cref="MoonDefinition.RegolithMinimumWavelengthMeters"/>。</param>
        public static PlanetAmplifiedHeightProvider AddDetail(IPlanetHeightProvider measured,double regolithMinimumWavelengthMeters,out PlanetAmplifiedHeightProvider detail){
            if(measured==null){throw new ArgumentNullException(nameof(measured));}
            double cutoff=2*MoonDefinition.QuadArcMeters(MoonDefinition.PackMaximumLevel);
            detail=new PlanetAmplifiedHeightProvider(measured,MoonDefinition.RadiusMeters,cutoff,MoonDefinition.DetailAmplitudeMeters,MoonDefinition.DetailHurst,
                MoonDefinition.MinimumWavelengthMeters,MoonDefinition.DetailSeed);
            return new PlanetAmplifiedHeightProvider(detail,MoonDefinition.RadiusMeters,MoonDefinition.RegolithWavelengthMeters,MoonDefinition.RegolithAmplitudeMeters,
                MoonDefinition.RegolithHurst,regolithMinimumWavelengthMeters,MoonDefinition.RegolithSeed);
        }
    }
}
