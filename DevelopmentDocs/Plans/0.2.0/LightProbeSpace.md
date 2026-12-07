# LIGHT-PROBE-SPACE-001: Light Probe空間変換

## 状態

0.1.0ではLegacy描画経路のProbe参照位置を修正済みです。対数に対応した焼成空間と、全描画経路への統合は0.2.0で行います。

## 0.1.0で確定した修正

Legacyの共有保守Boundsを適用すると、Probe anchorのないRendererの参照位置が物体本来のBounds中心ではなく原点へ移る問題を確認しました。

`RadialRendererBoundsRegistry.TryApplySharedFailOpen`が、Camera領域を包みつつ適用前の中心を保持するよう修正し、固定テスト`SharedFailOpenBounds_KeepAuthoringCenterForLightProbeSampling`を追加しています。

限界として、動く物体の中心は適用時のまま更新しません。Cameraごとの精密経路は対象外です。

## 0.2.0で行う範囲

次を対数対応の焼成空間へ統合します。

- 独立したLight Probe焼成空間、またはUnityの焼成空間とのアダプター
- Legacy描画経路の焼成空間への写像
- `SkinnedMeshRenderer`
- Light Probe Proxy Volume
- Scene BRGの補間sample位置
- BRGとLegacyで異なるProbe参照位置の統合
- 表示Rootを焼成空間から移動したSceneの対応
- Terminalで消えたLight Probe空間契約の復旧判断

## 現状

- Scene BRGのMeshRendererだけがRadialのLight Probe補間変換へ入っています。
- LegacyのRendererと`SkinnedMeshRenderer`には入っていません。
- Light Probe Proxy Volumeは未対応です。
- probe anchorがないScene BRGでは、sample位置が物体pivotになり、Unity標準のBounds中心と一致しません。

## 設計原則

- Logicalの焼成位置とUnity表示位置を混在させません。
- 焼成時、補間時、表示時の座標空間を明示します。
- 0.1.0修正と異なる経路へ、暗黙のFallbackを出しません。
- 移動したRootと焼成空間が一致しない場合は検査または明示的な制限へ分離します。

## 受入条件

- Legacy、Scene BRG、SkinnedMeshRenderer、Light Probe Proxy Volumeを対象ごとに確認します。
- StandardとOmniの同じ焼成配置・視点で、Light Probeの画素差と補間値を比較します。
- 表示Rootの移動、Scene Reload、複数Camera、動く物体を単独で確認します。
- 対応できない経路は変換を続けず、理由と制限を記録します。
