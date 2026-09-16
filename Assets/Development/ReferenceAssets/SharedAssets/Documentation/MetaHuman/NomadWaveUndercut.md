# MetaHuman — Nomad Wave Undercut（Unity導入メモ）

## 生成物

- `Assets/Development/ReferenceAssets/SharedAssets/Meshes/MetaHuman/NomadWaveUndercut/SK_FemaleHead_BA.fbx`
  - Unreal Engine 5.8から公式FBXエクスポーターで書き出した女性頭部のSkinned Mesh。
  - スケルトンとBlend Shapeを保持する設定でUnityへインポートする。
- `Assets/Development/ReferenceAssets/SharedAssets/Textures/MetaHuman/NomadWaveUndercut/`
  - 頭部法線マップと、ヘアの補助ノイズ／黒テクスチャ。
- `Assets/Development/ReferenceAssets/SharedAssets/Materials/MetaHuman/NomadWaveUndercut/M_FemaleHead_BA_URP.mat`
  - URP/Litを使用する頭部用マテリアル。
- `Assets/Development/ReferenceAssets/SharedAssets/Prefabs/MetaHuman/NomadWaveUndercut/MetaHuman_NomadWaveUndercut_Head.prefab`
  - シーンへ直接配置するための頭部Prefab。

## 制約

このFabパッケージに含まれていたのは頭部、頭部法線、Groomヘア、Unreal専用マテリアル群です。アルベド・ボディ・衣装・表情アニメーションは含まれていません。そのため、頭部マテリアルのBase Colorは中立の肌色を設定しています。完成した肌表現には、利用許諾済みのMetaHuman肌テクスチャを別途追加してBase Mapへ割り当ててください。

GroomヘアはUnrealのHair Strandsデータであり、この環境のバッチエクスポーターではAlembic書き出しが利用できませんでした。Unity標準はGroomを直接描画できないため、ヘアの利用にはカードメッシュ化またはAlembicを扱う追加ワークフローが必要です。頭部Prefab自体はヘアなしで使用できます。

## 再実行

販売版のUnityメニューには再生成・検証コマンドを登録しません。リポジトリ内部で再生成する場合は、Editor自動化から `MetaHumanUnityImporter.ImportOrRefresh()` を直接呼び出します。検証は同じ自動化から `MetaHumanUnityImporter.ValidateImportedAssets()` を呼び出します。
