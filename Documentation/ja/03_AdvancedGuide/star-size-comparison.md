---
id: advanced.star-size-comparison
status: draft
description: "CosmicScale デモを教材に、実寸の恒星を小さい順に横へ並べ、カメラがほぼ真後ろへ下がりながら 1 つずつ見せる構成を、本体だけで小さく作りながら説明する。"
---
# 恒星の大きさを比べる

実現できる範囲: **デモを教材にする(demo)**。このページは、CosmicScale デモの作りを説明し、その中心の考え方(実寸で並べる、距離の対数で動く、論理 Near を距離に合わせる)を、本体だけで小さく作ります。デモの部品(`CosmicCatalog`、`CosmicLayout`、`CosmicShot` など)はデモ専用で、公開 API ではありません。「デモではこうしている」と読んでください。

## 完成イメージ

太陽、ポルックス、アルデバラン、デネブ、ベテルギウス、Stephenson 2-18 が、実際の大きさの比のまま、横に一列に並びます。カメラは、1 つの星が画面いっぱいに見える所から、ほぼ真後ろへ下がり、次の大きな星へ移ります。星どうしの大きさの違い(太陽から Stephenson 2-18 まで、半径で約 2,000 倍)が、そのまま見えます。

まず太陽とポルックス、次に右側をベテルギウスに変えます。数値はこのデモが採用した半径の比です。左の円が小さくなったときは表示倍率も一緒に変わっています。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=stars" title="2つの恒星を同じ縮尺で比べる" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=stars)

## デモは何をしているか

CosmicScale デモ(`Assets/Samples/Omni/<version>/Demos/CosmicScale/CosmicScale.unity`)は、陽子から観測可能な宇宙までの天体を、見た目の直径の小さい順に並べ、カメラが後退し続けます。恒星の部分は次のとおりです。

| 項目 | デモの組み方 |
| --- | --- |
| 世界 | 原点を天の川銀河の中心にした `LogicalWorld`(Logical Transform)の下に、すべての天体と `Main Camera` を置く。天体の見た目は、単位直径の球と、種類ごとのシェーダー |
| 大きさ | 十進の文字列と単位(メートル、太陽半径など)で持ち、`Scalar.TryParse` で、浮動小数点を通さずに Logical へ読む |
| 恒星の並び | 太陽、ポルックス(8.8 太陽半径)、アルデバラン(44.13)、デネブ(203)、ベテルギウス(764)、Stephenson 2-18(2,150)。大きさの推定に幅がある星は、画面にそう示す |
| 位置 | 中心を横一直線(Y = 0)にそろえ、左(-X)から小さい順に並べる。中心の間隔は「見かけの半径の和 + 小さい方の見かけの半径 × 0.3」 |
| カメラの距離 | 1 つの星の枠取りの半径が、主画面の高さの半分の 90% になる距離。距離は、それまでの最大値を取り、常に後退する |
| 段の間の動き | 距離の対数を補間する(見かけの縮小の速さが一定になる)。注視点は、距離の増え方に比例して、次の星へ移る |
| 視野 | 縦の視野角 50 度、ピッチ 7 度、ヨー 7 度 |
| 時間 | 1 段 7 秒。最初に 3 秒、最後に 10 秒止まって、最初へ戻る |

大きさの出典は、各星に記録されています(デネブは Schiller と Przybilla の 2008 年の論文、ベテルギウスは Joyce らの 2020 年の論文、など)。

## 前提

- Omni 本体が入っています。
- 既存のプロジェクトには [大型デモの導入手順](../01_QuickStart/install.md)に従って `Omni-Demos-<version>.unitypackage` を取り込みます。プロジェクト一式を開く場合は `Omni.Demo-<version>.zip` を使えます。Scene を開き、[対数レンダリングへ切り替えます](../01_QuickStart/switch-to-radial.md)。
- このページの手順は、球と本体の機能だけで組みます。デモの恒星のシェーダー(縁の輝き、対流、フレア)は含みません。

## 手順

### 1. 星を実寸で並べる

1. 空の GameObject に、次のスクリプトを付けます。星ごとに球を作り、Logical Transform の Scale へ直径(m)を、Position へ中心の位置を入れます。
2. 球に、URP の Lit の Material を付けます。Omni Manager で対数レンダリングへ切り替えます。

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class StarLineup : MonoBehaviour
{
    const double SolarRadius = 695700000.0; // 太陽の半径(m)。IAU 2015 の公称値

    // 名前と、太陽半径を単位にした半径。
    static readonly (string name, double radii)[] Stars =
    {
        ("太陽", 1.0), ("ポルックス", 8.8), ("アルデバラン", 44.13),
        ("デネブ", 203.0), ("ベテルギウス", 764.0), ("Stephenson 2-18", 2150.0),
    };

    public static double[] CenterX;  // 星の中心の X(m)
    public static double[] Radius;   // 星の半径(m)

    void Start()
    {
        int n = Stars.Length;
        CenterX = new double[n];
        Radius = new double[n];

        double x = 0;
        for (int i = 0; i < n; i++)
        {
            Radius[i] = Stars[i].radii * SolarRadius;
            if (i > 0)
            {
                // 隣との間隔: 半径の和 + 小さい方の半径 × 0.3
                x += Radius[i - 1] + Radius[i] + 0.3 * System.Math.Min(Radius[i - 1], Radius[i]);
            }
            CenterX[i] = x;

            var star = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            star.name = Stars[i].name;
            star.transform.SetParent(transform, false);
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(star);

            Scalar.TryFromDouble(CenterX[i], out Scalar px);
            Scalar.TryFromDouble(Radius[i] * 2.0, out Scalar diameter);
            logical.LocalPosition = new Omni.Logical.Vector3(px, Scalar.Zero, Scalar.Zero);
            logical.LocalScale = new Omni.Logical.Vector3(diameter, diameter, diameter);
            logical.SyncUnityTransform();
        }
    }
}
```

このスクリプトを付ける GameObject には、`Omni/Logical Transform` を付けます(星はその子になります)。

### 2. カメラを下がらせる

カメラ(`Omni/Logical Transform` と `RadialCamera` が付いたもの)に、次のスクリプトを付けます。星の中心の高さ(Y = 0)を見て、少し離れた手前(-Z)から +Z の向きに見ます。

```csharp
using Omni;
using Omni.Logical;
using UnityEngine;

public sealed class StarTour : MonoBehaviour
{
    [SerializeField] float secondsPerStar = 7f;

    Omni.Logical.Transform pose;
    RadialCamera radial;
    Camera cam;

    void Start()
    {
        cam = GetComponent<Camera>();
        radial = RadialCamera.GetOrAdd(cam);
        pose = Omni.Logical.Transform.AddTo(gameObject);
    }

    // 半径 r の星が、画面の高さの半分の 90% を占める距離。
    double FrameDistance(double r)
    {
        double half = System.Math.Tan(cam.fieldOfView * 0.5 * System.Math.PI / 180.0);
        return r / (0.9 * half);
    }

    void Update()
    {
        if (StarLineup.CenterX == null) return;
        int n = StarLineup.CenterX.Length;

        double u = System.Math.Min(n - 1.0, Time.time / secondsPerStar);
        int i = (int)System.Math.Floor(u);
        int j = System.Math.Min(n - 1, i + 1);
        double f = u - i;
        f = f * f * (3.0 - 2.0 * f);   // なめらかに

        // 距離は対数で補間する(見かけの縮小の速さが一定になる)。
        double d0 = FrameDistance(StarLineup.Radius[i]);
        double d1 = FrameDistance(StarLineup.Radius[j]);
        double distance = System.Math.Exp(System.Math.Log(d0) + (System.Math.Log(d1) - System.Math.Log(d0)) * f);
        double x = StarLineup.CenterX[i] + (StarLineup.CenterX[j] - StarLineup.CenterX[i]) * f;

        if (!Scalar.TryFromDouble(x, out Scalar px)) return;
        if (!Scalar.TryFromDouble(-distance, out Scalar pz)) return;
        pose.LocalPosition = new Omni.Logical.Vector3(px, Scalar.Zero, pz);
        pose.SyncUnityTransform();

        // 論理 Near は距離の 1%。
        if (Scalar.TryFromDouble(distance * 0.01, out Scalar near)) radial.nearClip = near;
    }
}
```

### 3. 見てみる

1. Play します。星が 7 秒ごとに切り替わり、カメラが後退します。
2. 後ろの星の一部が画面の端に見えます。デモは、2 つ先の天体を画面に入れないよう、離して置いています。このページの例は、そこまではしていません。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 大きさを実寸にする | 半径 = 太陽半径 × 倍率 | 見た目を整えず、実際の比を見せるため。Stephenson 2-18 の直径は約 3.0×10¹² m(約 20 au)で、太陽の 2,150 倍 |
| 位置と大きさを Logical 座標で持つ | `Scalar` | 1 兆 m の位置でも、数 m の細部の位置を保てるため |
| 距離を対数で補間する | `exp(lerp(log d₀, log d₁, f))` | 星の大きさが 2,000 倍違うので、線形に動かすと、小さい星の近くは一瞬で通り過ぎ、大きい星の近くは動きが見えない |
| 論理 Near | 距離の 1% | 星ごとに距離が何桁も変わっても、画面に対する近さが同じになる |
| 論理 Far | 既定のまま | 既定は `Scalar` の上限(約 3.96×10²⁸ m)で、どの星も Far で切れない |
| 枠取りの距離 | 半径 ÷ (0.9 × tan(視野角 ÷ 2)) | 星が画面の高さの 90% を占める距離。星が画面の外へはみ出さない |

## 結果

- 太陽が画面いっぱいに見え、カメラが下がると、隣のポルックス、アルデバランが順に画面を占めます。
- Stephenson 2-18 の段で、星の縁が画面の高さいっぱいに広がります。太陽の半径は、この星の約 2,150 分の 1 です。

## 注意

- **推定に幅のある大きさです。** デネブ、ベテルギウス、Stephenson 2-18 の半径は、推定値に幅があります。デモは、画面に推定の幅があることを示しています。このページの値は、デモの値の写しで、新しい観測で変わります。
- 太陽以外の星は、球にしただけの見た目です。デモは、種類ごとのシェーダーで、縁の輝き、対流、フレアを描きます。
- 数値を `double` で持つ例は、星の大きさの比較が目的の簡単な例です。Logical の精度が要る位置合わせは、`Scalar` のまま計算します。
- デモは、太陽と惑星の大きさの比較を、SolarSystem デモの「大きさ比較」ボタンでも見せます(太陽と惑星、惑星と月、大きな衛星と水星・地球)。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [天文学的な距離を扱う](astronomical-distances.md)
- [巨大な物体と微小な物体を共存させる](giant-and-tiny.md)
- [天体カタログ](../02_UserGuide/celestial-catalog.md)
- [デモの紹介](../00_Overview/demos.md)
