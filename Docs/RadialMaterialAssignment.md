# Renderer.sharedMaterial への直接代入の罠

Omni管理下のシーンで、コードから`Renderer.sharedMaterial`（または`sharedMaterials`）へ
**生のMaterial参照を直接代入するコード**を書くときの注意点。`CreateSphere<TState>`
（`Assets/Scripts/CreateShpere.cs`）が実際にこれで壊れた記録。

---

## 何が起きたか

| 症状 | 実際の原因 | 教訓 |
|---|---|---|
| `CameraCombinationVerification`シーンで、対数レンダリング中に特定のグループの球だけが消える。平行投影に切り替えると見える | `CreateSphere<TState>.Regenerate()`が、球を再生成するたびにInspectorで指定した**生の（Radial変換前の）Material参照**を`renderer.sharedMaterial`へ無条件に書き込んでいた。過去に「放射を適用」で変換したはずのマテリアルが、`[ExecuteAlways]`経由の再生成（シーン読込・スクリプト再コンパイル・Inspector編集のたびに発火）のたびに巻き戻っていた | 「対数レンダリングのバグ」に見える症状の実体が、Omniシステムの外側（コンシューマー側のコード）にあるケースがある。まず`shader`名（`Omni/Radial/...`か`Universal Render Pipeline/Lit`か）を確認すべきだった |

`RadialGlobalRenderSystem`側は**この状況を正しく検知して対処していた**——バグではなく設計通り。
`ApplyLogicalMaterialCompatibility`（`Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs`）が、
「LogicalTransform配下なのに非Radialマテリアル」という組み合わせを検出すると、透視投影カメラで
描画する瞬間だけ`renderer.forceRenderingOff = true`にして隠す（誤った位置で描くより消す方が
安全、という安全機構）。描画完了直後に自動で`false`へ戻すため、事後にInspectorや
`Renderer.GetPropertyBlock`をダンプしても`forceRenderingOff`は`False`に見える——原因究明が
遅れた最大の要因はここ。平行投影では恒等ワープ扱い（`identity=true`）になりこの機構自体が
発動しないため、平行投影でだけ見える、という手がかりから逆算する必要があった。

---

## 何に気をつければいいか

**Omni管理下のシーンで動的にRendererを生成・再生成するコードは、`sharedMaterial`へ生の
Material参照を直接代入してはいけない。** 必ずRadial変換済みの版が存在するか確認し、あれば
そちらを使うこと。

```csharp
#if UNITY_EDITOR
private static Material ResolveRadialMaterialIfAvailable(Material material)
{
    if (material == null) return null;

    string srcPath = AssetDatabase.GetAssetPath(material);
    if (string.IsNullOrEmpty(srcPath) ||
        Omni.Converter.RadialSourceResolver.IsGeneratedPath(srcPath))
    {
        return material; // アセット化されていない、または既にRadial版そのもの
    }

    string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniMaterialOutputPath(material);
    Material radialMaterial = string.IsNullOrEmpty(omniPath)
        ? null : AssetDatabase.LoadAssetAtPath<Material>(omniPath);
    return radialMaterial != null ? radialMaterial : material;
}
#endif
```

（実装は`Assets/Scripts/CreateShpere.cs`の`ResolveRadialMaterialIfAvailable`を参照。
`Omni.Converter`はEditor専用アセンブリなので、Player向けにもコンパイルされるスクリプトでは
`#if UNITY_EDITOR`で必ず囲む。）

「現在のシーンがRadialモードかどうか」で分岐する必要は**ない**。生成Radialマテリアルは
恒等ワープ時（RadialCameraを持たないカメラ・平行投影カメラ・ワープ無効時）には実座標へ
そのままフォールバックするため、元マテリアルと見た目が一致する。したがって**存在するなら
常にRadial版を優先して安全**。

### この罠を踏みやすい場所の見分け方

- `[ExecuteAlways]`や`OnValidate`/`OnEnable`から自動的に呼ばれる、Rendererを生成・再生成する
  コード（シーン読込・スクリプト再コンパイルのたびに繰り返し実行される）
- `GameObject.CreatePrimitive`や`Instantiate`直後に`renderer.sharedMaterial = X`を書くコード
- prefabやScriptableObjectにMaterial参照をキャッシュし、それをそのままRendererへ流し込む経路

`grep -rn "\.sharedMaterial\s*=\|\.sharedMaterials\s*=" --include=*.cs Assets/` で、
`Assets/Omni/Converter/`・`Assets/Omni/Editor/Manager/`（Omniの適用/検証エンジン自身）以外に
ヒットするコードは、この罠を踏んでいないか確認すること。

---

## 見えている症状からの逆引き

「対数レンダリングにするとRendererが消える／変な位置に描かれる」系の不具合を調査するときは、
まず対象のRendererの`shader.name`を確認する。`Omni/Radial/...`で始まっていなければ、
ワープ計算そのものより先に「なぜRadial変換済みマテリアルを参照していないのか」（＝この文書の
話）を疑うこと。逆に`Omni/Radial/...`であれば、`Omni.Rendering.Radial.DrawTransform`/`_RadialGlobal_*`の値を疑う
（`RadialGenerator_v3.md`・`RadialComparisonDisplay.md`側の話）。
