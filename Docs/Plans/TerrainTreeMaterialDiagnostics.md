# Terrain の木の Material 診断

試験48の候補は、既存の対数 Material に蓄積された Shader エラーがある場合、Shader Graph に限り同一内容の一時コピーの通常 URP Pass を検証する。元とコピーの診断は消去せず、検証不能・エラー・一時資産の削除失敗では停止する。[実描画48](../VerificationArtifacts/TerrainTree/20261106-mesh-lod-48/README.md)では、Terrain の木ありと距離外の差は標準近距離 5,747、対数近距離 4,547、共通巨大座標 4,547 画素。距離を戻した画像はいずれも閾値超の差０で、対数近距離と巨大座標は RGBA 全画素一致した。影は設定上有効だが、この試験は影だけを除く対照を撮影していないため影の実描画の合格には数えない。２つの PlayMode テストは合格し、入力は復元された。通常 Pass の実エラーを拒否する負例、LOD 遷移、影のみの比較、Player と配布受入は未了。

[影対照50](../VerificationArtifacts/TerrainTree/20261106-shadow-control-50/README.md)では木のあり／なしと影のあり／なしの差の差を測り、標準近距離 2,477、対数近距離と共通巨大座標が各1,415画素で木に依存する影の寄与を観測した。影を戻した画像は閾値超の差０で、入力を復元した。ただしこの fixture は TerrainLayer 未設定で、標準ではチェック柄、対数では暗い単色になり、標準対対数の RGB差 > 16 は69,689画素。別プロセス間の風時刻差もある。未設定時の標準代替表示と実 TerrainLayer を設定した地形を切り分けるまで Terrain 表面の表示は合格としない。通常 Pass の負例、LOD遷移、Player も未了。

[実 TerrainLayer 51](../VerificationArtifacts/TerrainTree/20261106-authored-layer-51/README.md)は Fantasy Kingdom の草地レイヤーと重み１を使用し、木・影の存在と距離変更からの復帰は確認できた。標準と対数の地面の明るさは依然異なり、RGB差 > 16 は木あり18,192画素、木なし18,227画素、最大差32 / 255。標準と対数は別プロセスなので風時刻や露出条件の影響を排除していない。対数近距離と巨大座標はRGBA全画素一致。次は同一プロセス・同時刻・同一 TerrainLayer と照明で、Material、ライト、影、霧と生成 Shader の値を記録し、原因候補を区別してから修正する。画像補正で差を隠さない。

## 2026-11-06 の候補照合

木３本の４条件画像で使った Core `3807bf…` と2026-11-06 の照合対象 source の描画関連７ファイルを[照合83](../../TestResults/SampleProjects/20261106-tree-candidate-source-audit-83/audit.json)したところ、投影・深度等６ファイルは一致したが `RadialLodGroupPresentation.cs` は異なる。差分には Terrain の生成 LOD 登録と評価の変更が含まれる。比較は７ファイルに限られ、生成 Shader や環境の一致は調べていない。したがって以前の４条件画像は2026-11-06 の照合対象 source 全体の受入証拠にはできず、照合時点の候補で再撮影が必要である。

一方、実 TerrainLayer [試験51](../VerificationArtifacts/TerrainTree/20261106-authored-layer-51/README.md)に使った Core `57942d…` では、同じ７ファイルすべてが2026-11-06 の照合対象 source と一致することを[照合84](../../TestResults/SampleProjects/20261106-terrain-candidate-source-audit-84/audit.json)した。試験51では Terrain の木を含む対数近距離と巨大座標の画像が一致したが、同じ試験で地面の明るさの差は残る。限定されたファイルの一致は全 Core・生成 Shader・Player の一致を示さない。

同じ候補アーカイブ全体の[パス照合86](../../TestResults/SampleProjects/20261106-terrain-package-source-audit-86/audit.json)では1,953ファイル中1,920が同じパス・内容で一致した。21ファイルは内容が異なり、12ファイルは同じ Core パスにない。同じパスにあるアーカイブ内 Runtime ファイルはすべて一致した。未発見12件には配布時の metadata と版別フォルダーへ移した６件が含まれ、[移動先との照合](../../TestResults/SampleProjects/20261106-terrain-package-source-audit-86/moved-files.json)では５件が一致し、固定機能変換器本体は変更済み。source 側に新規追加されたファイルや生成物はこの照合の対象外であり、照合時点の Core の再撮影・受入の代わりにはならない。
