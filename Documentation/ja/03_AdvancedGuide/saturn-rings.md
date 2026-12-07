---
id: advanced.saturn-rings
status: draft
description: "SolarSystem デモの土星を教材に、遠くでは 1 枚の輪、近づくと氷の粒に見える 4 段階の表現と、その切り替えの考え方を説明する。本体だけで作れる遠景の輪の作り方も示す。"
---
# 土星の環を通り抜ける

実現できる範囲: **デモを教材にする(demo)**。このページは、SolarSystem デモの土星の環が、距離に応じて表現を切り替える仕組みを説明します。デモの中の部品(`SaturnRingParticleField`、`SolarSaturnRingRenderer` など)はデモ専用で、公開 API ではありません。「デモではこうしている」と読んでください。

デモの環の近景は、実験的機能の VirtualGeometry で描く氷の岩です。**実験的機能は正式にはサポートしません。** 近景の岩までは、このページの手順では作りません。本体だけでできるのは、遠景の「1 枚の輪」です(下の手順 2)。

## 完成イメージ

土星を遠くから見ると、環は 1 枚の薄い輪です。近づくと、輪が粒の集まりに変わり、環の面のすぐ近くでは、氷の岩が次々と通り過ぎます。表現が切り替わる所に、継ぎ目は見えません。

周回中の実画面です。接近したときに何を探すかは、下表の「1粒が画面上で何画素を占めるか」で判断します。遠くで一体に見える環も、近づくほど個々の粒の形が必要になります。

![SolarSystem デモの土星周回画面](../../Shared/Images/saturn-orbit.webp)

## デモは何をしているか

環は、粒の位置と大きさを、カメラに関係なく決まる 1 つの「固定の粒の場」から作ります。距離が違っても、同じ粒を見ているので、切り替わっても位置と明るさが連続します。

| 段階 | 描き方 | 使う距離の目安 |
| --- | --- | --- |
| 遠景 | 1 枚の輪(透過するシート)。粒の投影断面積と散乱を、平均してテクスチャに入れる | 粒が 0.3 画素より小さい |
| 中距離 | GPU が作る 2D の粒 | 粒の見かけの直径が 0.3〜1.5 画素から 24〜40 画素 |
| 近傍 | CPU が作る 2D の粒(球の法線を持つ) | 約 512 m を基準にした近傍の範囲 |
| 近景 | 氷の岩の立体(VirtualGeometry、8 つの形) | 粒の見かけの直径が 24〜40 画素より大きい |

切り替えは、粒の画面上の大きさ(画素)から求めた連続な重みで行います。4 つの重みの合計は常に 1 です。

- 見かけの直径が 0.3〜1.5 画素の間で、遠景から 2D の粒へ、滑らかに重みが移ります。
- 24〜40 画素の間で、2D の粒から岩の立体へ、滑らかに重みが移ります。
- 岩の立体を描くのは、1 台のカメラにつき最大 2,048 粒までです。超えた分は、同じ表面と照明の 2D の粒で描き続けます。

粒の大きさは半径 0.35〜3 m で、16 m 四方の区画に 2 粒です。環は A 環から C 環の範囲(半径 74,658 km から 136,780 km)で、帯ごとの粒の密度を持ちます。粒は 1 つずつ決まった向きと自転(毎秒 1〜6 度)を持ち、回転は基準時刻から求めるので、CPU と GPU で同じになります。

## 前提

- Omni 本体が入っています。
- 既存のプロジェクトには [大型デモの導入手順](../01_QuickStart/install.md)に従って `Omni-Demos-<version>.unitypackage` を取り込みます。プロジェクト一式を開く場合は `Omni.Demo-<version>.zip` を使えます。Scene を開き、[対数レンダリングへ切り替えます](../01_QuickStart/switch-to-radial.md)。
- 環の近景を描くには、実験的機能の VirtualGeometry が要ります。デモには入っています。

## 手順

### 1. デモで切り替えを見る

1. `Assets/Samples/Omni/<version>/Demos/SolarSystem/SolarSystem.unity` を開きます。
2. Omni Manager で対数レンダリングへ切り替えて、Play します。
3. 土星を選び、環へ近づきます。操作は画面下の説明にあります。
4. **F4** を押します。実際に寄与している表現が、色で見えます(通常表示が既定です)。起動引数 `-saturn-debug=1` でも同じです。
   - 赤橙: 岩の立体(VG)
   - 黄: CPU の近傍の 2D の粒
   - 水色: GPU の中距離の 2D の粒
   - 青紫: 遠景の輪

色は、実際に描いた表面への寄与に付けるので、配置や切り替えの条件は変わりません。

### 2. 遠景の輪を、本体だけで作る

土星から離れて見える 1 枚の輪は、薄い円環のメッシュで作れます。次のスクリプトで、環の面を作ります。

```csharp
using UnityEngine;

public static class RingMesh
{
    // 外半径 0.5(直径 1)、内半径 innerRatio × 0.5 の円環。Logical Transform の Scale に直径(m)を入れて使う。
    public static Mesh Create(float innerRatio, int segments, int rings)
    {
        var vertices = new Vector3[(segments + 1) * (rings + 1)];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[segments * rings * 6];

        for (int r = 0; r <= rings; r++)
        {
            float t = (float)r / rings;
            float radius = Mathf.Lerp(innerRatio, 1f, t) * 0.5f;
            for (int s = 0; s <= segments; s++)
            {
                float angle = 2f * Mathf.PI * s / segments;
                int i = r * (segments + 1) + s;
                vertices[i] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                uv[i] = new Vector2(t, (float)s / segments);
            }
        }

        int k = 0;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s;
                int b = a + segments + 1;
                triangles[k++] = a; triangles[k++] = b; triangles[k++] = a + 1;
                triangles[k++] = a + 1; triangles[k++] = b; triangles[k++] = b + 1;
            }
        }

        var mesh = new Mesh { name = "Ring" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
```

1. 上のメッシュを、内半径の比 0.5458(74,658 km ÷ 136,780 km)、分割 192 × 48 で作ります。CosmicScale デモの遠景の輪も、192 分割 × 48 の半径方向で作っています。
2. 土星の球の子に、MeshFilter、MeshRenderer、`Omni/Logical Transform` を付けた GameObject を作ります。
3. Logical Transform の Scale を、環の外径(2 × 136,780,000 = 273,560,000 m)にします。
4. 環の Material は、対数版へ変換できる URP の Shader で作ります。確かめ方は[対応シェーダーを確かめる](../01_QuickStart/supported-shaders.md)にあります。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 粒の位置を、カメラと無関係に決める | 固定の粒の場 | 近づいても離れても、同じ粒を見るので、表現が切り替わっても位置が飛ばない |
| 切り替えを画素の大きさで決める | 0.3〜1.5 画素、24〜40 画素 | 距離ではなく見かけの大きさで決めると、対数レンダリングでも、標準でも、同じ見え方になる |
| 重みの合計を 1 にする | 4 つの表現で | 切り替えの途中で、明るさや濃さが増えたり減ったりしない |
| 遠景の輪を細かく分割する | 192 × 48(CosmicScale の遠景の輪) | 大きな 1 枚の面は、三角形が少ないと、写像で被覆と深度が崩れる([トラブルシューティング(描画と照明)](../Support/Troubleshooting/rendering-and-lighting.md)) |
| 岩の立体の数を制限する | 1 台のカメラにつき 2,048 粒 | 超えた分は、同じ表面と照明の 2D の粒で描き続け、描画の容量を超えない |

## 結果

- 遠くから見ると、1 枚の輪です。
- 環へ近づくと、粒が現れ、さらに近づくと岩の形が見えます。切り替えの途中で、明るさが急に変わりません。
- F4 を押すと、距離に応じて、青紫、水色、黄、赤橙の順に色が変わります。

## 注意

- 自分で作る遠景の輪は、近づいても 1 枚の輪のままです。粒や岩へ切り替える部分は、デモ専用の部品で、このページの手順には含みません。
- 環の面に浅い角度で近づくと、固定の円環の三角形が、環の中の観察者の近くに頂点を持たないことがあります。デモは、近傍で同じ格子を観察者の中心の対数半径の配置に移して対処しています。自分で作るときは、観察者の近くの頂点を増やします。
- 環の影や、粒どうしの多重散乱は、完全には再現していません。遠景は、投影した円板を 32 点で積分する近似です。
- 実時間の fps の目安は、このページに載せません。測定の条件が環境で変わるためです。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [恒星の大きさを比べる](star-size-comparison.md)
- [日食を再現する](solar-eclipse.md)
- [天体カタログ](../02_UserGuide/celestial-catalog.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
