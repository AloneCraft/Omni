using System;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>描画方式（シェーダー）。Micro は陽子から砂粒・ゴルフボールまでの CosmicMicroLit、Marks は電子・クォークの点と殻・グルーオンの線（CosmicMicroMarks）。</summary>
    public enum CosmicShaderKind{Planet,GasGiant,Star,BlackHole,Volume,Micro,Marks}

    /// <summary>物体のメッシュ。Sphere は単位直径の球（全天体で共通）、GolfBall はディンプルを実際に凹ませた球、AtomMarks は鉄原子の印（殻を回る電子の点、殻の線、原子核の点）、
    /// Hemoglobin は 4 本の鎖（凹凸のある球）とヘム（平たい円盤と鉄）、RedBloodCell は両面がくぼんだ円盤、Grain は角を丸めた多面体の砂粒、
    /// Nucleon は核子の球、Nucleus は鉄 56 の原子核の模型、ProtonMarks は陽子の中のクォークの点とグルーオンの線（<see cref="CosmicScaleMeshBuilder"/>）。</summary>
    public enum CosmicMeshKind{Sphere,GolfBall,AtomMarks,Hemoglobin,RedBloodCell,Grain,Nucleon,Nucleus,ProtonMarks,NeutronStarFieldLines}

    /// <summary>1段分の見た目の設定（材質の定数）。物理データ（寸法・位置）は CosmicCatalog、見た目はここ、と分けます。</summary>
    public sealed class CosmicLook{
        public CosmicShaderKind Shader;
        /// <summary>_CosmicBody.y（種類・形の番号）と _CosmicBody.z（シード）。</summary>
        public float Kind,Seed;
        public Vector4 P0,P1,P2,P3;
        /// <summary>恒星のコロナ・外層大気の殻（恒星の半径の倍数、0 なら無し）と、その材質の定数。</summary>
        public float CoronaRatio;
        public Vector4 CoronaP0,CoronaP1;
        /// <summary>コロナの殻のプロミネンス（x = 数、y = ループの半径 ÷ 恒星の半径、z = 明るさ、w = 寿命（秒））。0 なら無し。</summary>
        public Vector4 CoronaP2;
        /// <summary>コロナの材質の _CosmicP3（作風、縁のすぐ外の光の強さ、その減衰の長さ、炎の強さ）。0 は従来。</summary>
        public Vector4 CoronaP3;
        /// <summary>コロナの殻の描画順。</summary>
        public int CoronaRenderQueue;
        /// <summary>本体の半透明の描画順（入れ子は外側ほど小さい値）。0 ならシェーダーの既定（不透明の天体は必ず 0）。</summary>
        public int RenderQueue;
        /// <summary>ブラックホールのジェットの長さ（Rs、片側。0 なら無し）。ジェットは境界の球の外まで伸びるので、ブラックホールと同じ位置・向きの
        /// 別の Logical Transform（半径 = この長さの球）に CosmicBlackHole の mode 2 で描きます。</summary>
        public float JetLengthRs;
        public Vector4 JetP0,JetP1,JetP2,JetP3;
        /// <summary>ジェットの描画順（全ブラックホールの後、体積の前。ブラックホールの空の置き換えで消されないため）。</summary>
        public int JetRenderQueue;
        /// <summary>月・地球の画像を使うか。</summary>
        public bool UsesEarthMaps,UsesMoonMap;
        /// <summary>球のメッシュの代わりに、VG（Virtual Geometry）の地形（CosmicMoonTerrain。LOLA の実データと砂の凸凹）で描く（近くで float の桁が落ちないように。月）。</summary>
        public bool VgTerrain;
        /// <summary>この段を描くメッシュ。</summary>
        public CosmicMeshKind Mesh;
        /// <summary>
        /// 天体に重ねる「印」（CosmicMicroMarks。陽子のクォークとグルーオン）のメッシュ。天体と同じ位置・向き・大きさの別の Logical Transform に描きます。
        /// MarksP1 は印の表示（物体の見かけの半径、画素）、MarksOnTop は玉の上に重ねる（ZTest Always。玉の中が透けて見える）。
        /// </summary>
        public bool HasMarks,MarksOnTop;
        public CosmicMeshKind MarksMesh;
        /// <summary>
        /// 印の材質の _CosmicP0（中性子星の磁力線: x = 星の半径 1 あたりの物体の座標、y = 自転の表示上の周期 秒、z = 磁軸の傾き rad、w = 見かけの半径 ÷ 半径）。
        /// 磁力線では MarksP1.zw も使います（降着円盤の内縁・外縁、星の半径の単位。円盤の向こう側の線を隠す）。
        /// </summary>
        public Vector4 MarksP0;
        public Vector4 MarksP1;
    }

    /// <summary>
    /// 各段の見た目。恒星は「温度・活動度・セルの大きさ・シード」の同じ仕組みから作り、太陽を拡大しただけには見せません
    /// （大きい恒星ほどセルが大きく少なく、明暗が強く、変化がゆっくり）。色は温度から黒体の色を C# で求めて材質へ入れます。
    /// </summary>
    public static class CosmicScaleLooks{
        /// <summary>ブラックホールの境界の球（レンズを効かせる範囲）の、見た目の広がり（Extent Rs。円盤のあるものは円盤の外縁）に対する倍率。
        /// 3 倍（30 Rs）では主役の位置のカメラが隣のブラックホールの球に入り、その星空が主役の像を上書きしたため 1.5 倍。</summary>
        public const float BlackHoleLensScale=(float)CosmicLayout.BlackHoleLensScale;
        /// <summary>厳密に曲げる範囲（Rs）。その外は境界の球まで曲がりを滑らかに弱めます。</summary>
        public const float BlackHoleExactLensRadius=6;
        /// <summary>
        /// CosmicScale の梯子（CosmicScale.unity）の見た目。<see cref="For"/> と同じで、並びのクエーサー型だけレンズを広げます
        /// （境界の球 = 見た目の広がり × <see cref="CosmicLayout.WideLensScale"/>、厳密に曲げる範囲 = × <see cref="CosmicLayout.WideLensCoreScale"/>）。
        /// _CosmicP3（mode 0 では未使用）: x = 広げたレンズの印、y = 描画の順位（<see cref="CosmicLayout.LensDrawRank"/>）、
        /// z = 俯瞰で殻を縮める比（従来の 1.5 倍の球へ。主カメラを包む大きな殻が俯瞰でドームにならないように）。
        /// CosmicEvents は <see cref="For"/> を使うので変わりません。
        /// </summary>
        public static CosmicLook ForLadder(CosmicEntry entry){
            CosmicLook look=For(entry);
            if(CosmicLayout.HasWideLens(entry)){
                look.P0.x=(float)(entry.Extent*CosmicLayout.WideLensScale);
                look.P2.w=(float)(entry.Extent*CosmicLayout.WideLensCoreScale);
                look.P3=new Vector4(1,CosmicLayout.LensDrawRank(entry),(float)(CosmicLayout.BlackHoleLensScale/CosmicLayout.WideLensScale),0);
            }
            return look;
        }

        public static CosmicLook For(CosmicEntry entry){
            switch(entry.Id){
                // 陽子から砂粒まで（CosmicMicroLit）。Kind 0 = ゴルフボール、1 = 砂粒、3 = ヘモグロビン（4 本の鎖とヘム）、4 = 赤血球。
                // 原子核と分子は図解のマットな陰影（P2.x = 1）。P1.x = 環境の下地。ゴルフボールのディンプルはメッシュの凹み（回転はしない）。
                // 陽子（核子の球）と鉄 56 の原子核（陽子の段の 1 個を除く 55 個の核子の玉）。Kind 5 陽子、6 原子核（UV の x: 0 陽子、1 中性子）。
                // 陽子の中のクォークとグルーオンの印は、陽子が見かけの半径 25〜60 画素より大きく写るときに玉の上へ重ねます（玉はガラスのような陰影に移る）。
                case "Proton":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=5,Seed=19,Mesh=CosmicMeshKind.Nucleon,P1=new Vector4(0.35f,0,0,0),P2=new Vector4(1,0,0,0),
                    HasMarks=true,MarksMesh=CosmicMeshKind.ProtonMarks,MarksP1=new Vector4(25,60,0,0),MarksOnTop=true};
                case "FeNucleus":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=6,Seed=23,Mesh=CosmicMeshKind.Nucleus,P1=new Vector4(0.35f,0,0,0),P2=new Vector4(1,0,0,0)};
                // 鉄原子は「印」だけで描きます: 殻の球面を回る電子の点、殻の細い線、原子核が画素より小さいときの中心の点（2026-10-05 のユーザーの判断）。
                // 原子が見かけの半径 8〜20 画素より小さい段では印を出しません。
                case "FeAtom":return new CosmicLook{Shader=CosmicShaderKind.Marks,Kind=2,Seed=11,Mesh=CosmicMeshKind.AtomMarks,P1=new Vector4(8,20,0,0)};
                case "Hemoglobin":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=3,Seed=13,Mesh=CosmicMeshKind.Hemoglobin,P1=new Vector4(0.35f,0,0,0),P2=new Vector4(1,0,0,0)};
                case "RedBloodCell":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=4,Seed=17,Mesh=CosmicMeshKind.RedBloodCell,P1=new Vector4(0.2f,0,0,0)};
                case "SandGrain":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=1,Seed=3,Mesh=CosmicMeshKind.Grain};
                // ゴルフボールはディンプルの形ごと回します（P3.x = 角速度 0.6 rad/s、約 10 秒で 1 回転。2026-10-06 のユーザーの指示）。
                case "GolfBall":return new CosmicLook{Shader=CosmicShaderKind.Micro,Kind=0,Seed=1,Mesh=CosmicMeshKind.GolfBall,P3=new Vector4(0.6f,0,0,0)};
                // サッカーボール（CosmicPlanetLit の種類 2、計算の模様）。P0 = 回転の角速度（rad/s、比が無理数に近い3つ）と半径（m）、
                // P1 = 月の向き（並びの +X）と月の面の明るさ（月面の表示上のアルベド 0.3 × 月面の拡散の係数 1.35）。
                case "SoccerBall":return new CosmicLook{Shader=CosmicShaderKind.Planet,Kind=2,Seed=5,P0=new Vector4(0.41f,0.67f,0.29f,(float)entry.RadiusMeters),P1=new Vector4(1,0,0,0.4f)};
                case "Moon":return new CosmicLook{Shader=CosmicShaderKind.Planet,Kind=0,P0=new Vector4(0,0,0,0),UsesMoonMap=true,VgTerrain=true};
                case "Earth":return new CosmicLook{Shader=CosmicShaderKind.Planet,Kind=1,P0=new Vector4(240,0.6f,0.85f,1.5f),UsesEarthMaps=true};
                case "Neptune":return new CosmicLook{Shader=CosmicShaderKind.GasGiant,Kind=1,Seed=3,P0=new Vector4(150,0.55f,30,22)};
                case "Jupiter":return new CosmicLook{Shader=CosmicShaderKind.GasGiant,Kind=0,Seed=7,P0=new Vector4(120,0.45f,30,18)};
                // 土星: 淡い黄土色の帯（style 2）。環は別の物体（CosmicScaleSceneBuilder の Ring、CosmicSaturnRing.shader）。
                case "Saturn":return new CosmicLook{Shader=CosmicShaderKind.GasGiant,Kind=2,Seed=5,P0=new Vector4(130,0.35f,30,20)};
                // 太陽の実際の色はほぼ白ですが、写真で見慣れた印象に合わせ、表示上の色温度を 4300 K にしています（演出）。
                // 太陽: 黒体の色の代わりに鮮やかな橙を基調にし、明るい所ほど黄白色へ（色の幅 1）。円板の活動領域、ループの束のフレア、
                // 縁のプロミネンス（5 本、寿命 50 秒、噴出して消える）を動かします。表示の演出で、特定の観測画像の再現ではありません。
                // 作風（2026-10-06 のユーザーの判断、CosmicEntry.StarStyle）: 太陽・アルデバラン・デネブ（青白）は縁が強く光る球、ベテルギウスと
                // Stephenson 2-18 は金属箔のようなしわ・炎の表面、ポルックスは極端紫外線で見た姿のイメージ。Styled の引数は、縁の輝き、模様の動きの速さ
                // （時間の倍率に掛ける。大きな星ほど時間の倍率が小さく、段の 6 秒で模様が止まって見えたため）、コロナの縁のすぐ外の光の強さと減衰、炎の強さ。
                case "Sun":return Styled(entry,Star(4300,1.6f,700,0.9f,0.3f,0.45f,80,1.0f,0.3f,300,1.8f,0.14f,0.9f,new Vector3(1.0f,0.5f,0.18f),1.2f,11,
                    new Vector3(1.0f,0.5f,0.12f),1.0f,new Vector4(5,0.22f,1.0f,50)),0.5f,1.5f,0.45f,0.04f,0);
                case "Pollux":return Styled(entry,Star(4586,1.6f,180,0.5f,0.7f,0.3f,30,0.6f,0.2f,500,1.6f,0.12f,0.6f,new Vector3(1.0f,0.7f,0.35f),0.4f,23,
                    null,0,new Vector4(6,0.22f,0.9f,16)),0.6f,2.0f,0.5f,0.05f,0);
                case "Aldebaran":return Styled(entry,Star(3910,2.2f,80,0.85f,0.5f,0.25f,18,0.45f,0.15f,700,1.7f,0.15f,0.6f,new Vector3(1.0f,0.55f,0.28f),0.6f,31,
                    new Vector3(1.0f,0.52f,0.22f),0.7f),0.9f,2.5f,0.7f,0.05f,0);
                case "Deneb":return Styled(entry,Star(8525,2.0f,120,0.7f,0.3f,0.2f,25,0.5f,0.1f,600,1.9f,0.2f,0.5f,new Vector3(0.7f,0.82f,1.0f),0.6f,41,
                    new Vector3(0.72f,0.84f,1.0f),0.3f),1.0f,2.0f,0.8f,0.05f,0);
                case "Betelgeuse":return Styled(entry,Star(3600,2.3f,9,0.9f,0.85f,0.5f,4,0.25f,0.1f,1200,2.3f,0.28f,1.0f,new Vector3(1.0f,0.42f,0.22f),0.6f,53),
                    1.0f,4.0f,1.0f,0.05f,3.0f);
                case "Stephenson2-18":return Styled(entry,Star(3200,2.3f,7,0.9f,0.9f,0.4f,3,0.2f,0.1f,1500,2.4f,0.32f,1.0f,new Vector3(1.0f,0.36f,0.18f),0.65f,61),
                    1.1f,4.5f,1.1f,0.05f,3.5f);
                // 最後の引数は描画順（大きいブラックホールから先に描き、小さいもののレンズの星空が大きいものの像の上に来るようにします）。
                // ほかの半透明物（体積 2960〜2990、コロナ 3000）より前に描きます。レンズは空の画素を曲げた星空で置き換えるので、
                // 後に描くと、先に描いたコロナや星雲の光まで消していました（カメラが大きいブラックホールのレンズの球の内側にいる区間）。
                case "SgrA":return Hole(entry,1,3,8,5200,1.8f,0,6,3.2f,1.3f,1,71,2954);
                // 中性子星（mode 3）: ブラックホールの後（一番小さいレンズ）に描きます。表面の温度は表示の色（約 100 万 K で青白）、
                // 自転の周期は表示用に 6 秒（実際は 2.89 ms）。
                // 磁力線（印）は星の見かけの半径が十分大きいときだけ（物体の球の見かけの半径、画素）。PSR J0740+6620 は電波パルサーのビームと閃光
                // （梯子の外のデータ。CosmicEvents の中性子星がこの見た目を使う）。
                case "PSRJ0740":return NeutronStar(entry,1.0e6f,5f,0.32f,6f,5f,0,0,PulsarBeamLengthRadii,97,2955,CosmicMeshKind.NeutronStarFieldLines,new Vector4(12,40,0,0));
                // ジェットは円盤をほぼ真横から見るはくちょう座A と OJ 287 だけ。M87* は自転軸がほぼカメラを向き（傾き 73°）、
                // 近づく側のジェットが EHT 型のリングの前を覆うので付けません。ジェットはレンズの境界の球（円盤の外縁の 1.5 倍）より長くします。
                // クエーサー型の 3 つは外縁が影の約 20 倍の巨大な円盤（CosmicCatalog.QuasarDiskOuterRs）。温度は中心が白く輝き外ほど赤くなるよう、
                // 円盤の最高温度を高くしています（表示の色温度は COSMIC_DISK_COLOR_TEMPERATURE_SCALE 倍で中心が約 24,000 K、
                // 半径の温度の COSMIC_DISK_COLOR_RADIAL_POWER 乗で外縁は約 1/18 の赤）。外縁まで光るので、明るさは以前（0.9〜1.1）より下げています。
                case "CygnusA":return Hole(entry,0,3,(float)entry.DiskOuterRadii,46000,0.35f,1.0f,5,0,0,0,73,2953,160);
                case "M87":return Hole(entry,1,3,8,4800,2.0f,0,7,3.0f,1.0f,1,79,2952);
                case "OJ287":return Hole(entry,0,3,(float)entry.DiskOuterRadii,48000,0.35f,0.7f,5,0,0,0,83,2951,130);
                case "TON618":return Hole(entry,0,3,(float)entry.DiskOuterRadii,50000,0.4f,0,4,0,0,0,89,2950);
                case "CatsEye":return Volume(1,new Vector3(0.25f,0.9f,0.6f),1.0f,new Vector3(1.0f,0.35f,0.3f),3.0f,new Vector4(0,0,0,1),new Vector4(0,0,0,1),101,2990);
                case "Ring":return Volume(0,new Vector3(1.0f,0.3f,0.25f),1.0f,new Vector3(0.3f,0.85f,1.0f),2.5f,new Vector4(0.6f,0.18f,0.25f,1),new Vector4(0,0,0,1),103,2990);
                case "Helix":return Volume(0,new Vector3(1.0f,0.35f,0.25f),1.0f,new Vector3(0.35f,0.8f,1.0f),2.0f,new Vector4(0.55f,0.25f,0.35f,1),new Vector4(1,0,0,1),107,2990);
                case "Crab":return Volume(2,new Vector3(1.0f,0.45f,0.25f),1.0f,new Vector3(0.45f,0.6f,1.0f),3.0f,new Vector4(0,0,0,1),new Vector4(0,0,0,1),109,2990);
                case "Orion":return Volume(3,new Vector3(1.0f,0.35f,0.45f),1.0f,new Vector3(0.4f,0.9f,0.85f),2.5f,new Vector4(0.2f,6,0,1),new Vector4(0,0,0,1),113,2990);
                case "Eagle":return Volume(3,new Vector3(0.95f,0.5f,0.35f),1.0f,new Vector3(0.35f,0.85f,0.7f),2.5f,new Vector4(0.8f,9,0,1),new Vector4(0,0,0,1),127,2990);
                case "OmegaCen":return Volume(4,new Vector3(1.0f,0.92f,0.8f),1.5f,new Vector3(1,1,1),1,new Vector4(0.18f,0,0,1),new Vector4(0,0,0,1),131,2990);
                case "Tarantula":return Volume(3,new Vector3(1.0f,0.4f,0.55f),1.0f,new Vector3(0.5f,0.85f,1.0f),2.5f,new Vector4(0.3f,5,0,1),new Vector4(0,0,0,1),137,2990);
                case "Barnard":return Volume(5,new Vector3(0.55f,0.7f,1.0f),2.0f,new Vector3(1.0f,0.85f,0.65f),2.5f,new Vector4(2,0.5f,0.2f,1),new Vector4(0.85f,0.06f,0.1f,0.75f),139,2985);
                case "LMC":return Volume(5,new Vector3(0.55f,0.7f,1.0f),2.0f,new Vector3(1.0f,0.85f,0.65f),2.5f,new Vector4(1,0.4f,1.0f,1),new Vector4(0.6f,0.05f,0.1f,0.75f),149,2985);
                case CosmicCatalog.AnchorId:return Volume(5,new Vector3(0.55f,0.72f,1.0f),2.2f,new Vector3(1.0f,0.86f,0.66f),2.5f,new Vector4(2,0.24f,0.8f,1),new Vector4(0.05f,0.025f,0.5f,0.9f),151,2985);
                case "Malin1":return Volume(5,new Vector3(0.6f,0.72f,1.0f),1.6f,new Vector3(1.0f,0.85f,0.65f),2.0f,new Vector4(2,0.35f,0,1),new Vector4(0.3f,0.02f,1.5f,0.9f),157,2985);
                case "IC1101":return Volume(6,new Vector3(1.0f,0.88f,0.7f),1.0f,new Vector3(1.0f,0.75f,0.55f),2.0f,new Vector4(0,0,0,1),new Vector4(0,0,0,1),163,2985);
                case "Alcyoneus":return Volume(7,new Vector3(0.85f,0.3f,0.9f),1.0f,new Vector3(0.3f,0.6f,1.0f),2.0f,new Vector4(0,0,0,1),new Vector4(0,0,0,1),167,2985);
                case "LocalSupercluster":return Volume(8,new Vector3(0.5f,0.6f,1.0f),1.0f,new Vector3(1.0f,0.85f,0.6f),2.0f,new Vector4(3.5f,0,0,1),new Vector4(0,0,0,1),173,2975);
                case "Laniakea":return Volume(8,new Vector3(0.5f,0.65f,1.0f),1.0f,new Vector3(1.0f,0.85f,0.6f),2.0f,new Vector4(4,0,1,1),new Vector4(0,0,0,1),179,2970);
                case "SloanWall":return Volume(8,new Vector3(0.55f,0.65f,1.0f),1.0f,new Vector3(1.0f,0.85f,0.6f),2.0f,new Vector4(5,1,0,1),new Vector4(0,0,0,1),181,2966);
                case "HerculesWall":return Volume(8,new Vector3(0.6f,0.6f,1.0f),1.0f,new Vector3(1.0f,0.8f,0.6f),2.0f,new Vector4(5,1,0,1),new Vector4(0,0,0,1),191,2965);
                // 観測可能な宇宙の網の色は、宇宙の大規模構造のシミュレーションの図でよく使われる配色（紫の空洞、マゼンタの網、橙から白の結節点）に寄せます。
                case "ObservableUniverse":return Volume(9,new Vector3(0.62f,0.28f,0.85f),1.0f,new Vector3(1.0f,0.6f,0.3f),1.6f,new Vector4(8,0,0,1),new Vector4(0,0,0,2f),193,2960);
                default:throw new ArgumentException("見た目の設定がありません: "+entry.Id);
            }
        }

        public static CosmicShaderKind ShaderOf(CosmicEntry entry)=>For(entry).Shader;

        /// <summary>
        /// 恒星の見た目に作風（<see cref="CosmicEntry.StarStyle"/>）を付けます。表面の P3 = (色の幅, 作風, 縁の輝き, 模様の動きの速さ)、
        /// コロナの P3 = (作風, 縁のすぐ外の光の強さ, その減衰の長さ（恒星の半径の倍数）, 炎の強さ)。
        /// </summary>
        public static CosmicLook Styled(CosmicEntry entry,CosmicLook look,float rimGlow,float flowSpeed,float coronaRim,float coronaRimFalloff,float flames){
            float style=(int)entry.StarStyle;
            look.P3=new Vector4(look.P3.x,style,rimGlow,flowSpeed);
            look.CoronaP3=new Vector4(style,coronaRim,coronaRimFalloff,flames);
            // コロナ（筋・炎・プロミネンス）の時間にも模様の動きの速さを掛けます（表面だけ速くすると、プロミネンスがほとんど動かなかった）。
            look.CoronaP1.w*=Mathf.Max(flowSpeed,1f);
            return look;
        }

        /// <summary>恒星（StarSurface ＋ StarCorona）。温度から色、セルの数・コントラスト・周縁減光・活動度・時間の倍率で個性を作ります。</summary>
        public static CosmicLook Star(float kelvin,float brightness,float granules,float contrast,float limb,float activity,float network,float timeScale,float differential,float rotationPeriod,
            float coronaRatio,float coronaFalloff,float streak,Vector3 coronaColor,float coronaStrength,float seed,
            Vector3? displayColor=null,float colorRange=0,Vector4 prominences=default){
            // 色は最大の成分で正規化します（輝度で正規化すると低温の星の赤が 1 を大きく超え、ACES で白っぽく褪せるため）。
            Vector3 color=displayColor??Blackbody(kelvin);color/=Mathf.Max(color.x,Mathf.Max(color.y,color.z));
            return new CosmicLook{
                Shader=CosmicShaderKind.Star,Seed=seed,
                P0=new Vector4(color.x,color.y,color.z,brightness),
                P1=new Vector4(granules,contrast,limb,activity),
                P2=new Vector4(network,timeScale,differential,rotationPeriod),
                P3=new Vector4(colorRange,0,0,0),
                CoronaRatio=coronaRatio,
                CoronaP0=new Vector4(coronaColor.x,coronaColor.y,coronaColor.z,coronaStrength),
                CoronaP1=new Vector4(1f/coronaRatio,coronaFalloff,streak,timeScale),
                CoronaP2=prominences,
                // 本体（不透明）はシェーダーの既定の順。3000 を本体にも入れると深度の前処理から外れて描かれなくなります。
                CoronaRenderQueue=3000,
            };
        }

        /// <summary>中性子星の自転の表示上の周期（秒）。ビームが一周して閃光が来る間隔（2026-10-06 のユーザーの判断。実際は数ミリ秒）。</summary>
        public const float NeutronStarDisplayPeriod=2f;
        /// <summary>降着中の中性子星の降着円盤の内縁（星の半径の倍数、磁気圏の半径の目安）。磁力線の降着の流れもここから磁極へ落ちます。</summary>
        public const float AccretingDiskInnerRadii=2.2f;
        /// <summary>パルサーのビームの長さ（星の半径の倍数、片側）、根元の半径と広がり（星の半径あたり）、明るさ、模様の外への流れの速さ（星の半径/秒）、描画順
        /// （全ブラックホール・中性子星の本体の後、体積の前）。</summary>
        public const float PulsarBeamLengthRadii=40f,PulsarBeamBaseRadius=0.22f,PulsarBeamOpeningSlope=0.035f,PulsarBeamBrightness=2.5f,PulsarBeamFlowSpeed=8f;
        public const int PulsarBeamRenderQueue=2958;

        /// <summary>
        /// 中性子星（CosmicBlackHole の mode 3）。単位はシュバルツシルト半径 Rs（天体の質量から）。境界の球は見た目の広がり × BlackHoleLensScale。
        /// P0 = (境界の球の半径, 表面の赤道半径, 降着円盤の外縁（0 なら無し）, 3)、P1 = (表面の温度 K, 明るさ, 円盤の明るさ, 自転の表示上の周期 秒)、
        /// P2 = (磁軸の傾き rad, ホットスポットの角半径 rad, ホットスポットの明るさ, 厳密に曲げる範囲 Rs)、P3 = (扁平率, 円盤の内縁, 円盤の最高温度 K, 閃光の強さ)。
        /// 磁軸の傾きは主役のカメラの向きと自転軸の角にし（<see cref="MagneticTilt"/>）、磁軸が回るたびにカメラの方を向いて閃光が見えます。
        /// 磁力線は印（CosmicMicroMarks の種類 4、星の半径 = 1 のメッシュ）で、パルサーのビームはジェットと同じ別の物体（mode 4、長さは星の半径の倍数）で描きます。
        /// </summary>
        private static CosmicLook NeutronStar(CosmicEntry entry,float temperature,float brightness,float spotRadius,float spotGain,float flashGain,
            float diskBrightness,float diskTemperature,float beamLengthRadii,float seed,int queue,CosmicMeshKind fieldLines,Vector4 fieldLinesFade){
            double rs=CosmicCatalog.SchwarzschildRadiusMeters(entry.MassSolar);
            float surface=(float)(entry.RadiusMeters/rs);
            float boundary=(float)entry.Extent*BlackHoleLensScale*surface;
            float tilt=MagneticTilt(entry);
            float oblateness=(float)CosmicCatalog.NeutronStarOblateness(entry);
            float diskOuter=entry.HasBrightDisk?(float)entry.DiskOuterRadii*surface:0f;
            float diskInner=entry.HasBrightDisk?AccretingDiskInnerRadii*surface:0f;
            var look=new CosmicLook{
                Shader=CosmicShaderKind.BlackHole,Kind=3,Seed=seed,
                P0=new Vector4(boundary,surface,diskOuter,3),
                P1=new Vector4(temperature,brightness,diskBrightness*BlackHoleDiskBrightnessScale,NeutronStarDisplayPeriod),
                P2=new Vector4(tilt,spotRadius,spotGain,BlackHoleExactLensRadius),
                P3=new Vector4(oblateness,diskInner,diskTemperature,flashGain),
                RenderQueue=queue,
                HasMarks=true,MarksMesh=fieldLines,
                MarksP0=new Vector4(0.5f/((float)entry.Extent*BlackHoleLensScale),NeutronStarDisplayPeriod,tilt,(float)CosmicShot.NeutronStarApparentRadius(entry)),
                MarksP1=new Vector4(fieldLinesFade.x,fieldLinesFade.y,entry.HasBrightDisk?AccretingDiskInnerRadii:0f,entry.HasBrightDisk?(float)entry.DiskOuterRadii:0f),
            };
            if(beamLengthRadii>0){
                // ビーム（mode 4）: 磁軸に沿った細い円錐。根元の影は見かけの半径（光が曲がって約 1.4 R）。P3 = (磁軸の傾き, Rs ÷ R, 表示上の周期, 閃光の強さ)。
                look.JetLengthRs=beamLengthRadii;
                look.JetP0=new Vector4(beamLengthRadii,PulsarBeamBaseRadius,PulsarBeamOpeningSlope,4);
                look.JetP1=new Vector4(PulsarBeamBrightness,PulsarBeamFlowSpeed,0,1);
                look.JetP2=new Vector4(0,0,0,(float)CosmicShot.NeutronStarApparentRadius(entry));
                look.JetP3=new Vector4(tilt,(float)(rs/entry.RadiusMeters),NeutronStarDisplayPeriod,flashGain);
                look.JetRenderQueue=PulsarBeamRenderQueue;
            }
            return look;
        }

        /// <summary>
        /// 磁軸の傾き（rad）: 主役のカメラの向きと自転軸（物体の Y、天体の姿勢 CosmicLayout.OrientationOf で傾けたもの）の角。磁軸は自転軸のまわりを
        /// 回るので、この傾きにすると 1 回転に 1 度、磁軸がちょうど主役のカメラの方を向きます（ビームが視線を横切り、閃光が見える）。
        /// </summary>
        public static float MagneticTilt(CosmicEntry entry){
            int index=CosmicCatalog.IndexOf(entry.Id);
            Vector3 toCamera;
            if(index>=0){
                CosmicLayout layout=CosmicLayout.Default;
                var hero=new CosmicShotState(CosmicCatalog.Count);
                CosmicShot.Evaluate(layout,index,hero);
                toCamera=CosmicMath.Difference(hero.CameraPosition,layout[index].Center).Normalized.ToVector3();
            }else{
                // 梯子の外の天体（CosmicEvents の PSR J0740+6620）は、並びの段の主役のカメラと同じ向き（ピッチ・ヨーの基本の姿勢で、注視点から後ろへ下がった方向）から見たとします
                // （梯子にあったときの値と同じ。並びの段の主役の位置では、カメラは注視点 = 中心から視線の逆向きにいる）。
                toCamera=Quaternion.Euler((float)CosmicShot.PitchDegrees,(float)CosmicShot.BaseYawDegrees,0)*new Vector3(0,0,-1);
            }
            Vector3 local=Quaternion.Inverse(CosmicLayout.OrientationOf(entry))*toCamera.normalized;
            return Mathf.Acos(Mathf.Clamp(local.y,-1f,1f));
        }

        /// <summary>
        /// 降着円盤の明るさの倍率（各 BH の brightness に掛ける）。「どの BH の降着円盤も眩しい明るさに」（2026-10-05 のユーザー要望）で、
        /// CosmicHierarchy のいて座A*（2.5 → 10）と同じ 4 倍にしました。円盤の内側が露出の後で Bloom のしきい値を大きく超えます。
        /// </summary>
        public const float BlackHoleDiskBrightnessScale=4;

        private static CosmicLook Hole(CosmicEntry entry,int mode,float inner,float outer,float temperature,float brightness,float jet,float innerPeriod,float ringRadius,float ringWidth,float turbulence,float seed,int queue,float jetLength=0){
            var look=new CosmicLook{
                Shader=CosmicShaderKind.BlackHole,Kind=mode,Seed=seed,
                // 境界の球は見た目の広がり（Extent Rs。Scene の物体の大きさと同じ）の BlackHoleLensScale 倍。内側は厳密に曲げ、外側は境界まで滑らかに弱めます。
                P0=new Vector4((float)entry.Extent*BlackHoleLensScale,inner,outer,mode),P1=new Vector4(temperature,brightness*BlackHoleDiskBrightnessScale,0,innerPeriod),P2=new Vector4(ringRadius,ringWidth,turbulence,BlackHoleExactLensRadius),
                RenderQueue=queue,
            };
            if(jet>0&&jetLength>0){
                look.JetLengthRs=jetLength;
                // 細く絞られた（開き 約 2°）青白いビーム。3 本の筋がねじれ合い、模様は外へ流れます。
                look.JetP0=new Vector4(jetLength,JetBaseRadius,JetOpeningSlope,2);
                look.JetP1=new Vector4(jet,JetFlowSpeed,JetHelixPitch,3);
                // 円盤（薄い円盤型のとき）と影（見かけの半径 √27/2 Rs）が、後ろ側のジェットを隠します。
                look.JetP2=new Vector4(inner,outer,mode==0?0.85f:0f,2.598f);
                look.JetP3=new Vector4(JetBeta,0,0,0);
                // 全ブラックホール・中性子星の本体（2950〜2956）の後、体積（2960〜）の前（OJ 287 は 2957、はくちょう座A は 2959）。
                look.JetRenderQueue=queue+6;
            }
            return look;
        }

        /// <summary>ジェットの根元の半径（Rs）、半径の伸び（Rs あたり）、模様の外への流れの速さ（Rs/秒）、ねじれの1周の長さ（Rs）、
        /// 相対論的ビーミングの速さ β（近づく側を明るく、遠ざかる側を暗く）。</summary>
        public const float JetBaseRadius=0.55f,JetOpeningSlope=0.032f,JetFlowSpeed=1.6f,JetHelixPitch=7f,JetBeta=0.62f;

        private static CosmicLook Volume(int shape,Vector3 color,float brightness,Vector3 secondary,float density,Vector4 p2,Vector4 p3,float seed,int queue){
            return new CosmicLook{
                Shader=CosmicShaderKind.Volume,Kind=shape,Seed=seed,
                P0=new Vector4(color.x,color.y,color.z,brightness),P1=new Vector4(secondary.x,secondary.y,secondary.z,density),P2=p2,P3=p3,RenderQueue=queue,
            };
        }

        /// <summary>黒体の色（線形 RGB、輝度 1）。シェーダーの CosmicBlackbody と同じ近似式です。</summary>
        public static Vector3 Blackbody(float kelvin){
            float t=Mathf.Clamp(kelvin,1000f,40000f)/100f;
            float r=t<=66f?1f:Mathf.Clamp01(1.29293618f*Mathf.Pow(t-60f,-0.1332047592f));
            float g=t<=66f?Mathf.Clamp01(0.39008157f*Mathf.Log(t)-0.63184144f):Mathf.Clamp01(1.12989086f*Mathf.Pow(t-60f,-0.0755148492f));
            float b=t>=66f?1f:(t<=19f?0f:Mathf.Clamp01(0.54320679f*Mathf.Log(t-10f)-1.19625409f));
            var srgb=new Vector3(r,g,b);
            var linear=new Vector3(srgb.x*srgb.x*(srgb.x*0.3f+0.7f),srgb.y*srgb.y*(srgb.y*0.3f+0.7f),srgb.z*srgb.z*(srgb.z*0.3f+0.7f));
            float luminance=Mathf.Max(0.2126f*linear.x+0.7152f*linear.y+0.0722f*linear.z,1e-3f);
            return linear/luminance;
        }
    }
}
