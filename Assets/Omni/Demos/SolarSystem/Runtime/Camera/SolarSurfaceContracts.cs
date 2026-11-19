using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>地表実装への依存を増やさず、選択と移動意図を先行準備へ伝える任意境界。</summary>
    public interface ISolarSurfacePrewarm{
        void SelectPrewarm(SolarBody? body);
        void SetPrewarmArrival(SolarBody body,Double3 localDirection);
        void CancelPrewarm();
    }
    /// <summary>
    /// 地表(VG の地形)を持つ天体の、地面の高さの問い合わせ口。カメラ(<see cref="SolarSystemCameraController"/>)はこれだけを見て、
    /// 地形の天体では「地面からの高度」でズーム・速度・最低高度を決める。実装は Omni.SolarSystem.Surface(SolarSurfaceController)。
    /// 地形が使えない天体・地面がまだ届いていない所では、偽の値を返さず false / 上界を返す(未知の地形の中へ降りない)。
    /// </summary>
    public interface ISolarSurfaceProbe{
        /// <summary>body に地表の定義があり、着陸できるか(地形がまだ有効でなくてもよい)。</summary>
        bool CanLand(SolarBody body);
        /// <summary>body の地形が有効(描画の準備ができた)か。false の天体は従来どおり R×(1+最低高度の比) が下限。</summary>
        bool IsSurfaceBody(SolarBody body);
        /// <summary>
        /// 天体固定座標(Mesh ローカル: X=本初子午線、Y=北極、Z=東経90°)の単位方向 direction の地面の、天体中心からの距離(メートル)。
        /// 地面の高さがまだ分からなければ false と、地面が取りうる最大の半径(R + 標高の上界)を返す。
        /// </summary>
        bool TryGroundRadius(SolarBody body,Double3 direction,out double radius);
        /// <summary>地面に立つときの目の高さ(メートル)。ズームの下限。</summary>
        double EyeHeightMeters{get;}
        /// <summary>現在描く地形cutが有効で、カメラを進められるか。将来のLODを作るキューの有無とは分ける。</summary>
        bool NavigationReady{get;}
        /// <summary>
        /// 地形が落ち着いているか(未取得・未生成の Cell が無い)。観察の完了に使う。移動は別のISolarSurfaceMotionで予定経路の準備状況を評価する。
        /// 地形が有効でない天体は true。
        /// </summary>
        bool Settled{get;}
        /// <summary>地表に描く色の平均反射率(線形)。地面の近くの露出に使う（球の画像と地表の色で明るさの基準が違う天体があるため）。</summary>
        double MeanAlbedo(SolarBody body);
        /// <summary>
        /// 着陸地点の候補(天体固定座標の単位方向)。足元も周りも色の反射率が全球平均に近い地点だけ(着陸の最後は色の 1 画素の内側に入るので、暗い画素を避ける)。
        /// 無ければ null か空(従来の理想の地点を使う)。選び方は <see cref="SolarLandingSiteChooser"/>。
        /// </summary>
        IReadOnlyList<Double3> LandingSites(SolarBody body);
    }

    /// <summary>
    /// 地球の地面の高さを、既定の GEBCO08 の格子の代わりに作る供給元(デモ共通の地球 Demos/Shared/Earth の高さなど)。
    /// SolarSystem は地球の中身を知らず、この取り決めだけを見る。<see cref="Create"/> は別スレッド(地表の事前準備)から呼ばれることがあるので、
    /// 返す高さは複数のスレッドから読める(IThreadSafePlanetHeightProvider)こと。作れなければ null(既定の GEBCO08 に戻る)。
    /// 別スレッドから呼ばれるので、GPU の計算(降りる場所の侵食)は使えない。Unity の API(メインスレッドだけ)も呼ばない。
    /// </summary>
    public interface ISolarEarthHeightFactory{
        /// <summary>地球の高さを作る。radiusMeters は SolarSystem の地球の基準半径(m)。cancel が true になったら、作るのをやめて null を返す。</summary>
        VirtualGeometry.World.IThreadSafePlanetHeightProvider Create(double radiusMeters,Func<bool> cancel);
    }
    /// <summary>静的実mesh専用の三値。従来の安全上界を返すprobe boolは変更しない。</summary>
    public enum SolarMeshGroundStatus{Hit,Miss,Unavailable}
    public interface ISolarMeshSurfaceProbe{
        bool IsMeshBody(SolarBody body);
        SolarMeshGroundStatus SampleMesh(SolarBody body,Double3 localDirection,out double radius);
        bool TryMeshUpperBound(SolarBody body,out double radius);
    }

    /// <summary>SolarSystemの現在の描画cutと将来の生成仕事を区別する。セル不足・描画欠落をキュー待ちと混同しない。</summary>
    public readonly struct SolarSurfaceReadiness{
        public readonly bool Validated,RootsReady;
        public readonly int Drawn,Unavailable,Pending,DescribeFailed;
        public readonly long Dropped;
        public SolarSurfaceReadiness(bool validated,bool rootsReady,int drawn,int unavailable,int pending,long dropped=0,int describeFailed=0){
            this.Validated=validated;this.RootsReady=rootsReady;this.Drawn=drawn;this.Unavailable=unavailable;
            this.Pending=pending;this.Dropped=dropped;this.DescribeFailed=describeFailed;
        }
        /// <summary>描画cutの完全性が進行の条件。未表示の次LODを作っているだけなら進める。</summary>
        public bool NavigationReady=>this.MotionObservationReady&&this.Drawn>0;
        /// <summary>画面外で描画数が0でも、未準備・失敗のない新しい観測なら将来経路を評価できる。</summary>
        public bool MotionObservationReady=>this.Validated&&this.RootsReady&&this.Unavailable==0&&this.Pending>=0&&this.Dropped==0&&this.DescribeFailed==0;
        /// <summary>近景を観察し終える前には、描画cutに加えて生成仕事の完了を確認する。</summary>
        public bool Settled=>this.NavigationReady&&this.Pending==0;
    }

    /// <summary>天体固定座標から Unity 座標(LogicalWorld の軸)への回転(倍精度)。地表の近くでカメラを天体と一緒に回すのに使う。</summary>
    public interface ISolarBodyFrames{
        Matrix3 BodyToWorld(SolarBody body);
    }
}
