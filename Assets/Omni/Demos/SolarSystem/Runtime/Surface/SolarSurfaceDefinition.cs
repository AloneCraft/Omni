using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Surface{
    /// <summary>
    /// 地表(VG の球の地形)を持つ天体の定義。半径、ストリーミングする pack の層・名前・階層、高さの範囲、VG の値、
    /// DEM より細かい所を作る増幅(細部・砂)、メッシュ球と地形を切り替える高度、pack の場所、出典。
    /// 値は天体ごとの pack を焼いたときの値と一致していなければならない(<see cref="SolarSurfaceStreaming"/> が pack の内容と照合する)。
    /// </summary>
    public sealed class SolarSurfaceDefinition{
        public SolarBody Body{get;set;}
        /// <summary>
        /// 高さと色の pack がそろい、受入を通っているか。false の天体は実行時に地表を持たない(降りられない)が、pack の焼成(Editor)からは引ける。
        /// 色の元データが決まっていない天体を、半端な状態で降りられるようにしないための印。
        /// </summary>
        public bool Ready{get;set;}=true;
        /// <summary>高さの基準半径(m)。pack の高さはこの球からの標高。</summary>
        public double ReferenceRadiusMeters{get;set;}
        /// <summary>標高の絶対値の上界(m)。地面が分からない所の安全側の半径と、メッシュ球の縮小に使う。</summary>
        public double HeightMaximumMeters{get;set;}
        public uint HeightLayer{get;set;}=1;
        public uint AlbedoLayer{get;set;}=2;
        /// <summary>pack の名前の書式({0} = 面の番号 0〜5)。</summary>
        public string HeightPackFormat{get;set;}
        public string AlbedoPackFormat{get;set;}
        /// <summary>高さの量子化の刻み(m)。int16 で ±32767·刻み を表せる範囲に標高が収まること。全 pack で共通。</summary>
        public float HeightStepMeters{get;set;}=0.5f;
        public int PackMaximumLevel{get;set;}
        public int AlbedoMaximumLevel{get;set;}
        /// <summary>色のタイル: Cell を表す画素(1 辺)、外周の余白、全体(4 の倍数)、GPU に置く slice の数。</summary>
        public int AlbedoSize{get;set;}=128;
        public int AlbedoBorder{get;set;}=2;
        public int AlbedoTileSize{get;set;}=132;
        public int TileCacheSlices{get;set;}=768;
        /// <summary>VG の Cell の階層の上限と目標の画素。</summary>
        public int MaximumLevel{get;set;}
        public float TargetPixels{get;set;}=4f;
        /// <summary>実データの帯域より細かい細部(増幅): 振幅(m)、Hurst 指数、種。遮断波長は焼いた階層の 2 quad。</summary>
        public double DetailAmplitudeMeters{get;set;}
        public double DetailHurst{get;set;}
        public uint DetailSeed{get;set;}
        /// <summary>砂の凸凹: 遮断波長(m)、振幅(m)、Hurst 指数、最も短い波長(m)、種。</summary>
        public double RegolithWavelengthMeters{get;set;}
        public double RegolithAmplitudeMeters{get;set;}
        public double RegolithHurst{get;set;}
        public double MinimumWavelengthMeters{get;set;}
        public uint RegolithSeed{get;set;}
        /// <summary>
        /// 地表に描く色(色の pack の画像)の平均反射率(線形)。地面の近くの露出に使う。月は、元の LROC の画像(Textures/Moon.jpg)の平均を測った値
        /// (線形の平均 0.51。実際の月の平均反射率 0.12 を 4 倍ほど明るく正規化した画像)。
        /// </summary>
        public double MeanAlbedo{get;set;}=0.3;
        /// <summary>地形を有効にする高度と、メッシュ球へ戻す高度(赤道半径に対する比。間はヒステリシス)。</summary>
        public double WarmAltitudeRadii{get;set;}=10;
        public double CoolAltitudeRadii{get;set;}=14;
        /// <summary>皆既食で大気の屈折光(赤銅色)を受けるか(月)。</summary>
        public bool ReceivesRefractedLight{get;set;}
        /// <summary>
        /// pack の場所。Editor・Windows はフォルダ(StreamingAssets/ で始まれば StreamingAssets 下)、Web は今のページからの相対 URL。
        /// URL のクエリ solar-surfaces=&lt;場所&gt;(全天体共通の親。その下の天体名のフォルダを読む)で上書きできる。
        /// </summary>
        public string EditorLocation{get;set;}
        public string PlayerLocation{get;set;}
        public string WebLocation{get;set;}
        public string Credits{get;set;}

        public int FaceCount=>6;
        public string HeightPackName(int face){CheckFace(face);return string.Format(System.Globalization.CultureInfo.InvariantCulture,this.HeightPackFormat,face);}
        public string AlbedoPackName(int face){CheckFace(face);return string.Format(System.Globalization.CultureInfo.InvariantCulture,this.AlbedoPackFormat,face);}
        /// <summary>階層 level の 1 quad の弧長(m)。</summary>
        public double QuadArcMeters(int level)=>Math.PI*0.5*this.ReferenceRadiusMeters*Math.Pow(2.0,-level)/64.0;
        private static void CheckFace(int face){if(face<0||face>=6){throw new ArgumentOutOfRangeException(nameof(face));}}
    }

    /// <summary>地表の定義の一覧。月・水星・火星(M2 で天体ごとに足す。高さは天体ごとの元データから焼いた pack、docs/Plans/SolarSystemSurfaceData.md)。</summary>
    public static class SolarSurfaceCatalog{
        private static readonly Dictionary<SolarBody,SolarSurfaceDefinition> s_Definitions=new Dictionary<SolarBody,SolarSurfaceDefinition>{
            [SolarBody.Moon]=new SolarSurfaceDefinition{
                Body=SolarBody.Moon,
                // LOLA の基準半径。高さは LRO LOLA LDEM_64(473.8 m/px)から焼いた階層 0〜6 の pack(Tools/PrepareSolarSurfaces.py と SolarSurfacePackBuilder、
                // Build/SolarSurfaces/Moon)。色は NASA SVS 4720 の LROC WAC カラー 16k(667 m/画素、階層 5 で 1 画素 = 1 Cell 画素)から焼いた階層 0〜5(それより深い Cell は階層 5 の色を引き継ぐ)。
                ReferenceRadiusMeters=1737400,HeightMaximumMeters=11000,
                HeightPackFormat="moon-height-f{0}.otp",AlbedoPackFormat="moon-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=5,
                MaximumLevel=26,TargetPixels=4f,
                DetailAmplitudeMeters=30,DetailHurst=0.87,DetailSeed=20261019u,
                RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026,RegolithSeed=71u,
                ReceivesRefractedLight=true,MeanAlbedo=0.5,
                EditorLocation="Build/SolarSurfaces/Moon",PlayerLocation="StreamingAssets/SolarSurfaces/Moon",WebLocation="../SolarSurfaces/Moon",
                Credits="Moon surface — height: NASA LRO LOLA; color: NASA LRO LROC (public domain).",
            },
            [SolarBody.Mercury]=new SolarSurfaceDefinition{
                Body=SolarBody.Mercury,
                // 高さ: USGS MESSENGER Global DEM 665 m v2(基準球 2439.4 km、標高 -5382〜+4497 m)から階層 6(1 quad 約 0.94 km)まで焼く。
                // 色: USGS MESSENGER MDIS 全球モザイク 250 m(単色 750 nm)を 468 m/画素(階層 6)に縮め、自然な灰褐色の係数をかけた(平均の反射率 0.112)。
                // 高さ 173 MB + 色 273 MB を焼き、Play 確認(12R〜地上 2 m と着陸)を通したので Ready。細部・砂は月と同じ手続き(種だけ変える)。
                Ready=true,
                ReferenceRadiusMeters=2439400,HeightMaximumMeters=6000,
                HeightPackFormat="mercury-height-f{0}.otp",AlbedoPackFormat="mercury-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=6,
                MaximumLevel=26,TargetPixels=4f,
                DetailAmplitudeMeters=30,DetailHurst=0.87,DetailSeed=20261024u,
                RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026,RegolithSeed=72u,
                ReceivesRefractedLight=false,MeanAlbedo=0.11,
                EditorLocation="Build/SolarSurfaces/Mercury",PlayerLocation="StreamingAssets/SolarSurfaces/Mercury",WebLocation="../SolarSurfaces/Mercury",
                Credits="Mercury surface — height: USGS MESSENGER Global DEM 665m v2 (NASA/JHUAPL/Carnegie/ASU, USGS Astrogeology).",
            },
            [SolarBody.Mars]=new SolarSurfaceDefinition{
                Body=SolarBody.Mars,
                // 高さ: MGS MOLA MEGDR の平均半径(64 ppd、926 m/画素)を基準球 3396 km からの高さにしたもの(扁平を含む。範囲 -23218〜+21341 m)から階層 6(1 quad 約 1.30 km)まで焼く。
                // 範囲が 0.5 m 刻みの int16(±16.4 km)を超えるので刻みは 1 m。色: USGS/NASA Ames の Viking MDIM 2.1 彩色モザイク 1 km(芸術的な彩色、平均の反射率 0.164)から階層 5(1 画素 約 1.30 km、元と等倍)まで。
                // 大気(霞・空の色)は M4。細部・砂は月と同じ手続き(種だけ変える)。
                Ready=true,
                ReferenceRadiusMeters=3396000,HeightMaximumMeters=24000,HeightStepMeters=1f,
                HeightPackFormat="mars-height-f{0}.otp",AlbedoPackFormat="mars-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=5,
                MaximumLevel=26,TargetPixels=4f,
                DetailAmplitudeMeters=30,DetailHurst=0.87,DetailSeed=20261025u,
                RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026,RegolithSeed=73u,
                ReceivesRefractedLight=false,MeanAlbedo=0.164,
                EditorLocation="Build/SolarSurfaces/Mars",PlayerLocation="StreamingAssets/SolarSurfaces/Mars",WebLocation="../SolarSurfaces/Mars",
                Credits="Mars surface — height: NASA MGS MOLA (PDS MEGDR); color: USGS/NASA Ames Viking MDIM 2.1 colorized mosaic (artistic colorization).",
            },
        };

        /// <summary>実行時に使える(pack がそろった)天体の定義。</summary>
        public static bool TryGet(SolarBody body,out SolarSurfaceDefinition definition)=>s_Definitions.TryGetValue(body,out definition)&&definition.Ready;
        /// <summary>pack がまだそろっていない天体も含めて引く(焼成用)。</summary>
        public static bool TryGetForBake(SolarBody body,out SolarSurfaceDefinition definition)=>s_Definitions.TryGetValue(body,out definition);
        public static IEnumerable<SolarSurfaceDefinition> All{get{foreach(SolarSurfaceDefinition definition in s_Definitions.Values){if(definition.Ready){yield return definition;}}}}
        public static IEnumerable<SolarSurfaceDefinition> Pending{get{foreach(SolarSurfaceDefinition definition in s_Definitions.Values){if(!definition.Ready){yield return definition;}}}}
    }
}
