using System.Collections.Generic;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Short/Standard/Longの3プリセットのショー定義アセットを生成します。
    /// <para>
    /// ショットの中身をコードで持つのは、キャプションの倍率表記を
    /// <see cref="GalaxyBodyCatalog"/> の実データから組み立てるためです。
    /// 手打ちの数字と実データが食い違う事故（「11倍」と書いたが実際は10.97倍、など）を
    /// 起こさないようにしています。
    /// </para>
    /// </summary>
    public static class GalaxyShowAssetBuilder{
        internal const string ShowFolder="Assets/Development/Tests/LegacyScenarios/Galaxy/Shows";
        internal const string ShortPath=ShowFolder+"/GalaxyShow_Short.asset";
        internal const string StandardPath=ShowFolder+"/GalaxyShow_Standard.asset";
        internal const string LongPath=ShowFolder+"/GalaxyShow_Long.asset";

        /// <summary>島の名前。GalaxySceneBuilderが作るルートの名前と一致させます。</summary>
        internal const string IslandLineup="Lineup";
        internal const string IslandMoonEarth="Pair_MoonEarth";
        internal const string IslandEarthJupiter="Pair_EarthJupiter";
        internal const string IslandEarthSaturn="Pair_EarthSaturn";
        internal const string IslandEarthSun="Pair_EarthSun";
        internal const string IslandDistanceEarthMoon="Distance_EarthMoon";
        internal const string IslandDistanceSunEarth="Distance_SunEarth";

        private static readonly Omni.Logical.Scalar MetersPerKilometer=Parse("1000");

        public static void RebuildAndSave(){
            BuildAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Galaxy] ショー定義（Short/Standard/Long）を生成しました。");
        }

        /// <summary>
        /// 3プリセットをすべて生成します。
        /// </summary>
        /// <returns>Short/Standard/Longの順に並んだ配列。</returns>
        internal static GalaxyShowDefinition[] BuildAll(){
            GalaxyAssetUtility.EnsureFolder(ShowFolder);

            GalaxyShowDefinition shortShow=LoadOrCreate(ShortPath);
            shortShow.Configure("Short 30s",BuildShortShots());
            EditorUtility.SetDirty(shortShow);

            GalaxyShowDefinition standardShow=LoadOrCreate(StandardPath);
            standardShow.Configure("Standard 75s",BuildStandardShots());
            EditorUtility.SetDirty(standardShow);

            GalaxyShowDefinition longShow=LoadOrCreate(LongPath);
            longShow.Configure("Long 150s",BuildLongShots());
            EditorUtility.SetDirty(longShow);

            return new[]{shortShow,standardShow,longShow};
        }

        /// <summary>
        /// 倍率キャプションを実データから組み立てます。
        /// </summary>
        /// <param name="largerKey">大きい方の天体キー。</param>
        /// <param name="smallerKey">小さい方の天体キー。</param>
        private static string RatioCaption(string largerKey,string smallerKey){
            float ratio=GalaxyBodyCatalog.DiameterRatio(largerKey,smallerKey);
            GalaxyBodyInfo larger=GalaxyBodyCatalog.Get(largerKey);
            GalaxyBodyInfo smaller=GalaxyBodyCatalog.Get(smallerKey);
            return $"{larger.DisplayName} is {ratio:0.#}x wider than {smaller.DisplayName}";
        }

        /// <summary>
        /// 直径を「12,742 km」の形へ整えます。
        /// </summary>
        /// <param name="key">天体キー。</param>
        private static string DiameterCaption(string key){
            GalaxyBodyInfo info=GalaxyBodyCatalog.Get(key);
            if(!Omni.Logical.Scalar.TryDivide(info.DiameterMeters,MetersPerKilometer,out Omni.Logical.Scalar kilometers)||
                !kilometers.TryToFloat(out float kilometerValue)){
                throw new System.InvalidOperationException($"{key}の直径を表示用kmへ変換できません。");
            }

            return $"{info.DisplayName}: {kilometerValue:#,0} km across";
        }

        /// <summary>タイトルカードのショットを作ります。</summary>
        private static GalaxyShot TitleShot(double duration,string title,string subtitle){
            return new GalaxyShot{
                TargetBody="Earth",
                TargetIsland=IslandMoonEarth,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(9.0f),
                EndDistanceRadii=FromFloatOrThrow(4.2f),
                StartYawDegrees=-30.0f,
                EndYawDegrees=8.0f,
                StartPitchDegrees=14.0f,
                EndPitchDegrees=4.0f,
                StartFieldOfView=52.0f,
                EndFieldOfView=46.0f,
                LookOffsetRadii=Omni.Logical.Vector3.Zero,
                Ease=GalaxyEaseKind.EaseInOutSharp,
                EaseSharpness=6.0f,
                TitleText=title,
                CaptionSub=subtitle,
                CaptionFadeIn=0.8f,
                CaptionFadeOut=0.8f,
                SoundCue=GalaxySoundCue.Impact,
            };
        }

        /// <summary>エンドカードのショットを作ります。</summary>
        private static GalaxyShot EndShot(double duration){
            return new GalaxyShot{
                TargetBody="Earth",
                TargetIsland=IslandLineup,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(40.0f),
                EndDistanceRadii=FromFloatOrThrow(52.0f),
                StartYawDegrees=6.0f,
                EndYawDegrees=-6.0f,
                StartPitchDegrees=8.0f,
                EndPitchDegrees=12.0f,
                StartFieldOfView=48.0f,
                EndFieldOfView=50.0f,
                LookOffsetRadii=Omni.Logical.Vector3.Zero,
                Ease=GalaxyEaseKind.EaseInOutSharp,
                EaseSharpness=3.0f,
                TitleText="Explore scale with Omni",
                CaptionSub="Logarithmic rendering for Unity",
                CaptionFadeIn=0.6f,
                CaptionFadeOut=1.0f,
                SoundCue=GalaxySoundCue.Impact,
            };
        }

        /// <summary>
        /// 2天体の比較カット。小さい方から大きい方を見上げる構図で、両方が画面に入るよう
        /// 注視点を2天体の中間へずらします。
        /// </summary>
        /// <param name="island">対象の島。</param>
        /// <param name="largerKey">大きい方（注視の基準にする天体）。</param>
        /// <param name="smallerKey">小さい方。</param>
        /// <param name="duration">尺(秒)。</param>
        /// <param name="caption">下部メインキャプション。</param>
        /// <param name="sub">補足キャプション。</param>
        /// <param name="startDistance">開始距離（大きい方の半径の倍数）。</param>
        /// <param name="endDistance">終了距離（同上）。</param>
        private static GalaxyShot ComparisonShot(string island,string largerKey,string smallerKey,double duration,string caption,string sub,float startDistance,float endDistance,GalaxySoundCue cue){
            return new GalaxyShot{
                TargetBody=largerKey,
                TargetIsland=island,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(startDistance),
                EndDistanceRadii=FromFloatOrThrow(endDistance),
                StartYawDegrees=-38.0f,
                EndYawDegrees=18.0f,
                StartPitchDegrees=10.0f,
                EndPitchDegrees=-4.0f,
                StartFieldOfView=48.0f,
                EndFieldOfView=44.0f,
                // 小さい方は大きい方の-X側に置くので、注視点を少し-Xへ寄せて
                // 両方が画面に収まるようにします。
                LookOffsetRadii=VectorFromFloatsOrThrow(-0.55f,0.0f,0.0f),
                Ease=GalaxyEaseKind.ConstantSpeedEdges,
                EaseSharpness=5.0f,
                ConstantSpeedEdgeFraction=0.18f,
                CaptionMain=caption,
                CaptionSub=sub,
                CaptionFadeIn=0.6f,
                CaptionFadeOut=0.6f,
                SoundCue=cue,
            };
        }

        /// <summary>30秒のショート版。比較を4つに絞り、テンポ優先で構成します。</summary>
        private static GalaxyShot[] BuildShortShots(){
            var shots=new List<GalaxyShot>();
            shots.Add(TitleShot(4.0,"TRUE SCALE","Our solar system, at real proportions"));
            shots.Add(ComparisonShot(IslandMoonEarth,"Earth","Moon",5.0,RatioCaption("Earth","Moon"),DiameterCaption("Moon"),5.5f,3.0f,GalaxySoundCue.Whoosh));
            shots.Add(ComparisonShot(IslandEarthJupiter,"Jupiter","Earth",6.0,RatioCaption("Jupiter","Earth"),DiameterCaption("Jupiter"),4.5f,2.6f,GalaxySoundCue.Whoosh));
            shots.Add(ComparisonShot(IslandEarthSun,"Sun","Earth",7.0,RatioCaption("Sun","Earth"),DiameterCaption("Sun"),3.6f,2.2f,GalaxySoundCue.Impact));
            shots.Add(LineupPullbackShot(5.0));
            shots.Add(EndShot(3.0));
            return shots.ToArray();
        }

        /// <summary>75秒の標準版。比較4つに加えて土星の環と実距離カットを入れます。</summary>
        private static GalaxyShot[] BuildStandardShots(){
            var shots=new List<GalaxyShot>();
            shots.Add(TitleShot(5.0,"TRUE SCALE","Our solar system, at real proportions"));
            shots.Add(ComparisonShot(IslandMoonEarth,"Earth","Moon",9.0,RatioCaption("Earth","Moon"),DiameterCaption("Moon"),6.0f,2.8f,GalaxySoundCue.Whoosh));
            shots.Add(ComparisonShot(IslandEarthJupiter,"Jupiter","Earth",12.0,RatioCaption("Jupiter","Earth"),DiameterCaption("Jupiter"),5.0f,2.4f,GalaxySoundCue.Whoosh));
            shots.Add(SaturnRingShot(14.0));
            shots.Add(ComparisonShot(IslandEarthSun,"Sun","Earth",12.0,RatioCaption("Sun","Earth"),DiameterCaption("Sun"),3.8f,2.0f,GalaxySoundCue.Impact));
            shots.Add(DistanceShot(IslandDistanceEarthMoon,"Earth",12.0,"384,400 km apart","Earth and Moon at true distance",GalaxyBodyCatalog.EarthMoonDistanceMeters));
            shots.Add(LineupPullbackShot(7.0));
            shots.Add(EndShot(4.0));
            return shots.ToArray();
        }

        /// <summary>150秒のロング版。全比較＋実距離2種＋整列ドリーをじっくり見せます。</summary>
        private static GalaxyShot[] BuildLongShots(){
            var shots=new List<GalaxyShot>();
            shots.Add(TitleShot(6.0,"TRUE SCALE","Our solar system, at real proportions"));
            shots.Add(ComparisonShot(IslandMoonEarth,"Earth","Moon",12.0,RatioCaption("Earth","Moon"),DiameterCaption("Moon"),6.5f,2.6f,GalaxySoundCue.Whoosh));
            shots.Add(LineupDollyShot(16.0));
            shots.Add(ComparisonShot(IslandEarthJupiter,"Jupiter","Earth",16.0,RatioCaption("Jupiter","Earth"),DiameterCaption("Jupiter"),5.5f,2.2f,GalaxySoundCue.Whoosh));
            shots.Add(SaturnRingShot(22.0));
            shots.Add(ComparisonShot(IslandEarthSun,"Sun","Earth",20.0,RatioCaption("Sun","Earth"),DiameterCaption("Sun"),4.0f,1.8f,GalaxySoundCue.Impact));
            shots.Add(DistanceShot(IslandDistanceEarthMoon,"Earth",20.0,"384,400 km apart","Earth and Moon at true distance",GalaxyBodyCatalog.EarthMoonDistanceMeters));
            shots.Add(DistanceShot(IslandDistanceSunEarth,"Sun",18.0,"149.6 million km","One astronomical unit, to scale",GalaxyBodyCatalog.SunEarthDistanceMeters));
            shots.Add(LineupPullbackShot(14.0));
            shots.Add(EndShot(6.0));
            return shots.ToArray();
        }
        /// <summary>
        /// 土星の環を見せるカット。環の面すれすれから徐々に見上げる角度へ移り、
        /// 環が線から広がって見えるようにします。
        /// </summary>
        /// <param name="duration">尺(秒)。</param>
        private static GalaxyShot SaturnRingShot(double duration){
            return new GalaxyShot{
                TargetBody="Saturn",
                TargetIsland=IslandEarthSaturn,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(6.0f),
                EndDistanceRadii=FromFloatOrThrow(3.4f),
                StartYawDegrees=-70.0f,
                EndYawDegrees=25.0f,
                // 環の面すれすれ(2度)から見上げ(22度)へ。環が線から輪へ開いていきます。
                StartPitchDegrees=2.0f,
                EndPitchDegrees=22.0f,
                StartFieldOfView=46.0f,
                EndFieldOfView=42.0f,
                LookOffsetRadii=VectorFromFloatsOrThrow(-0.5f,0.0f,0.0f),
                Ease=GalaxyEaseKind.ConstantSpeedEdges,
                EaseSharpness=4.0f,
                ConstantSpeedEdgeFraction=0.2f,
                CaptionMain=RatioCaption("Saturn","Earth"),
                CaptionSub="Its rings span over 270,000 km",
                CaptionFadeIn=0.6f,
                CaptionFadeOut=0.6f,
                SoundCue=GalaxySoundCue.Whoosh,
            };
        }

        /// <summary>
        /// 実距離カット。2天体が本当に離れている様子を、間の空間ごと見せます。
        /// <para>
        /// 対数レンダリングでなければ、地球と月を同時に画面へ入れると
        /// 月は1ピクセル未満になります。ここがOmniの価値そのものです。
        /// </para>
        /// </summary>
        /// <param name="island">対象の島。</param>
        /// <param name="anchorKey">手前に置く天体のキー。</param>
        /// <param name="duration">尺(秒)。</param>
        /// <param name="caption">下部メインキャプション。</param>
        /// <param name="sub">補足キャプション。</param>
        /// <param name="separationMeters">2天体の実距離(メートル)。</param>
        private static GalaxyShot DistanceShot(string island,string anchorKey,double duration,string caption,string sub,Omni.Logical.Scalar separationMeters){
            GalaxyBodyInfo anchor=GalaxyBodyCatalog.Get(anchorKey);

            // 相手は+Z方向へ離して置くので、注視点を中間へ寄せて両方を画面へ入れます。
            if(!Omni.Logical.Scalar.TryDivide(separationMeters,anchor.RadiusMeters,out Omni.Logical.Scalar fullOffsetRadii)||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(fullOffsetRadii,-1,out Omni.Logical.Scalar halfOffsetRadii)||
                !Omni.Logical.Scalar.TryMultiply(halfOffsetRadii,FromFloatOrThrow(1.35f),out Omni.Logical.Scalar pullback)){
                throw new System.InvalidOperationException("実距離ショットのLogical offsetを計算できません。");
            }
            Omni.Logical.Vector3 midpointOffset=new Omni.Logical.Vector3(
                Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,halfOffsetRadii);

            // 2天体の間隔全体が画面に入る距離まで引きます。ここでもfloatへ狭小化しません。
            return new GalaxyShot{
                TargetBody=anchorKey,
                TargetIsland=island,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(8.0f),
                EndDistanceRadii=pullback,
                StartYawDegrees=-90.0f,
                EndYawDegrees=-90.0f,
                StartPitchDegrees=6.0f,
                EndPitchDegrees=16.0f,
                StartFieldOfView=46.0f,
                EndFieldOfView=52.0f,
                LookOffsetRadii=midpointOffset,
                InterpolateLookOffsetByDistance=true,
                StartLookOffsetRadii=Omni.Logical.Vector3.Zero,
                EndLookOffsetRadii=midpointOffset,
                Ease=GalaxyEaseKind.EaseInOutSharp,
                EaseSharpness=5.0f,
                CaptionMain=caption,
                CaptionSub=sub,
                CaptionFadeIn=0.8f,
                CaptionFadeOut=0.8f,
                SoundCue=GalaxySoundCue.Rumble,
            };
        }

        /// <summary>
        /// 整列した全天体の脇をゆっくり流すドリーカット。サイズが小→大へ移り変わります。
        /// </summary>
        /// <param name="duration">尺(秒)。</param>
        private static GalaxyShot LineupDollyShot(double duration){
            return new GalaxyShot{
                TargetBody="Saturn",
                TargetIsland=IslandLineup,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(14.0f),
                EndDistanceRadii=FromFloatOrThrow(10.0f),
                // 天体列は+X方向です。±90度付近は列の軸方向から見ることになり、
                // MoonからSunまでが重なって対象本体を完全遮蔽します。
                // Z側の横見を保った小さなorbitで、各天体の投影を分離します。
                StartYawDegrees=-12.0f,
                EndYawDegrees=12.0f,
                StartPitchDegrees=4.0f,
                EndPitchDegrees=9.0f,
                StartFieldOfView=50.0f,
                EndFieldOfView=48.0f,
                // 整列は+X方向へ並ぶので、注視点をX方向へ流して視線をパンさせます。
                LookOffsetRadii=VectorFromFloatsOrThrow(-6.0f,0.0f,0.0f),
                Ease=GalaxyEaseKind.Linear,
                CaptionMain="From Moon to Jupiter",
                CaptionSub="Every world, at the same scale",
                CaptionFadeIn=0.8f,
                CaptionFadeOut=0.8f,
                SoundCue=GalaxySoundCue.Whoosh,
            };
        }

        /// <summary>
        /// フィナーレ。整列した全天体が一望できるところまで引きます。
        /// </summary>
        /// <param name="duration">尺(秒)。</param>
        private static GalaxyShot LineupPullbackShot(double duration){
            return new GalaxyShot{
                TargetBody="Sun",
                TargetIsland=IslandLineup,
                DurationSeconds=duration,
                StartDistanceRadii=FromFloatOrThrow(3.0f),
                EndDistanceRadii=FromFloatOrThrow(13.0f),
                StartYawDegrees=-60.0f,
                EndYawDegrees=-88.0f,
                StartPitchDegrees=6.0f,
                EndPitchDegrees=13.0f,
                StartFieldOfView=44.0f,
                EndFieldOfView=54.0f,
                // 太陽が右端にあるので、注視点を-X側（他の天体が並ぶ方）へ寄せます。
                LookOffsetRadii=VectorFromFloatsOrThrow(-1.1f,0.0f,0.0f),
                Ease=GalaxyEaseKind.EaseInOutSharp,
                EaseSharpness=5.0f,
                CaptionMain="From Moon to Sun, real sizes, one scene",
                CaptionSub="No tricks. No fake scaling.",
                CaptionFadeIn=0.8f,
                CaptionFadeOut=0.8f,
                SoundCue=GalaxySoundCue.Impact,
            };
        }

        /// <summary>
        /// ショー定義アセットを読み込み、無ければ作成します。
        /// </summary>
        /// <param name="path">アセットパス。</param>
        private static GalaxyShowDefinition LoadOrCreate(string path){
            GalaxyShowDefinition existing=AssetDatabase.LoadAssetAtPath<GalaxyShowDefinition>(path);
            if(existing!=null){
                return existing;
            }

            var created=ScriptableObject.CreateInstance<GalaxyShowDefinition>();
            AssetDatabase.CreateAsset(created,path);
            return created;
        }
        /// <summary>IEEE単精度入力を無損失でLogical値へ変換します。</summary>
        private static Omni.Logical.Scalar FromFloatOrThrow(float value){
            if(!Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar result)){
                throw new System.InvalidOperationException("Galaxyショーの無次元距離をLogical値へ変換できません。");
            }

            return result;
        }

        /// <summary>ショットの無次元offsetを3成分ともLogical化します。</summary>
        private static Omni.Logical.Vector3 VectorFromFloatsOrThrow(float x,float y,float z){
            return new Omni.Logical.Vector3(
                FromFloatOrThrow(x),
                FromFloatOrThrow(y),
                FromFloatOrThrow(z));
        }

        private static Omni.Logical.Scalar Parse(string text){
            if(!Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value)){
                throw new System.InvalidOperationException($"Logical値を解析できません: {text}");
            }

            return value;
        }
    }
}
