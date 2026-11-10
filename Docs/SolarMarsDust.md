# 火星の砂塵VFX

SolarSystemの火星近景へ薄い局所砂塵を加える。気象の実測再現・大気の体積散乱ではない。惑星間移動や他の惑星では表示しない。

## 構成と設定

- `SolarMarsDust`はSolarSystem Surfaceに置く。参照は同じSceneのDirector、Surface、専用VFX Graph。
- `SolarDustParticles`は実行時のMars dustに置く。Game Cameraとの位置差、逆回転、scale除算をLogicalで行い、最後にfloatの局所観測位置を渡す。
- 通常は1単位=500m。VFXの幅は2単位=1km、高さ0.16単位=80m、容量2048粒子。既定の局所風速(0.006,0,0.001)は約(3,0,0.5)m/s。濃さは1粒子あたり0.035。
- アンカーは地形の高さが既知の火星上へ固定し、天体の暦の位置・自転に追従する。直径で拡大した天体meshの子にはしない。局所粒子をカメラへ貼り付けない。
- 公開設定はInspectorのVFX資産、濃さ、局所風速、1単位あたりメートル数。通常の探索UIへ巨大化操作を混ぜない。

## 再生成と検証

`Window > Omni Development > Menu Inventory` の `Author Mars Dust` は、専用Graph・柔らかな粒子テクスチャを生成し、既存SolarSystemへ参照だけを増分配線する。共通VGやScene全体のprepareを実行しない。再生成時も既存GUIDを維持する。実行前はPlay停止・全Scene保存済み・共有Editorの所有を確認する。

`Menu Inventory` の `Capture Dust Scale Comparison` は `SolarDustScaleCapture.Start(output)` を使う。開発用の `Assets/Omni/Development/Scenes/SolarDustScale/SolarDustScale.unity` で、500/500000/500000000m単位を原点と1e20mで比較する。製品デモのScene一覧には含めない。固定seed・同じ局所カメラ・同じシミュレーション時刻で各4秒を記録し、終了時は元のScene構成へ戻す。出力は空のTestResults/SolarSystem配下に限る。

描画粒子数と画像中の寄与を先に確認する。背景一致だけで巨大化成功と判定しない。最終受入には通常火星の実映像、地形遮蔽、離脱・再接近、再Play、Scene復元と回帰XMLを含める。
