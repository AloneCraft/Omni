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
        /// 地表供給元を通常使用できる定義か。false は焼成・専用検証には使えても通常実行では使わない。
        /// 推定地形の実測精度や実行時の配信成功を保証する値ではない。
        /// </summary>
        public bool Ready{get;set;}=true;
        /// <summary>packではなく既存ローカル格子/手続き高さと全球色画像を使う地形。</summary>
        public bool LocalTerrain{get;set;}
        /// <summary>高さの基準半径(m)。pack の高さはこの球からの標高。</summary>
        public double ReferenceRadiusMeters{get;set;}
        /// <summary>標高の絶対値の上界(m)。地面が分からない所の安全側の半径と、メッシュ球の縮小に使う。</summary>
        public double HeightMaximumMeters{get;set;}
        public uint HeightLayer{get;set;}=1;
        public uint AlbedoLayer{get;set;}=2;
        /// <summary>pack の名前の書式({0} = 面の番号 0〜5)。</summary>
        public string HeightPackFormat{get;set;}
        public string AlbedoPackFormat{get;set;}
        /// <summary>色の元データの ID。古い別の元画像で焼いた pack を定義どおりの色として扱わないため、焼成と受入で照合する。</summary>
        public string AlbedoSourceId{get;set;}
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
        /// <summary>元データの赤道上の1画素の長さ(m)。焼成タイルや常駐祖先の分解能とは独立。0は未知。</summary>
        public double SourceAlbedoMeters{get;set;}
        public double SourceHeightMeters{get;set;}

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
        /// <summary>
        /// 着陸地点の候補: 緯度, 経度, 緯度, 経度, …(度、天体固定座標、東経が正)。色の元画像で足元も周りも反射率が全球平均に近い所だけを選んだもの
        /// (<see cref="SolarSurfaceLandingSites"/>、Tools/GenerateSolarSurfaceLandingSites.py)。null なら従来の理想の地点。
        /// </summary>
        public double[] LandingSites{get;set;}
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
            
            [SolarBody.Earth]=new SolarSurfaceDefinition{
                Body=SolarBody.Earth,LocalTerrain=true,ReferenceRadiusMeters=6371000,HeightMaximumMeters=20000,
                MaximumLevel=26,TargetPixels=4f,MeanAlbedo=0.3,
                // 既存GEBCO08で正の陸標高を確認した候補。昼側・斜光の候補を選ぶ。
                LandingSites=new double[]{36,138,-4,138,-6,145,-20,-68,30,90,46,10,-3,37,45,100,40,-105,-15,-47,-25,135},
                Credits="Earth: existing GEBCO08 2880x1440 land elevation; sea level clamped to 0. NASA global colour. Fine geometry is limited by the source grid.",
            },
            [SolarBody.Venus]=new SolarSurfaceDefinition{
                Body=SolarBody.Venus,LocalTerrain=true,ReferenceRadiusMeters=6051800,HeightMaximumMeters=12000,
                MaximumLevel=26,TargetPixels=4f,MeanAlbedo=0.3,
                Credits="Venus: existing Magellan-derived global reflectivity colour; near-ground relief is procedural, not measured topography. Atmosphere is omitted in this surface visualisation.",
            },
            [SolarBody.Moon]=new SolarSurfaceDefinition{
                Body=SolarBody.Moon,
                AlbedoSourceId="moon-lroc-svs4720-16k",
                // LOLA の基準半径。高さは LRO LOLA LDEM_64(473.8 m/px)から焼いた階層 0〜6 の pack(Tools/PrepareSolarSurfaces.py と SolarSurfacePackBuilder、
                // Build/SolarSurfaces/Moon)。色は NASA SVS 4720 の LROC WAC カラー 16k(667 m/画素、階層 5 で 1 画素 = 1 Cell 画素)から焼いた階層 0〜5(それより深い Cell は階層 5 の色を引き継ぐ)。
                ReferenceRadiusMeters=1737400,HeightMaximumMeters=11000,
                HeightPackFormat="moon-height-f{0}.otp",AlbedoPackFormat="moon-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=5,
                MaximumLevel=26,TargetPixels=4f,
                // 細部・砂の値とシードは、月を描く全てのデモで共通の正本から読む(同じ天体は同じ値)。最短の波長はこのデモの品質の値。
                DetailAmplitudeMeters=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailAmplitudeMeters,
                DetailHurst=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailHurst,
                DetailSeed=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailSeed,
                RegolithWavelengthMeters=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithWavelengthMeters,
                RegolithAmplitudeMeters=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithAmplitudeMeters,
                RegolithHurst=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithHurst,
                RegolithSeed=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithSeed,
                MinimumWavelengthMeters=0.0026,
                ReceivesRefractedLight=true,MeanAlbedo=0.5,LandingSites=SolarSurfaceLandingSites.Moon,
                EditorLocation="Build/SolarSurfaces/Moon",PlayerLocation="StreamingAssets/SolarSurfaces/Moon",WebLocation="../SolarSurfaces/Moon",
                Credits="Moon surface — height: NASA LRO LOLA; color: NASA LRO LROC (public domain).",
            },
            [SolarBody.Mercury]=new SolarSurfaceDefinition{
                Body=SolarBody.Mercury,
                AlbedoSourceId="mercury-usgs-messenger-colour665",
                // 高さ: USGS MESSENGER Global DEM 665 m v2(基準球 2439.4 km、標高 -5382〜+4497 m)から階層 6(1 quad 約 0.94 km)まで焼く。
                // 色: 陰影の少ない反射率 — USGS MESSENGER MDIS 全球カラーモザイク v3 の 750 nm(各地点で最も低い入射角の画像を測光補正、665 m)を平均 0.12 の線形に合わせて
                // 自然な灰褐色の係数をかけた(輝度の平均 0.113)。斜光の形態用モザイクや LOI(入射角 約 45°)より影が少ない。地形の陰影は VG の地形と照明が描く(色に影があると二重になり、影の画素に降りると真っ暗になる)。
                // 細部・砂は月と同じ手続き(種だけ変える)。
                Ready=true,
                ReferenceRadiusMeters=2439400,HeightMaximumMeters=6000,
                HeightPackFormat="mercury-height-f{0}.otp",AlbedoPackFormat="mercury-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=6,
                MaximumLevel=26,TargetPixels=4f,
                DetailAmplitudeMeters=30,DetailHurst=0.87,DetailSeed=20261024u,
                RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026,RegolithSeed=72u,
                ReceivesRefractedLight=false,MeanAlbedo=0.113,LandingSites=SolarSurfaceLandingSites.Mercury,
                EditorLocation="Build/SolarSurfaces/Mercury",PlayerLocation="StreamingAssets/SolarSurfaces/Mercury",WebLocation="../SolarSurfaces/Mercury",
                Credits="Mercury surface — height: USGS MESSENGER Global DEM 665m v2; color: MESSENGER MDIS global colour mosaic v3, 750 nm (NASA/JHUAPL/Carnegie, USGS Astrogeology).",
            },
            [SolarBody.Mars]=new SolarSurfaceDefinition{
                Body=SolarBody.Mars,
                AlbedoSourceId="mars-esa-omega-albedo-r1080",
                // 高さ: MGS MOLA MEGDR の平均半径(64 ppd、926 m/画素)を基準球 3396 km からの高さにしたもの(扁平を含む。範囲 -23218〜+21341 m)から階層 6(1 quad 約 1.30 km)まで焼く。
                // 範囲が 0.5 m 刻みの int16(±16.4 km)を超えるので刻みは 1 m。色: 陰影の無い反射率 — ESA Mars Express OMEGA の 1.08 µm 反射率(1.48 km、CC BY-NC 3.0 IGO =
                // 非営利のデモとして使う)から縦縞を除き、可視の平均 0.16 に合わせ、色相は反射率から決めたもの
                // (暗い地域は灰褐色、明るい地域は赤褐色、高緯度の明るい所は極冠の白。Viking 彩色は暗い地域を青灰色に塗っているので使わない)。階層 5(1 画素 約 1.30 km)まで。
                // 大気(霞・空の色)は M4。細部・砂は月と同じ手続き(種だけ変える)。
                Ready=true,
                ReferenceRadiusMeters=3396000,HeightMaximumMeters=24000,HeightStepMeters=1f,
                HeightPackFormat="mars-height-f{0}.otp",AlbedoPackFormat="mars-albedo-f{0}.otp",
                PackMaximumLevel=6,AlbedoMaximumLevel=5,
                MaximumLevel=26,TargetPixels=4f,
                DetailAmplitudeMeters=30,DetailHurst=0.87,DetailSeed=20261025u,
                RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026,RegolithSeed=73u,
                ReceivesRefractedLight=false,MeanAlbedo=0.16,LandingSites=SolarSurfaceLandingSites.Mars,
                EditorLocation="Build/SolarSurfaces/Mars",PlayerLocation="StreamingAssets/SolarSurfaces/Mars",WebLocation="../SolarSurfaces/Mars",
                Credits="Mars surface — height: NASA MGS MOLA (PDS MEGDR); albedo: ESA/Mars Express/OMEGA (PI J.-P. Bibring), ESA PSA, Ody et al. 2012 (CC BY-NC 3.0 IGO).",
            },
        };

        private static void ConfigureSourceResolution(SolarSurfaceDefinition d){
            switch(d.Body){
                case SolarBody.Mars:d.SourceAlbedoMeters=1480;d.SourceHeightMeters=926;return;
                case SolarBody.Mercury:d.SourceAlbedoMeters=665;d.SourceHeightMeters=665;return;
                case SolarBody.Moon:d.SourceAlbedoMeters=667;d.SourceHeightMeters=473.8;return;
                case SolarBody.Earth:d.SourceAlbedoMeters=2*Math.PI*d.ReferenceRadiusMeters/8192;d.SourceHeightMeters=2*Math.PI*d.ReferenceRadiusMeters/2880;return;
            }
            int width=d.Body switch{SolarBody.Ariel=>2048,SolarBody.Ceres=>7383,SolarBody.Iapetus=>5760,SolarBody.Miranda=>1024,SolarBody.Oberon=>2048,SolarBody.Titania=>2048,SolarBody.Umbriel=>1024,_=>8192};
            d.SourceAlbedoMeters=2*Math.PI*d.ReferenceRadiusMeters/width;
            // 画像から推定した高さに、独立した実測DEMの精度を与えない。
            d.SourceHeightMeters=d.LocalTerrain?0:d.SourceAlbedoMeters;
        }
        static SolarSurfaceCatalog()
        {
            foreach (SolarSurfaceDefinition definition in SolarEstimatedSurfaceDefinitions.CreateAll())
            {
                if (definition.Ready) throw new InvalidOperationException("Estimated surface candidates must remain pending.");
                if (s_Definitions.ContainsKey(definition.Body)) throw new InvalidOperationException("Duplicate Solar surface definition.");
                definition.Ready=true; // 検証済みの提供元を公開。推定地形の精度保証ではない。
                s_Definitions.Add(definition.Body, definition);
            }
            foreach (SolarSurfaceDefinition definition in SolarProceduralSurfaceDefinitions.CreateAll())
            {
                if (definition.Ready || !definition.LocalTerrain) throw new InvalidOperationException("Procedural candidates must remain pending and local.");
                if (s_Definitions.ContainsKey(definition.Body)) throw new InvalidOperationException("Duplicate Solar surface definition.");
                definition.Ready=true; // 検証済みの提供元を公開。推定地形の精度保証ではない。
                s_Definitions.Add(definition.Body, definition);
            }
            foreach(var definition in s_Definitions.Values)ConfigureSourceResolution(definition);
        }

        /// <summary>実行時に使える(pack がそろった)天体の定義。</summary>
        public static bool TryGet(SolarBody body,out SolarSurfaceDefinition definition)=>s_Definitions.TryGetValue(body,out definition)&&definition.Ready;
        /// <summary>pack がまだそろっていない天体も含めて引く(焼成用)。</summary>
        public static bool TryGetForBake(SolarBody body,out SolarSurfaceDefinition definition)=>s_Definitions.TryGetValue(body,out definition);
        public static IEnumerable<SolarSurfaceDefinition> All{get{foreach(SolarSurfaceDefinition definition in s_Definitions.Values){if(definition.Ready){yield return definition;}}}}
        public static IEnumerable<SolarSurfaceDefinition> Pending{get{foreach(SolarSurfaceDefinition definition in s_Definitions.Values){if(!definition.Ready){yield return definition;}}}}
    }
}
