# Third-Party Notices

Omni の本体パッケージに同梱される第三者提供物の通知です。

## Unity Technologies

次の資産にはUnity Technologiesが提供するUnityまたはUniversal Render Pipelineのサンプルを利用しています。

- Coreパッケージの `VersionedUrp~` は、Unity TechnologiesのURPから変換したShader、Shader Graph、HLSLを含みます。元のパッケージ版は互換性manifestに、各パッケージのライセンスと第三者表示は同フォルダの `Notices` に収録しています。これらの派生物と、Legacy経路でプロジェクトの `Assets/Radial` に生成する派生物にはUnity Companion Licenseが適用されます。
- `Runtime/Sharders` の次の共通Shaderも、URPのコードを元に変更した部分を含みます。`RadialShadowCasterPass.hlsl`、`RadialObjectMotionVectors.hlsl`、`RadialCameraMotionVectors.shader`、`RadialGlobalLit.shader`、`RadialTerrainGrass.shader`。ライセンスは`Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md`に収録しています。
- 3Dの文字の対数用Shader（`Runtime/Sharders/RadialForwardText.shader`と`RadialForwardText.hlsl`）は、`com.unity.ugui`のTextMesh Proの距離場Shaderを改変したものです。ライセンスは`Documentation/Licenses/com.unity.ugui-LICENSE.md`に収録しています。
- `Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss`

Copyright © Unity Technologies ApS.

これらはUnity依存プロジェクト向けのUnity Companion Licenseに従います。

<https://unity.com/legal/licenses/unity-companion-license>

明示的な定めがある場合を除き、対象ソフトウェアは無保証で提供されます。利用条件の全文は上記ライセンスを確認してください。
