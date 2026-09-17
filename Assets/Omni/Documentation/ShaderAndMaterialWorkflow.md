# ShaderとMaterialの運用

## 標準URP Shader

OmniはUnity `6000.6.0f1`、URP `17.6.0`で生成・コンパイル・描画確認した標準Shaderを`Assets/Omni/Generated/StandardUrp`へ同梱します。利用者環境では`OmniShaderCatalog`が元Shaderの実参照を対応するOmni Shaderへ解決します。Import、Editor起動、Play、通常Buildは標準Shader生成器を実行しません。

対応対象はLit、Complex Lit、Simple Lit、Baked Lit、Unlit、Particle 3種、SpeedTree 7／7 Billboard／8、Terrain Lit閉包4種、Spatial Mapping 2種です。`RadialCameraMotionVectors.shader`も製品資産として収録検査されます。対応表にない標準URP Shaderは自動生成せず、事前解析で停止します。

`StandardUrp.manifest.json`には元パッケージ、版、元GUIDとlocal ID、依存ハッシュ、出力ハッシュ、生成器版、検証Pass、ライセンスを記録します。生成本文には日時や開発機の絶対パスを入れません。

## Materialの適用

ManagerでRadialレンダリングへ切り替えると、最初にロード済みSceneのRenderer、Terrain、Decal Projectorが参照するMaterialを変更せずに解析します。未対応、読取専用、Material Variant、競合が一件でもある場合は最初の`.mat`変更前に停止します。ダイアログで問題対象の明示除外を選んだ場合だけ、適用可能な集合を再解析して続行します。

通常適用はMaterialを複製せず、同じ`.mat`とRendererスロット参照を維持したままShaderを切り替えます。復元台帳は`Assets/OmniUserData/Mappings/MaterialShaderMappings.asset`へ保存します。Shader、TextureとScale／Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定／明示Render Queueを維持します。

再適用は無変更です。復元時、Omniが変更した値は現在値が適用直後と同じ場合だけ元へ戻します。適用後に利用者が変更した共通プロパティと、元Shaderでも意味を保てるKeyword、Pass、Queue設定は保持します。元Shader消失、台帳競合、意味を保持できない状態では変更前に停止します。

Material Variantとモデル内蔵／Packages配下のMaterialは直接変更しません。外部化や親Material変更は別の明示操作として扱ってください。

## 独自Shader、Shader Graph、VFX

独自ShaderLab／HLSLは`Assets/OmniUserData/Generated`へ生成します。事前解析だけでは生成せず、明示生成後にMaterial適用を再実行します。Forward、Depth、DepthNormals、ShadowCaster、MotionVectors、Picking、MetaとカスタムPassを個別に診断します。Shadow／Metaへ描画Cameraの変換を一律注入しません。

Shader Graphは既存Injector、VFXは専用出力変換とmanifestを使用します。生成物を手編集した場合は出力ハッシュ不一致として上書きを停止します。VFXの互換処理にはUnity 6000.6／VFX Graph 17.6向けの既存Reflection境界が残っています。新しい内部API依存は追加していません。

## 更新と削除

Omni更新前に`Assets/OmniUserData`をバージョン管理またはバックアップしてください。削除前はManagerでUnityレンダリングへ戻し、復元台帳が空であることを確認します。製品の`Generated/StandardUrp`を利用者環境で再生成する必要はありません。

