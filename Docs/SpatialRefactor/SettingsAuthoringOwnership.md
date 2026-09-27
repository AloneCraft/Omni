# Radial設定のComponent転写契約

`RadialCamera.TryApplySettings(in RadialSettings)` が、設定値をCamera側のauthoringフィールドへ転写する処理を所有します。既存の公開 `RadialSettings.ApplyTo(RadialCamera)` はUnity null判定を維持した互換入口です。Scene View anchorはCameraのinternal入口を直接使用します。

## 所有する処理

Cameraは現在の同一GameObject上の `Camera.nearClipPlane` を `TryGetComponent` で読み、Cameraがない場合またはNearが正でない場合は `0.3f` を使います。floatからLogicalへの変換後、既存 `RadialSettings.TryScaleByLog2` で `-Log2ViewScale` を適用します。結果の正値条件は `!IsNegative && !IsZero` で判断します。Logical比較経路によるIL2CPP GCを避ける既存の理由を維持します。

導出に失敗した場合はfalseを返し、転写対象フィールドを書き換えません。成功時は次の順で値を転写します。

1. `mode = settings.Mode`
2. `autoRadialScale = false`
3. `octaveStep = settings.RadialScale`
4. `linearRadius = settings.LinearRadius`
5. `nearClip = logicalNear`
6. `farClip = settings.FarClip`

値は既存getterから取得します。Curve、Log2の演算順、Default値、serialized field、GUID、asmdefにはこの所有移動による変更はありません。`FromDriver` と公開互換入口はSettingsに残るため、SettingsからCameraへの型依存がなくなったとは扱いません。

## Scene View anchorの順序

`RadialGlobalEditorAnchor.Update` は、anchor確保とnull判定、位置とUnity Camera Nearの設定、`TryApplySettings` の順で実行し、最後に渡された `logicalNearClip` のraw値をDriverへ設定します。boolの戻り値を使わない既存の方針を維持します。Camera間のanchor所有単位は変更しません。

## 検証入口

- `run-editmode-tests:Omni.Editor.Manager.Tests.RadialSettingsTests`
- `run-editmode-tests:Omni.Editor.Manager.Tests.WarpCameraSelectionTests.SceneViewAnchors_AreIndependentPerRenderingCamera`
- `run-editmode-tests:Omni.Editor.Manager.Tests.OmniSmallScaleNavigationTests.InterleavedSceneRendering_UsesOwnNearAndPreservesGameCamera`
- `run-logical-projection-regression-test`

Settingsとanchorの試験は投影回帰gateに含まれないため、個別入口で実行します。試験日時・件数・実行名・限定した保証範囲は `History/20260927-SettingsAuthoring/Completion.md` に記録します。
