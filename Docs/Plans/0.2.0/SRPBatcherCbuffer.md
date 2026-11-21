# RENDER-SRPB-001: SRP Batcher互換 cbuffer配置

## 状態

原因特定済み。製品0.1.0では対応しません。0.2.0で生成器を修正します。

## 症状

同じRadial Shaderの非DOTS版をEditorセッション内で再ロードした後、Entities GraphicsまたはBRGが次の理由で描画を拒否します。

```text
A BatchDrawCommand is using a pass ... not SRP Batcher compatible.
Material property is found in another cbuffer than UnityPerMaterial
(_RadialGlobal_RadialScale)
```

再起動後は発生しない場合がありますが、修正ではなく環境状態の切り分けを隠すための手段として扱いません。

## 原因

`RadialInject.hlsl`が非DOTS版で `_RadialGlobal_*`を独自の`RadialGlobalPerMaterial` cbufferへ宣言しています。SRP Batcherは同じ `UnityPerMaterial` cbufferに配置された一致するproperty layoutを要求します。

実験では、`ParticlesUnlit`だけ `_RadialGlobal_*`を`UnityPerMaterial`へ移すと、再取り込み後のエラーが消えました。残る5件はBakedLit、ComplexLit、SimpleLit、ParticlesLit、ParticlesSimpleLitでした。

## 修正方針

1. 各入力HLSLへ版別の生成規則を適用し、`CBUFFER_START(UnityPerMaterial)`の末尾へ`_RadialGlobal_*`を追加します。
2. `_Omni...`等の識別マクロを定義し、`RadialInject.hlsl`が独自cbufferとsidecar用static constを生成しないようにします。
3. `_RadialGlobal_*`の宣言とマクロの組み合わせを検査し、宣言がない、重複する、または回復不能な場合はFail Closedにします。
4. ShadowCaster、Metaを含む全Passへ同じ規則を適用します。
5. Shader内にcbufferを直接持つSpatial Mapping等もShader patcher側で同じlayout契約へ揃えます。

## 対象資産

- 製品17 Shader（2Dの5組を除く）
- goldens
- BRG sidecar
- 購入者生成Shader
- ShaderPatcher Corpus

## 受入条件

- 非DOTS版を使う同一EditorセッションでBRG拒否が0件です。
- マゼンタ画素が0件です。
- `ShaderPatcherCorpus`、`HlslSidecarMaterializer`、BRG Resident、Logical Projection、Camera組合せ、DOTSサンプルの各Gateが合格します。
- 同じ実行セッションにおける再取り込み、Shader再インポート、Entities Graphics経路を確認します。

## Guardrail

エラー抑制、Error Pause解除、Editor再起動を修正として扱いません。DOTSサンプルの読みやすさだけのために、EG経路へ成功を読み替えません。
