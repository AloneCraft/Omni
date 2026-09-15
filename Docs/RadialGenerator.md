# Radial Shader Generator

## 目的

Radial Generatorは、Unity Shader、ShaderGraph、MaterialをOmni Radial描画へ接続します。変換後の見た目だけでなく、source asset、sidecar、manifest、Material参照、生成Shaderのpass契約を一貫して維持します。

## 正本と生成物

- source Shader、ShaderGraph、Material、Scene参照がauthoring正本です。
- generated Shader、sidecar、generated Materialは派生物です。派生物だけを直接修正する前に、generator、manifest、変換規約を確認します。
- 再生成後もGUID、Scene・Prefab参照、RenderQueue、Keywords、Pass、Propertiesを保持します。保持できない変換は成功扱いにしません。
- source解決、生成先、manifest、Material適用の責務を別々に扱い、片方の成功だけで全変換成功を主張しません。

## 命名契約

現行のRadial契約は次の識別子で構成します。

- global／instanced property: `_RadialGlobal_*`
- C#、HLSL、ShaderLabの関数・型・tag: `OmniRadial*`
- preprocessor macro: `OMNI_RADIAL_*`

旧名称の互換aliasを新たに追加しません。C#の`Shader.SetGlobal`、MaterialPropertyBlock、Shader宣言、generated asset、validator、test corpusは同じ命名契約を使います。

## 変換経路

1. sourceをShaderLabまたはShaderGraphとして分類します。
2. 対象SubShader、Pass、vertex／fragment接続、include、Propertyを構文上の境界で検査します。
3. HLSL rewriteとRadial injectを適用し、必要なsidecarとmanifest情報を生成します。
4. validatorとcorpusで、生成物が必要なpass、property、tag、深度・照明契約を持つことを検査します。
5. Materialを適用するときは、既存参照、Preview／DontSave、Scene外asset、BRG所有状態を区別します。

ShaderGraphは専用の変換・harness経路で扱います。vertex warpへ接続できないGraph、fullscreen用途、対応外pass、必要なPropertyやincludeを安全に解決できないassetは、黙って通常の成功結果へ混ぜません。

## 描画・深度・照明

Color、Depth、Picking、境界の投影は同じ空間契約を満たします。`HlslRadialDepthRewrite`と`RadialInject.hlsl`の出力は、対応するLit passで整合していなければなりません。Physical Lighting Dataを注入できないLit経路はFail Closedです。ShadowCaster、Meta、GBuffer、MotionVectors、特殊Graphなどは、対応範囲をvalidatorと現行テストで確認してから扱います。

## 検証

Generator変更時は、対応するcorpus、sidecar materializer、ShaderGraph harness、Terrain shader closure、命名契約、Material収集テストを選びます。実行入口と結果の扱いは [Verification.md](Verification.md) を参照してください。生成物が存在すること、文字列置換が成功すること、画像が背景だけで一致することは、変換契約の十分な証拠ではありません。
