# Core のリフレクションを公開 API へ置き換える調査と計画

調査日: 2026-12-24。対象: `Assets/Omni/Core`(ブランチ `0.1.0`)。1〜6 節は変更前の調査です。製品のコードは 7 節の段階 1 と 2 まで変えました。今の状態は 7.6 節にあります。

関連: [Asset Store への提出](AssetStoreSubmission.md)

書き方の決まり:

- **事実** = ソース、DLL、計測、公式の文書で確かめたこと。
- **推測** = まだ確かめていないこと。表の中では「未確認」と書きます。
- 「非公開」= `internal` か `private`。型が非公開なら、中のメンバーが `public` でも非公開として扱います。

## 1. 結論

1. **全部は公開 API へ置き換えられません。** Unity の非公開 API を使うファイルは 28 個です。大半は、公開 API、自前の実装、開発用フォルダーへの移動で外せる見込みです。
2. **公開の代わりが見つからないものは 5 種類です。** VFX Graph の取り込みへの割り込み(C2)、標準飛行の例外の回避(F5)、右ドラッグ中のメニュー予約の取り消し(F7)、固定した Hierarchy の判定(E5)、古い Shader Graph の自動変換(C1)です。このうち機能の損失が大きいのは C2 だけです。C2 は、VFX の写しを作る方式を試作し、多くの種類で今と同じ絵になりました。配るデモの VFX 4 個も、ほぼ同じ絵です(6.4 節)。残りは、作り方を変えるか、小さな不便を受け入れれば外せます。
3. **製品の Player に入るのは 4 ファイル・4 種類です。** うち Unity(URP)の非公開が 2 つ、第三者パッケージの非公開が 2 つです。
4. **審査の条件に例外の記載はありません。** 「残して説明する」は、通る保証がない選択肢です。
5. **すすめる方針**: Asset Store 版の Core から Unity の非公開 API をなくします。代わりのない機能は、作り直すか、外します(8 節)。対数の VFX(C2)は、写しを作る方式で作り直すと決まりました(2026-12-24、8 節)。

## 2. 審査の条件

**事実**([Submission Guidelines](https://assetstore.unity.com/publishing/submission-guidelines)、最終更新 2026-10-23、2026-12-24 に確認):

> 2.5.g "Offerings must not use Unity Editor internal APIs discovered through reflection or similar mechanisms."

- この項に、例外や「説明すればよい」という但し書きはありません。
- 内部 API に触れる項は、これだけです。

**解釈(推測)**:

| 対象 | 2.5.g に当たるか |
| --- | --- |
| `UnityEditor` の非公開 | 当たる |
| URP・Shader Graph・VFX Graph の Editor 側の非公開 | 当たると見るのが安全 |
| URP の実行時の非公開(デカールなど) | 文面は「Unity Editor internal APIs」。審査者の判断しだい |
| 第三者パッケージの非公開 | 文面の対象外と読める。ただし相手の更新で壊れる |
| Omni 自身・公開の型を名前で探す処理 | 当たらない |
| `SerializedObject` で `m_…` を読む処理 | 「similar mechanisms」に入るか不明 |
| `InternalsVisibleTo` が許す名前をまねて非公開に触る方法 | 同じ条件を避ける細工になる。**採らない** |

## 3. 数え直した結果

コンパイル済みの DLL の命令(IL)から、リフレクションの呼び出しを全部拾いました。文字列の検索と違い、別名や改行で漏れません。

| 数え方 | 件数 |
| --- | --- |
| リフレクションを使うファイル | 43 |
| 相手の型やメンバーを探す行(以下「取得行」) | 160 |
| 呼び出しの総数(取得、読み書き、実行、確認を含む) | 371 |

最初の見積もりの「32 ファイル・53 か所」より多くなります。

### 相手ごとの内訳

| 分類 | ファイル | 取得行 |
| --- | --- | --- |
| A. Unity・URP・Shader Graph・VFX Graph の非公開 | 28 | 136 |
| B. 第三者パッケージの非公開 | 3 | 3 |
| C. Omni 自身、または公開の型 | 12 | 21 |

取得行はファイル単位で分類しました。A の中にも、公開メンバーや自前のメソッドを取る行が少し混ざります。

### 場所ごとの内訳(A と B)

| 場所 | ファイル | 取得行 |
| --- | --- | --- |
| 実行時(Player に入る) | 4 | 13 |
| `Runtime` にあるがエディタ専用(`OmniL10n`) | 1 | 2 |
| エディタの製品機能 | 18 | 64 |
| 診断(`Editor/Diagnostics`) | 4 | 17 |
| コンバーター(`Converter`) | 4 | 43 |

### 使っていないもの

- `AccessTools`、`UnsafeAccessor`、`IgnoresAccessChecksTo`、`.asmref` による割り込みはありません。
- `InternalsVisibleTo` は、Omni 自身のアセンブリの間だけです。
- `DynamicMethod`(実行中にコードを作る仕組み)は `OmniCameraFlyModeContextGuard` に 1 つあります。

### リフレクションではないが、近いもの

- `SerializedObject` で Unity の `m_…` という保存用の名前を読み書きする処理が、9 ファイル・26 行あります。公開 API ですが、名前は公開の約束ではありません。
- `user32.dll` を直接呼ぶ診断が 4 ファイルあります。

### 取り込まれない写し

`OmniShaderGraphLegacyUpgrader.cs` は、`Editor/VersionedConversion/ConverterSources~` と `VersionedUrp~` の下にも写しがあります。直すときは、生成の元と全部の写しをそろえます。

## 4. 1 か所ごとの表

- 対応版の欄: 特に書かない限り、置き換え先は 6000.6.12f1 と 6000.7.1f1 の**両方にあること**を DLL で確かめました。
- 作業量: 小 = 1 ファイルと近い試験。中 = 数ファイルと操作か描画の試験。大 = 作り直しと広い回帰試験。
- 危険 = 直したときに今の動きが壊れる危険。

### 4.1 実行時

| 番号 | 場所 | 相手(公開性) | 目的 | 失敗したとき | 頻度 |
| --- | --- | --- | --- | --- | --- |
| R1 | [OmniDecalEntityGuard.cs:29-49](../../../Assets/Omni/Core/Runtime/Render/OmniDecalEntityGuard.cs:29) | URP `DecalRendererFeature.sharedDecalEntityManager`、`DecalEntityManager.entityChunks`、`DecalProjector.decalEntity`、`SharedDecalEntityManager.OnDecalAdd` など 10 件(非公開) | URP がデカールの登録先を作り直すと、古い番号が残って一部のデカールが消える。その不具合を直す | 何もしない。デカールが欠けることがある | 毎描画と、カメラごと |
| R2 | [StandardBrgOverrideScope.cs:173](../../../Assets/Omni/Core/Runtime/Render/StandardBrgOverrideScope.cs:173) | URP `RenderObjects.renderObjectsPass`(`private`) | Render Objects の上書き材質を、一括描画(BRG)用の複製へ差し替える | 一括描画をやめて従来の描画へ戻し、エラーを出す | 差し替えは設定の変更時。確認はカメラごと(BRG と上書きの両方があるとき) |
| R3 | [OmniVolumetricFogResources.cs:18](../../../Assets/Omni/Core/Runtime/Render/OmniVolumetricFogResources.cs:18) | CQF Volumetric Fog 0.5.91 の `volumetricFogMaterial`(第三者・`private`) | 霧の材質のシェーダーを対数用へ替える | 何もしない。霧の距離が合わない | カメラごと(接続時だけ) |
| R4 | [RadialWaterSurfaceBinding.cs:38](../../../Assets/Omni/Core/Runtime/RadialWaterSurfaceBinding.cs:38) | URP Water System 3.0.0 の `_waterMaterial`(第三者・`private`) | 水面の材質を対数用の複製へ替える | 例外を出す | 部品の有効化と無効化のとき |

| 番号 | 置き換え先 | 置き換えられないときの案と、利用者への影響 | 作業量 | 危険 |
| --- | --- | --- | --- | --- |
| R1 | **案 A**: 公開の `UniversalRenderPipelineAsset.GetRenderer` などで描画器の作り直しを見つけ、有効な `DecalProjector` を全部 `enabled = false` にしてから全部 `true` に戻す。**案 B**: Omni の `ScriptableRendererFeature` が隠した `DecalRendererFeature` を持ち、登録先を破棄させない | 案 A は、作り直しの直後の 1 フレームだけ欠ける可能性がある。案 B は、利用者の Renderer Data に Omni の機能を足す必要がある。Unity への不具合の報告も並行して行う | 中 | 中 |
| R2 | 公開の `settings.overrideMaterial` を一時的に複製へ替え、公開の `Create()` を呼び、すぐ元へ戻す。毎カメラの確認は、描画器の実体の比較に替える | URP や他のツールが `Create()` を呼び直した場合を、今より見つけにくい。`OnValidate` などの再作成への対策が要る | 中 | 中 |
| R3 | 公開の `Resources.FindObjectsOfTypeAll<Material>()` で、元のシェーダーを使う非表示の材質を 1 回だけ探す(未確認)。または、作者に材質の公開を頼む | 外す場合、この霧への対応がなくなる。2.5.g の文面の対象外と読めるので、残す選択もある | 小 | 中 |
| R4 | R3 と同じ | 外す場合、この水面への対応がなくなる。残す選択もある | 小 | 中 |

[OmniL10n.cs:120](../../../Assets/Omni/Core/Runtime/Localization/OmniL10n.cs:120) は `Runtime` にありますが、`#if UNITY_EDITOR` の中なので Player には入りません(E1)。

### 4.2 エディタ: 描画や入力のたびに通るもの

| 番号 | 場所 | 相手(公開性) | 目的 | 失敗したとき | 頻度 |
| --- | --- | --- | --- | --- | --- |
| F1 | [OmniSsaoResourceAdapter.cs:151-204](../../../Assets/Omni/Core/Editor/Build/OmniSsaoResourceAdapter.cs:151) | URP `ScreenSpaceAmbientOcclusionCoreResources`(非公開の型)、`ScreenSpaceAmbientOcclusion.m_RasterizationShader` など(`private`) | SSAO を対数用のシェーダーへつなぐ | 接続しない。エラーを出す | 毎描画。**接続していないプロジェクトでも、設定の取得が毎回走る** |
| F2 | [OmniNativeFlightStepBridge.cs:29-35](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniNativeFlightStepBridge.cs:29) | `SceneView.m_SceneViewMotion`、`SceneViewMotion.cameraSpeed`、`SceneNavigationInput.s_Timer`、`SceneView.onGUIEnded`(非公開) | 標準飛行が進んだ量を読み、精密な座標へ写す | Unity の標準飛行に任せる | Scene View のイベントごと(標準飛行の経路のとき) |
| F3 | [OmniSceneNavigationInputBridge.cs:100-129](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationInputBridge.cs:100) | `SceneNavigationInput.currentInputVector`(型が非公開) | 移動キーの向きを読む | 標準飛行へ戻す | 飛行中のイベントごと |
| F4 | [OmniNativeFlySuppressor.cs:256,296](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniNativeFlySuppressor.cs:256) | `SceneView.CameraSettings.m_Speed` など(`private`) | 標準の移動を 0 にし、二重に動くのを防ぐ | 何もしない。二重に動く | 飛行中のイベントごと |
| F5 | [OmniCameraFlyModeContextGuard.cs:816-952](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniCameraFlyModeContextGuard.cs:816) | `SceneViewMotion.s_CameraFlyModeContext`、`Trigger.m_ActiveClutches`、`beforeShortcutInvoked` など(非公開) | 右ボタンを先に離したときの、Unity 側の例外を防ぐ | 警告を出し、この保護だけ止める | Scene View のイベントごと、Editor の更新ごと |
| F6 | [OmniSceneViewMotionBridge.cs:113,122](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneViewMotionBridge.cs:113) | `SceneView.UpdateOrientationGizmos()`、`viewIsLockedToObject`(`internal`) | 視線の回転中に、方位の表示と追従の状態を合わせる | 方位の表示が遅れる。追従が残る | 右ドラッグ中 |
| F7 | [OmniSceneMenuShortcut.cs:16-47](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneMenuShortcut.cs:16) | `ShortcutIntegration`、`Trigger.m_ActiveMouseActionEntry`、`ResetActiveMouseActionEntry()`(非公開) | 右ドラッグの後に、メニューが開くのを防ぐ | 警告を 1 回出す。メニューが開く | 右ドラッグ中 |
| F8 | [SceneViewViewportController.cs:293](../../../Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs:293) | `AnnotationUtility.showSelectionOutline`(型が非公開) | 対数表示とずれる標準の選択枠を、一時的に消す | 標準の枠が残る | 抑えている間、画面の配置の計算ごと |

| 番号 | 置き換え先 | 置き換えられないときの案と、利用者への影響 | 作業量 | 危険 |
| --- | --- | --- | --- | --- |
| F1 | 公開の `EditorGraphicsSettings.GetRenderPipelineSettingsFromInterface<T>()` と `SerializedObject` で設定を替え、機能を複製か新規で作り直す。公開の `Dispose()` と `Create()` だけでは、既にある機能に反映されない(6.3 で確認) | `m_RasterizationShader` という保存名に頼る点は残る | 中 | 中 |
| F2 | 公開の `SceneView.pivot` と `rotation` の、前後の差から進んだ量を求める(未確認)。または F3・F4 と一緒に、飛行を全部 Omni で動かす | 遠い座標では `pivot` が `float` のため、小さい移動が丸められる。自前の飛行へ寄せるほうが安全 | 大 | 大 |
| F3 | Omni がすでに持つキーの記録(`ObserveHeldInput`)に一本化する。割り当てを変えた利用者には、公開の `ShortcutManager.instance.GetShortcutBinding(id)` で対応する | キーを取りこぼしたときの見つけ方を、Omni 側で持つ必要がある | 中 | 中 |
| F4 | 公開の `speedMin`・`speedMax`・`speed` を最小にし、`accelerationEnabled` を切る。後で元へ戻す | 公開 API の下限は 0.0001 で、完全な 0 にはできない。わずかに動く分を Omni が吸収する。強制終了時に設定が残る対策も要る | 中 | 大 |
| F5 | **公開の代わりなし。** 6000.7.1f1 のコードも、同じ場所で空の参照を確かめていない(コードで確認。例外の再現は未実施) | 外すと、右ボタンを先に離したときに Unity の例外が Console に出る可能性がある。入力の値は例外の前に戻るので、キーは残らないと読める(未確認)。Unity へ報告する | 小(外す) | 中 |
| F6 | 視線の適用を、公開の `SceneView.LookAt…` か `rotation` の設定に寄せる。方位の表示は次の描画で追いつく見込み(未確認) | 外すと、回転中に方位の表示が遅れる | 小 | 小 |
| F7 | **そのままの代わりなし。** 右ボタンの押し下げを先に使い切る案は、既存の注記に「メニューが開く」とあり、単純には使えない | 公開の `RebindShortcut` は利用者の設定を変えるので、勝手には行わない。代わりに、仮想の視線操作を別のボタンか修飾キーへ移す | 中 | 中 |
| F8 | 公開の `Unsupported.GetSerializedAssetInterfaceSingleton("AnnotationManager")` と `SerializedObject` で、今と同じ設定(`m_ShowSelectionOutline`)を読み書きする。`EditorUtility.SetSelectedRenderState` では枠が消えないと、実験で分かった(7.7 節) | 保存名が変わると、枠を消せなくなる。その場合は標準の枠が残るだけで、例外は出ない | 中 | 中 |

F2〜F7 は、「Unity の標準飛行と Omni の飛行を同時に動かす」作りから生まれています。1 つずつ替えるより、**右ボタンの飛行を Omni だけで動かす形**へまとめて作り直すほうが、整合を保ちやすいです(推測)。

### 4.3 エディタ: 操作時、読み込み時、ビルド時

| 番号 | 場所 | 相手(公開性) | 目的 / 失敗したとき | 頻度 |
| --- | --- | --- | --- | --- |
| E1 | [OmniL10n.cs:120](../../../Assets/Omni/Core/Runtime/Localization/OmniL10n.cs:120) | `LocalizationDatabase.currentEditorLanguage`(型が非公開) | Editor の表示言語を読む / OS の言語を使う | 読み込み時に 1 回 |
| E2 | [LinearReferenceMeshRenderer.cs:627](../../../Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs:627) | `Selection.SetSelectionWithActiveObject`(`internal`) | 複数選択と主対象を同時に決める / `Selection.objects` だけ設定 | 選択の操作時 |
| E3 | [OmniPickCycle.cs:15](../../../Assets/Omni/Core/Editor/Overlay/OmniPickCycle.cs:15) | `HandleUtility.FindSelectionBaseForPicking`(`internal`) | クリックで選ぶ親を求める / 親をたどらない | クリック時 |
| E4 | [OmniSceneOverlay.cs:81](../../../Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs:81) | `Overlay.m_Displayed`(`private`) | 一時的な非表示と、利用者が消した状態を分ける / 公開の `displayed` を使う | 作成時と、表示の切り替え時 |
| E5 | [OmniHierarchySelectionSynchronizer.cs:223](../../../Assets/Omni/Core/Editor/SceneViewNavigation/OmniHierarchySelectionSynchronizer.cs:223) | `HierarchyWindow.IsLocked`(`internal`) | 固定された窓の選択を動かさない / 同期をやめて知らせる | 選択の変更時、窓ごと |
| E6 | [TransformReadOnlyEditor.cs:23](../../../Assets/Omni/Core/Editor/Logical/TransformReadOnlyEditor.cs:23) | `TransformInspector`(非公開の型) | 標準の Transform 表示を、編集できない形で出す / エラーの欄を出す | Inspector を開くとき |
| E7 | [OmniFullScreenFogAdapter.cs:135,144](../../../Assets/Omni/Core/Editor/Manager/OmniFullScreenFogAdapter.cs:135) | `ShaderGraphImporter.GetShaderText`、`AssetCollection`(非公開) | Shader Graph から文字列のシェーダーを得る / 例外 | 変換時 |
| E8 | [OmniScreenSpaceShadowsAdapter.cs:42,49](../../../Assets/Omni/Core/Editor/Build/OmniScreenSpaceShadowsAdapter.cs:42) | URP `ScreenSpaceShadows`(非公開の型)の `m_Shader` | 相手の形を確かめる / 接続しない | 切り替え時、ビルド時 |
| E9 | [OmniVirtualShadowVariantsBuildScope.cs:66](../../../Assets/Omni/Core/Editor/Build/OmniVirtualShadowVariantsBuildScope.cs:66) | 同上 | 必要なシェーダーの組み合わせを残す / ビルドを止める | ビルド時 |
| E10 | [OmniProfilerCaptureSession.cs:449](../../../Assets/Omni/Core/Editor/Manager/Performance/OmniProfilerCaptureSession.cs:449) | `ProfilerDriver.SetMaxFrameHistoryLength`(`internal`) | 記録するフレーム数を増やす / 何もしない | 計測の開始と終了 |
| E11 | [OmniVolumetricFogAdapter.cs:43](../../../Assets/Omni/Core/Editor/Manager/OmniVolumetricFogAdapter.cs:43) | CQF の `volumetricFogMaterial`(第三者) | 相手の形を確かめる / 例外 | 切り替え時 |

| 番号 | 置き換え先 | 置き換えられないときの案と、利用者への影響 | 作業量 | 危険 |
| --- | --- | --- | --- | --- |
| E1 | OS の言語(`Application.systemLanguage`)と、Omni の言語の設定 | Editor と OS の言語が違う人は、最初に 1 回選ぶ | 小 | 小 |
| E2 | 主対象を先頭にした `Selection.objects`(6.3 で確認)。`Selection.SetActiveObjectWithContext` は、選択が 1 件に減るので使えない | 選択の並び順が変わる可能性がある | 小 | 中 |
| E3 | 公開の `PrefabUtility` と `[SelectionBase]` 属性で、同じ規則を自前で書く。元の処理は約 50 行で、使う部品はほぼ公開 | 規則が Unity の更新とずれる可能性がある。両方の版で結果を比べる試験を足す | 小 | 小 |
| E4 | 公開の `displayed` をそのまま使う | なし。一時的に消す処理(`SetForceHidden`)を呼ぶのは、両方の版とも方位の表示だけで、Omni の重ね表示には掛からない(コードで確認) | 小 | 中 |
| E5 | 公開の代わりは見つからない。固定の区別をやめ、最後に使った窓だけを同期する | 固定した窓で、選択の表示が動く可能性がある | 小 | 中 |
| E6 | `Transform` の表示を差し替えるのをやめ、`LogicalTransform` の側に説明を出す。または 3 つの欄を自前で描く | 差し替えをやめると、元の Transform を編集できるように見える | 小 | 小 |
| E7 | 公開の `ShaderData.Pass.SourceCode` から組み立てる(読めることは 6.3 で確認)。または、変換ずみのシェーダーを同梱する | 同梱する場合、相手の版ごとに作り直す | 中 | 中 |
| E8 | 公開の `ScriptableObject.CreateInstance("型名")` と `SerializedObject` で形を確かめる | `m_Shader` という保存名に頼る点は残る | 小 | 小 |
| E9 | 公開の `rendererFeatures` にある実体の型名で見分ける。無いときは E8 の方法で作る | 同上 | 小 | 中 |
| E10 | 呼び出しを外し、Unity の設定にある記録フレーム数を案内する | 長い記録が途中で切れる可能性がある | 小 | 小 |
| E11 | 保存された項目(`volumetricFogShader`)だけで確かめる | R3 と一緒に決める | 小 | 小 |

### 4.4 診断

| 番号 | 場所 | 相手(公開性) | 目的 / 失敗したとき |
| --- | --- | --- | --- |
| D1 | [InteractionStageGizmoGpu.cs:2388](../../../Assets/Developer/Editor/Diagnostics/InteractionStageGizmoGpu.cs:2388) | `EditorSceneManager.ClearSceneDirtiness`(`internal`) | 試験の後に未保存の印を消す / 例外 |
| D2 | [OmniSceneNoiseProbe.cs:58-277](../../../Assets/Developer/Editor/Diagnostics/OmniSceneNoiseProbe.cs:58) | `FrameDebuggerUtility`、`FrameDebuggerEventData`(非公開の型) | 描画の手順を書き出す / 例外を記録 |
| D3 | [OmniSceneViewVerification.cs:608-619](../../../Assets/Developer/Editor/Diagnostics/OmniSceneViewVerification.cs:608) | `SceneView` の `private` な項目 | 視点の状態を記録する / 「取得できない」と書く |
| D4 | [ProductSceneInteractionSmoke.cs:71](../../../Assets/Developer/Editor/Diagnostics/ProductSceneInteractionSmoke.cs:71) | `Overlay.m_Displayed`(`private`) | 試験で表示の状態を確かめる / 試験の失敗 |

- 呼ばれるのは、診断や試験を動かしたときだけです。
- **事実**: 配布物を作る [OmniDistributionPackageBuilder.cs](../../../Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs) は `Editor` を丸ごと入れます。`Diagnostics` を除く設定は見つかりませんでした。
- **案**: 開発用の `Assets/Developer` へ移します。利用者の機能には影響しない見込みです。`user32.dll` を呼ぶ診断も一緒に外せます。
- 作業量は中、危険は小です。`Diagnostics` の 29 ファイルのうち、`OmniInvariantMonitor` と `OmniIssuePixels` は製品側が使っています。この 2 つと、それが必要とするものは残します。D1〜D4 は残す側に入りません。

### 4.5 コンバーター

| 番号 | 場所 | 相手(公開性) | 目的 | 失敗したとき | 頻度 |
| --- | --- | --- | --- | --- | --- |
| C1 | [OmniShaderGraphLegacyUpgrader.cs:62-80,222](../../../Assets/Omni/Core/Converter/OmniShaderGraphLegacyUpgrader.cs:62) | Shader Graph の `GraphData`、`MessageManager`、`MultiJson`(非公開の型) | 古い形式の Shader Graph を新しい形式へ直す | 理由を返して、その変換を止める | 変換時。古い形式のときだけ |
| C2 | [RadialVfxImportHook.cs:129-392](../../../Assets/Omni/Core/Converter/RadialVfxImportHook.cs:129) | `VisualEffectResource.onCompileResource`、`onEarlyGetAuthoringCompileData`、`VFXGraph` など(非公開) | VFX Graph の取り込みに割り込み、生成されるシェーダーを書き換える | 警告を 1 回出す。対数の VFX だけ使えない | 読み込みごとに 1 回と、VFX の取り込みごと |
| C3 | [VfxGraphAuthoring.cs](../../../Assets/Developer/Editor/VfxAuthoring/VfxGraphAuthoring.cs:81)、[VfxGraphBuilder.cs](../../../Assets/Developer/Editor/VfxAuthoring/VfxGraphBuilder.cs:99) | VFX Graph の編集用の型(非公開) | デモと検証用の VFX をコードから作る。読み取りの一部は、製品の [RadialVfxBackend.cs:156-162](../../../Assets/Omni/Core/Converter/RadialVfxBackend.cs:156) も使う | 例外 | 資産を作るとき。製品側は VFX の変換の対象を調べるとき |

| 番号 | 置き換え先 | 置き換えられないときの案と、利用者への影響 | 作業量 | 危険 |
| --- | --- | --- | --- | --- |
| C1 | 公開の代わりなし。保存形式を読んで自前で直すことはできるが、版ごとの追従が要る | 自動で直すのをやめ、「Unity の Shader Graph で開いて保存し直す」と案内する。古い形式の資産だけ手間が増える | 小(案内) | 小 |
| C2 | **公開の代わりなし。** `onEarlyGetAuthoringCompileData` は 6000.7.1f1 で消えており、更新で壊れることは実際に起きている | **VFX の写しに公開の Custom HLSL ブロックを足す方式へ作り直すと決定**(8 節)。試作ずみ(6.4 節) | 大 | 大 |
| C3 | 作る側は置き換え不要。Core から外せる | 作る側は `Assets/Developer` へ移す。使っているのは、開発用のコードと、デモ 2 つの作成コード(`Earth2VfxAuthoring`、`SolarMarsDustAuthoring`)。デモの作成コードも一緒に移す。製品側が使う読み取り 4 種類は、C2 の対数 VFX と同じ扱いにする | 中 | 小 |

### 4.6 置き換えなくてよいもの(分類 C)

| 場所 | 相手 | 目的 |
| --- | --- | --- |
| `Runtime/Logical/Transform.cs:1525` | Cinemachine の公開の部品名 | 一緒に使えない部品を知らせる(最初の 1 回)。Player にも入る |
| `Editor/OmniRadialObserverMenu.cs:111,120`、`Editor/Observer/RadialObserverTerminalInstaller.cs:82` | Cinemachine の公開の型、サンプルの部品の公開の項目 | サンプルの有無を確かめる |
| `Editor/VersionedConversion/UrpProfileActivation.cs:78,355-373` | Omni の変換器 | 版に合う変換器を読み込む |
| `Editor/BatchRendering/RadialSceneBrgEditorIntegration.StandardOverrides.cs:65,79` | Omni の生成器 | 依存の循環を避ける |
| `Editor/Build/OmniBuildShaderClosure.cs:666`、`Editor/Build/OmniRuntimeShaderLookups.cs:41` | Omni の型 | 必要なシェーダーを集める |
| `Editor/Manager/NativeDraw/Grass/` の 2 ファイル | Omni が生成したコード | 生成物が読み込まれたか確かめる |
| `Editor/Manager/OmniWaterSurfaceConverter.cs:18` | URP Water System の公開の型 | 導入の有無を確かめる |
| `Editor/Manager/IssueReporting/OmniIssueDiagnostics.cs:65`、`Editor/Diagnostics/OmniSmallScaleLiveProbe.cs:89,171` | 公開の型と Omni の型 | 不具合の報告と診断 |

Cinemachine と水の型は、アセンブリ定義の `versionDefines` で直接参照する形にもできます。審査のためには必須ではありません。

## 5. 速度の改善とリフレクションの除去は別の話

キャッシュやデリゲート化(メソッドを直接呼べる形にすること)で速くなっても、非公開 API を使う点は変わりません。**審査の問題は残ります。**

| 番号 | 速度だけの改善 | リフレクションの除去 |
| --- | --- | --- |
| R1 | 登録先の実体が前回と同じなら、すぐ戻る | 案 A か案 B |
| R2 | 項目の読み取りをデリゲートにする | 公開の `Create()` を使う |
| F1 | 接続していないと分かったら、設定が変わるまで調べ直さない | 公開の設定 API へ替える |
| F2・F3 | 値の読み取りをデリゲートにし、毎回の確保をなくす | 飛行を Omni だけで動かす |
| F8 | 値が変わるときだけ書く | 公開の `SerializedObject` で、同じ設定を読み書きする |

除去を先にすると、速度だけの改善の多くは不要になります。例外は F1 です。変更が小さく、除去とは別に先に入れる価値があります。

<!-- MEASUREMENT -->

## 6. 計測と、置き換え案の実験

2026-12-24 に、製品のコードの写しで測りました。CPU は Core i7-14700F、描画は D3D12 です。時間は 9 回の中央値です。確保量は、管理メモリの総量の差から出した概算で、100 バイトの配列を 1 つ作る対照は 143 バイトと出ました。小さい値の誤差は数バイトあります。

### 6.1 エディタの計測(1 回の呼び出しあたり)

| 番号 | 測ったもの | 種類 | 6000.7.1f1 | 6000.6.12f1 | GC の確保 |
| --- | --- | --- | --- | --- | --- |
| R1 | 登録先の見張り(変化なし) | 今 | 217 ns | 233 ns | 0 |
| R1 | 描画器の実体を比べる | 除去 | 14 ns | 13 ns | 0 |
| R1 | デカール 100 個の一覧 | 今 | 1.8 us | 1.9 us | 0 |
| R1 | `FindObjectsByType`(他の部品なし / 5000 個) | 除去 | 12 us / 300 us | 12 us / 306 us | 約 1〜2 KB |
| R1 | 控えた一覧を確かめて使う(100 個) | 除去 | 1.4 us | 1.5 us | 0 |
| R2 | 上書きの確認(1 件) | 今 | 224 ns | 238 ns | 0 |
| R2 | 同じ確認から反射だけ抜いた形 | 比較 | 112 ns | 130 ns | 0 |
| R3 | 霧の差し替え(カメラ 1 台) | 今 | 138 ns | 166 ns | 0 |
| F1 | SSAO の共有設定の取得。未接続でも毎描画 | 今 | 1.02 us | 1.02 us | 約 100 B |
| F2 | 飛行の歩幅を読む | 今 | 630 ns | 724 ns | 約 124 B |
| F3 | 移動キーの向きを読む | 今 | 88 ns | 108 ns | 約 28 B |
| F3 | 同じ値をデリゲートで読む | 速度だけ | 3.8 ns | 4.2 ns | 0 |
| F4 | 標準飛行の停止(停止中) | 今 | 161 ns | 175 ns | 約 28 B |
| F8 | 選択枠の設定を読む / 書く | 今 | 42 / 379 ns | 38 / 406 ns | 約 28 / 53 B |
| F8 | 同じ設定をデリゲートで読む | 速度だけ | 10 ns | 11 ns | 0 |
| E5 | 階層の窓の固定を読む | 今 | 37 ns | 33 ns | 約 24 B |

R1 の見張りは 1 回の描画で 2 回呼ばれ、合わせて 2.0 us(6000.7.1f1)と 2.5 us(6000.6.12f1)でした。

**読み取れること**: 1 か所あたりは最大でも約 1 us です。フレーム時間への影響は小さく、除去の主な理由は審査です。毎回の確保がなくなるのは F1、F2、F3、F4、F8 です。`FindObjectsByType` を毎描画で呼ぶと、部品の数に応じて今より大幅に遅くなります。

### 6.2 Player の計測(IL2CPP)

2 つの Player を続けて測りました。どちらも D3D12 で動き、異常終了はありません。

| 番号 | 測ったもの | 種類 | 6000.7.1f1 | 6000.6.12f1 | GC の確保 |
| --- | --- | --- | --- | --- | --- |
| R1 | 登録先の見張り(変化なし) | 今 | 138 ns | 116 ns | 0 |
| R1 | 描画器の実体を比べる | 除去 | 14 ns | 12 ns | 0 |
| R1 | デカール 100 個の一覧 | 今 | 1.3 us | 1.2 us | 0 |
| R1 | `FindObjectsByType`(他の部品なし / 5000 個) | 除去 | 13 us / 469 us | 12 us / 330 us | 約 2.7 KB |
| R1 | 控えた一覧を確かめて使う(100 個) | 除去 | 0.9 us | 0.8 us | 0 |
| R2 | 上書きの確認(1 件) | 今 | 155 ns | 137 ns | 0 |
| R2 | 同じ確認から反射だけ抜いた形 | 比較 | 67 ns | 68 ns | 0 |
| R3 | 霧の差し替え(カメラ 1 台) | 今 | 103 ns | 92 ns | 0 |

実際の描画 600 回では、R1 の見張りが 1 回の描画で 2 回呼ばれ、合わせて 3.5 us(6000.7.1f1)と 2.9 us(6000.6.12f1)でした。時計を読む時間を含みます。

**読み取れること**: 測った実行時の箇所は、Player でも確保がありません。除去しても、実行時の速さと GC はほとんど変わりません。

### 6.3 置き換え案の実験

両方の版で、同じ結果でした。

| 番号 | 試したこと | 結果 |
| --- | --- | --- |
| R1 | デカール 6 個を作り、描画器を作り直す(対策なし) | 有効にした順番が 2 通りの各 10 回で、7 回と 9 回欠けた。最少で 3 個だけ残った |
| R1 案 A | 全部切ってから、全部入れ直す | 20 回とも 6 個に戻った。記録された誤りは 0。描画器の作り直しと登録先の作り直しは、20 回とも同時に起きた |
| R1 案 B | 自前の機能で登録先を保持する | 20 回とも欠けなかった |
| R2 | 公開の設定を一時的に替えて `Create()` を呼び、すぐ戻す | 複製の材質に替わった。元の設定は変わらず、未保存の印も付かない |
| F1 | 公開の設定から SSAO のシェーダーを書き換える | 書けた。ただし、**既にある機能には、公開の `Dispose()` と `Create()` では反映されない**。機能を `Instantiate` した複製か、新しく作った機能には反映される。製品では、`Dispose()` と `Create()` で作り直された隠し材質の `shader` を替える方法にした(7.6 節) |
| F4 | 公開の速度を最小にする | 0.0001 が下限。0 にはならない |
| E2 | 主対象を先頭にして `Selection.objects` を設定する | 3 件のまま、主対象が替わった |
| E2 | `Selection.SetActiveObjectWithContext` | 選択が 1 件に減る。使えない |
| E7 | 公開の `ShaderData` で Shader Graph の生成コードを読む | 8 Pass 分を読めた。元と同じ形に組み立て直せるかは未確認 |
| E8 | 名前だけで画面の影の機能を作り、`m_Shader` を見る | 作れて、項目も見つかった |

### 6.4 VFX の写しを作る方式の試作(C2)

**結論**: 両方の版で、リフレクションなしで、多くの種類が今の方法と同じ絵と深度になりました。Player(IL2CPP)でも動きました。ただし、VFX Graph のひな型の書き方に強く頼るので、Unity の更新で壊れやすい方式です。製品には段階を分けて入れます(8 節)。

この節は 2026-12-24 の試作の記録です。その後の実験(2026-12-25)で変わったところは、「その後」と書きました。実験の結果は [実装計画の 5 節](VfxCopyImplementation.md) にあります。

**仕組み**

1. `.vfx` ファイルの写しを、文字の処理だけで作る。元のファイルは変えない。
2. 写しの出力に、VFX Graph の標準機能である Custom HLSL ブロックを足す。ブロックは、外の HLSL ファイルを読み込む。
3. その HLSL の中で、位置の変換、Soft Particle、深度の出力をマクロで差し替える。
4. 対数カメラで使うときに、`VisualEffect` の資産を写しへ切り替える。

**確かめた範囲**

| 版 | 位置の変換だけの写し | 深度と Soft Particle も補った写し | 補った写しの Player |
| --- | --- | --- | --- |
| 6000.6.12f1 | 確認ずみ | 確認ずみ | 確認ずみ |
| 6000.7.1f1 | 確認ずみ | 確認ずみ | 確認ずみ |

今の方法は 6000.6.12f1 だけで撮りました。6000.7.1f1 の写しも、この絵と比べています。

**補った写しの結果(両方の版、D3D12)**

17 種を、標準と対数のカメラ、近い側と遠い側の 4 通りで撮りました。**6000.7.1f1 の写しは、6000.6.12f1 の写しと、色も深度も全画素で一致しました。** 次の表は両方の版に当てはまります。

| 種類 | 対数カメラでの、今の方法との比較 |
| --- | --- |
| 照明なしの Quad、Triangle、Octagon、Mesh、Quad Strip | 色と形は一致。深度の差は相対で最大 0.0000024 |
| 照明つきの Quad、Mesh、Quad Strip | 形は一致。色の差は最大 0.0033。深度の差は上と同じ |
| 照明なしの Cube | 色と形は一致。**深度は違う。** 今の方法は約 0.034、写しは約 0.0016(近い側)。写しは Quad の 0.00158 に近く、対数カメラの深度の決まりに合う |
| 線、線の Strip、点 | 色と形は一致。どちらも深度を書かない |
| Soft Particle | 見えるようになった。遠い側で、画素の 1.33% に 0.01 を超える色の差がある(最大 0.055)。原因は未確認 |
| Shader Graph の Quad、Strip | 色、形、深度とも一致。ただし**どちらの深度も、対数カメラの深度の決まりに合っていない**(約 0.033) |
| 静的な Mesh の出力 | ブロックは置けない。その後、写しの中のシェーダーの参照を替えると対応できると分かった。今の方法と全画素で一致 |
| デカール | この時は、今の方法でも写しでも見えなかった。その後、両方を直し、標準と同じ画素数になった |

- 標準カメラでは、元の VFX と写しの色と形が、17 種すべてで一致しました。
- シェーダーの誤りは 0 で、パスの数も今の方法と同じです。Soft Particle には「初期化されていない可能性のある変数」の警告が 1 件あります。
- Player とエディタの深度は、すべて一致しました。色は 15 種で一致しました。対数カメラの Soft Particle とデカールの場面だけ、最大 0.046 の差があります。デカールの場面には粒子が映っていないので、少なくともこちらは受け側の面の差です。原因は未確認です。

**実際の VFX での結果(D3D12)**

リポジトリにある VFX 16 個で、同じ方式を試しました。内訳は、配るデモの 4 個、試験用の 7 個、Oasis の場面の 5 個です。上の 17 種は、このために広げた HLSL で撮り直し、結果が変わらないことも確かめました。

- 写しは 16 個とも作れました。シェーダーの誤りは、両方の版で 0 です。
- 次の表は、対数カメラの近い側と遠い側での、今の方法との比較です。差の値は 6000.6.12f1 のものです。

| VFX | 結果 |
| --- | --- |
| 配るデモ: 稲妻(`Earth2LightningBolt`)、火星の砂ぼこり(`SolarMarsDust`) | 色と形は一致 |
| 配るデモ: 雨(`Earth2Rain`) | ほぼ一致。4,488 画素のうち 2 画素だけ色が違う |
| 配るデモ: 巨大な光線(`Earth2GiantBeam`) | ほぼ一致。約 2,690 画素のうち 137 画素で色が違う。うち 127 画素は、1 画素以内のずれで説明できる。明るさの合計は 1.002 倍 |
| 試験用: `VFX_Quad`、`VFX_Mesh`、`VFX_SoftParticle` | 色の差は最大 0.0007。深度の差は相対で最大 0.0000016 |
| 試験用: `VFX_ShaderGraph` | 色、形、深度とも一致。ただし**どちらの方法でも、手前の壁より前に描かれる** |
| 試験用: `VFX_AccretionDisk` | 画素の 6.8% に 0.01 を超える色の差がある(最大 0.047)。約 95% は 1 画素以内のずれで説明できる。明るさの合計は 1.005 倍 |
| 試験用: `VFX_Strip` | 形は約 95% が重なる。今の方法を 2 回撮っても同じくらい変わるので、写しの良し悪しは判定できない |
| 試験用: `VFX_LitDecal` | この時は、今の方法でも写しでも見えなかった。その後、両方を直した |
| Oasis: `VFXG_LocalizedSand` | VFX だけの写しでは、はっきり薄い。明るさの合計は、近い側で 0.36 倍、遠い側で 0.41 倍。**Shader Graph の写しも作ると、全画素で一致**(下の「砂が薄くなる原因と直し方」) |
| Oasis: `VFXG_Falling_Sand_Rocks` | 遠い側は一致。近い側は何も映らず、比べられていない |
| Oasis: `VFXG_Dune_Sand`、`VFXG_TerrainSand`、`VFXG_Insects` | **確認できていない。** 試験の場面では、ほとんど何も映らなかった |

- `VFXG_LocalizedSand` が薄い原因と直し方は、この後の「砂が薄くなる原因と直し方」に書きます。
- 標準カメラでは、撮るたびに変わる `VFX_Strip` と `VFXG_LocalizedSand`、数画素しか映らない `VFXG_Insects` を除き、映ったものは元の VFX と一致しました。`Earth2GiantBeam` だけは、対数カメラ専用の置き方なので、今の方法と同じく標準カメラに映りません。
- 6000.7.1f1 の写しは、6000.6.12f1 の写しと色も深度も一致しました。例外は、撮るたびに変わる `VFX_Strip` と `VFXG_LocalizedSand` です。
- `VFX_AccretionDisk` には `pow` の警告があります。今の方法でも同じ警告が出ます。
- **Player(IL2CPP)**: 両方の版で、撮るたびに変わる `VFX_Strip` と `VFXG_LocalizedSand` を除き、エディタと色も深度も全画素で一致しました。Player の版どうしも同じです。

**砂が薄くなる原因と直し方**

- **原因**: この VFX の Shader Graph は、「奥の物までの距離」と「粒子までの距離」の差で濃さを決めます。写しでは、両方が対数で縮んだ値のままなので、差が小さくなります。
- **部品だけでは直せない**: Shader Graph の処理は、写しに足す HLSL より前に置かれます。そのため「奥の物までの距離」には手が届きません。「粒子までの距離」だけを直すと、近い側では砂が全部消えました。
- **直し方(試作)**: Shader Graph も写しを作り、Scene Depth ノード(Eye)の直後に、公開の Custom Function ノードを挟みます。ここで対数を元へ戻します。リフレクションは使いません。
- **結果**: 今の方法と、色も深度も全画素で一致しました。近い側、遠い側、標準カメラのすべてです。シェーダーの誤りは 0 です。砂の模様は時刻で動くので、シェーダーの時刻を固定して比べました。この条件では、今の方法の 2 回も全画素で一致します。
- **その後**: 6000.7.1f1 でも、Player でも、この直し方が効くことを確かめました。
- **手間**: 奥行きを読む Shader Graph を使う VFX では、Shader Graph の写しも必要です。元の Shader Graph を直したら、写しも作り直します。Scene Depth ノードの Eye 以外の読み方と、副グラフの中も、その後の実験で対応できました。

**分かった弱点**

- **誤りを出さずに粒子が消えることがあります。** 試作の途中で、コンパイルの誤りが 0 のまま、描画のパスが消えて何も映らなくなりました。製品にするなら、パスの数と実際の描画を確かめる検査が必要です。
- **Shader Graph で画面の奥行きを読む VFX は、見た目が変わるおそれがあります。** `VFXG_LocalizedSand` で、実際に薄くなりました。Shader Graph の写しも作ると直りました。
- **ひな型の細部に頼ります。** 関数の名前、呼ぶ順番、出力の入れ物の形が変わると壊れます。版ごとの確認が必要です。
- **再生中に切り替えると、粒子は最初からやり直しになります。** 公開した設定値は残ります。
- **写しが古くなることがあります。** 元の VFX を直したら作り直しが必要です。その後、自動で作り直すと決まりました。

**確かめていないこと**: 六方向の照明。Oasis の 3 個の見た目。配るデモの場面そのもの(VFX だけを試験の場面に置いて比べた)。影、動きの情報、Scene View、選択、処理の速さは、その後の実験で調べました(実装計画の 5 節)。

**今の方法で見つかった問題**(写しとは関係ない。どれも試験の場面での観測で、製品の場面では再現していません)

- Cube と Shader Graph の深度が、対数カメラの深度の決まりに合いません。Shader Graph の板は、手前の壁より前に描かれます。
- VFX のデカールが、対数カメラでは見えませんでした。2026-12-25 に製品を直しました(コミット `e5350a031`)。原因は [デカールの調査記録](../../VerificationArtifacts/DecalHypotheses.md) にあります。
- 親が原点から遠い(数百万 m)と、VFX が映りませんでした。位置の目印が、`float` の丸めで消えるためと見ています(推測)。
- `VFX_AccretionDisk` を 400 m 以上離すと、対数カメラでは粒子が 0 個になりました。150 m では映ります。

## 7. 直す順番(VFX 以外)

2026-12-24 の利用者の指示により、**VFX 以外の非公開 API へのリフレクションを全部やめる**計画です。段階 0(試作)と、段階 1〜6 と 8、段階 7 の C1 のコードの変更を行いました。段階 7 の E7(霧)も、2026-12-25 に本体へ入れました。残るのは VFX だけです。今の状態は 7.6 節にあります。

### 7.1 範囲

| 扱い | 対象 |
| --- | --- |
| やめる | R1〜R4、F1〜F8、E1〜E11、D1〜D4、C1、C3 の作る側 |
| この計画では触らない | C2(VFX の取り込みへの割り込み)と、C3 の読み取り側。8 節で別に決める |
| 残してよい | 分類 C(Omni 自身と公開の型を名前で探す処理)。非公開 API ではない |

**VFX が Core に残る間は、この計画が全部終わっても 2.5.g を満たしません。** 提出には、VFX の扱いも決める必要があります。

### 7.2 段階

各段階は、変更の前に再現手順か試験を用意し、同じ条件で前後を比べます。1 つの対象を 1 つの変更にします。

| 段階 | 対象 | やること | 完了の条件 |
| --- | --- | --- | --- |
| 0 | 飛行の試作 | 7.3 の案を、製品の外の写しで試す | 7.3 の確認が全部そろう。だめなら予備の案へ切り替える |
| 1 | D1〜D4、C3 の作る側 | `Assets/Developer` へ移す。デモの作成コード 2 つも一緒に移す | 移した試験が通る。Core の書き出しに入らない |
| 2 | E1、E3、E6、E10 | 4.3 の表の置き換え先にする。互いに独立 | それぞれの近い試験が通る。E3 は両方の版で、今の選択結果と一致する |
| 3 | R1、R2、R3、R4、E11 | 実行時。R1 は 7.4 | 描画が前後で一致する。毎描画の確保が増えない |
| 4 | F1、E8、E9 | SSAO と画面の影。公開の設定 API と `SerializedObject` へ替える | 対数の SSAO と影の画像が前後で一致する。標準へ戻せる |
| 5 | F2〜F7 | 7.3 の形へまとめて作り直す | 実際の入力で、飛行、視線の回転、メニュー、複数の Scene View、フォーカスの移動を確かめる |
| 6 | F8、E2、E4、E5 | 選択と重ね表示 | 実際のクリックで選択を確かめる。枠が二重に出ない |
| 7 | C1、E7 | C1 は保存し直しの案内へ、E7 は公開の `ShaderData` へ | 変換の試験が通る |
| 8 | 逆戻りの防止 | 配布する DLL を調べ、非公開 API へのリフレクションがあれば失敗する検査を、既存の .NET CLI に足す。例外の一覧には VFX だけを載せる | 検査が通る。わざと 1 つ足すと失敗する |

- 段階 0 を先に行うのは、いちばん大きく、できるかどうかが未確認だからです。段階 1〜4 は、その結果を待たずに進められます。
- 段階 7 は変換器を変えるので、`ConverterSources~` と `VersionedUrp~` の写しもそろえます。**版別の一式の作り直しと正式な受入は、段階 8 の後に 1 回だけ行います。**

### 7.3 飛行(F2〜F7)

今は、Unity の標準飛行と Omni の飛行が同時に動きます。そのために、量を読む、速度を 0 にする、例外を防ぐ、メニューの予約を消す、という処理が要ります。**右ボタンを押している間の入力を Omni が使い切れば、標準飛行が始まらず、F2〜F5 と F7 はまとめて不要になる見込みです。**

事実(両方の版の Editor のコードで確認):

- 標準飛行は `GUIUtility.hotControl == 0` のときだけ始まります。`hotControl` は公開です。
- 右ボタンの「メニュー」と「飛行」は、どちらも押した時点では予約されるだけです。飛行は、6 ピクセルを超えるドラッグか、飛行キーで始まります。メニューは、離したときに開きます。
- F5 の例外は、標準飛行のキー処理が、空になった窓を参照して起きます。
- `SceneView.beforeSceneGui` は、カメラの設定より前に呼ばれます。標準飛行の移動は、描画の後に行われます。
- Unity が優先度を決める `PriorityContext` は非公開です。キーの割り当てで Unity より優先させる方法は使えません。

試す形(`beforeSceneGui` だけを使う):

1. 右ボタンの押し下げは使い切らない。クリックだけのとき、標準のメニューを開くため。
2. 押している間のドラッグと、飛行キーの押し下げを `Event.Use()` で使い切る。
3. ドラッグか飛行をした後の「離す」も使い切る。メニューを開かせないため。
4. 視線の回転と移動は、今ある Omni の処理で行う。

試作の結果(事実。6000.6.12f1 と 6000.7.1f1 で同じ。製品の外の小さなプロジェクトで、Unity の窓へマウスとキーの入力を送って確認):

| 確かめたこと | 標準のまま | 使い切る形 |
| --- | --- | --- |
| 右ドラッグ | 視線が約 76 度回る | 標準の回転は 0 |
| 右ボタン + W | 移動する | 標準の移動は 0 |
| ボタンとキーを離す順番 | どちらの順でも終わる | どちらの順でも、標準の動きは 0 |
| 右クリックだけ | メニューが開く | メニューが開く |
| ドラッグの後に離す | メニューは開かない | メニューは開かない |
| 右ボタンなしの W | 道具が切り替わる | 道具が切り替わる |
| 押したまま窓の外へ出る | 標準の処理が続く | 入力が届き続け、外で離したことも分かる |
| 飛行中に別の窓へフォーカスが移る | 標準の飛行は止まる | `hotControl` は 0 に戻る。**押したキーの記録は残る** |
| 飛行キーの割り当て | - | 公開の `GetShortcutBinding` で、W・A・S・D・Q・E と矢印キーの 10 個を読める |

**判定: 標準飛行を始めさせない形は作れます。** 作るときに守ること:

- 使い切るだけでは足りません。飛行中は公開の `GUIUtility.hotControl` を Omni が持ちます。持たないと、窓の外で離したことが届きません。
- `hotControl` を失ったら、飛行をその場でやめ、押したキーの記録を消します。消さないと、フォーカスが移った後も動き続けます。
- Omni の重ね表示を隠した状態では、今は標準飛行の速度を読んで使っています(F2)。この状態でも Omni の飛行を動かす必要があり、離した後の減速も自前で書きます。

製品へ入れた後の結果は 7.7 節にあります。まだ確かめていないのは、割り当てを変えた後のキーです。試すと利用者の設定を書き換えるので、既定の割り当てを読むところまでにしました。

**予備の案**: 標準飛行は動かしたままにし、次の `beforeSceneGui` で Omni の正しい位置を `SceneView.pivot` へ書き戻します。描画の前に直るので、速度を 0 にする処理(F4)は要らない見込みです。この場合、F5 の例外と F7 のメニューは防げず、小さな不便として残ります。使わずに済みました。

F6 は、視線の適用を公開の `SceneView.rotation` に寄せます。物体の追従を、非公開の `viewIsLockedToObject` を使わずに解除できるかは、試作では確かめていません。段階 5 で、公開 API だけで解除できると確かめました(7.7 節)。

### 7.4 デカール(R1)

非公開 API の使い道は 2 つあります。4.1 の表には 1 つ目しかありません。

| 使い道 | 替え方 |
| --- | --- |
| 登録漏れの修復 | 描画器の作り直しを公開 API で見つけ、有効な `DecalProjector` を全部切ってから全部入れ直す。切るときに URP が別のデカールの登録を消さない順番かを、試験で確かめる |
| 描画範囲(Far)を決めるための、デカールの一覧(`CollectProjectors`) | 案ア: 公開の `FindObjectsByType` で集め、作り直す回数を減らす。案イ: デカールを描くカメラでは Far を縮めない |

- 案アは、実行中に増えたデカールが、一覧を作り直すまで欠けるおそれがあります。
- 案イは欠けませんが、影などの範囲が変わる可能性があります。
- 両方を測って選びます。既存のコードには「毎フレームは検索しない」とあり、毎フレームの検索には戻しません。

### 7.5 使えなくなる、または変わること

| 対象 | 利用者から見た変化 |
| --- | --- |
| E1 | Editor と OS の言語が違う人は、最初に Omni の設定で言語を選ぶ |
| E5 | 固定した Hierarchy の窓でも、選択の表示が動く可能性がある |
| E6 | 標準の Transform 欄の見た目が変わる |
| E10 | 長い記録では、Unity の設定で記録フレーム数を増やす必要がある |
| C1 | 古い形式の Shader Graph は、Unity で開いて保存し直してから変換する |
| R3・R4 | 公開の探し方で材質を見つけられなければ、他社製の霧と水面への対応をやめる |

### 7.6 今の状態(2026-12-24)

| 段階 | 状態 | 内容 |
| --- | --- | --- |
| 0 | 試作は完了 | 7.3 の形で進められると分かった。段階 5 で製品へ入れた |
| 1 | 変更ずみ | 診断は `Assets/Developer/Editor/Diagnostics`、VFX を作る側は `Assets/Developer/Editor/VfxAuthoring`、デモの作成コードは `Assets/Developer/DemoAuthoring` へ移した |
| 2 | 変更ずみ | E1、E3、E6、E10。下の表 |
| 3 | 変更ずみ | R1〜R4、E11。下の表 |
| 4 | 変更ずみ | F1、E8、E9。下の表 |
| 5 | 変更ずみ | F2〜F7。標準の飛行を始めさせず、Omni だけで動かす |
| 6 | 変更ずみ | F8、E2、E4、E5。下の表 |
| 7 | C1 は変更ずみ | 自動の変換を開発用の道具へ移した(7.8 節)。E7 は変更ずみ。変換した Shader Graph をそのまま使う(7.8 節)。VFX は [VfxCopyImplementation.md](VfxCopyImplementation.md) の計画で進める |
| 8 | 変更ずみ | 逆戻りの検査 `OmniCoreEditorApiPolicyTests` を足した(7.8 節) |

| 対象 | 実際の形 |
| --- | --- |
| E1 | OS の言語を既定にした。言語を選ぶ画面がなかったので、Omni の設定に選択欄を足した |
| E3 | 公開の `PrefabUtility` と `[SelectionBase]` で、同じ規則を書いた |
| E6 | 位置、回転、拡大率の 3 つの欄を、公開 API で描くようにした。比率を保つ編集も残した |
| E10 | 記録フレーム数を変えるのをやめた。足りないときは、Unity の設定を案内して失敗にする |
| R1 | 描画器の実体が変わったことを公開 API で見つけ、次のカメラの描画の直前に、投影体を全部切って入れる操作を 2 回行う。Far を決めるための一覧は、再生中は 0.25 秒ごと、編集中は描画ごとに調べ直す(7.4 の案ア) |
| R2 | 公開の設定を一時的に替えて `Create()` を呼び、すぐ戻す |
| R3・R4・E11 | 他社製の霧と水面が作った隠し材質を `Resources.FindObjectsOfTypeAll<Material>()` で見つけ、`shader` だけを替える。対応はやめていない |
| F1 | 公開の設定資産と `SerializedObject` でシェーダーを替える。読み込みずみの機能は、作り直された隠し材質の `shader` を替える |
| E8・E9 | 公開の `rendererFeatures` と `SerializedObject` で見分ける |
| F2〜F5・F7 | `beforeSceneGui` で入力を使い切り、飛行中は公開の `hotControl` を持つ。キーの割り当ては `GetShortcutBinding` で読む。重ね表示を隠したときの加速、減速、Shift も自前で動かす。矢印キーだけの飛行は、標準が始めた次の Layout で引き取る |
| F6 | 追従の解除は、公開の `FrameSelected(false, true)` と `LookAt` で行う |
| F8 | 公開の `Unsupported` クラスと `SerializedObject` で、「選択枠」の設定を一時的に消し、元の値へ戻す。最初に入れた `SetSelectedRenderState` の形は、枠が消えなかったので作り直した |
| E2 | 主対象を先頭にして `Selection.objects` を設定する |
| E4 | 公開の `displayed` を使う |
| E5 | 最後に使った Hierarchy の窓だけを同期する。窓が 2 つ以上あり、どれも使っていないときは同期しない |

- 製品に残る診断は `OmniInvariantMonitor.cs` と `OmniIssuePixels.cs` です。VFX の読み取りは `Converter/VfxGraphReader.cs` に分けました。
- **VFX に関わる部分は変えていません。** 作り方は 8 節のとおり決まりました。製品への実装は、利用者の承認の後に始めます。
- 版別の一式の作り直しと、正式な受入は行っていません。
- 4 節の表の行番号は、変更前のものです。移したファイルは、リンクの行き先だけを今の場所に直しました。段階 1〜6 の対象は、今のコードと合いません。

### 7.7 段階 3〜6 の確認の結果(2026-12-24)

**飛行(6000.7.1f1)。** 画面に出さないデスクトップで Scene View を開き、マウスとキーの Windows メッセージを送って測りました。

| 測ったもの | 標準の Unity | Omni(重ね表示なし) |
| --- | --- | --- |
| W を 1 秒 | 10.5 | 10.8 |
| W を離した後に滑る距離 | 1.08 | 1.04 |
| W + Shift を 1 秒 | 52.9 | 54.5 |
| W + Shift を離した後に滑る距離 | 5.05 | 5.61 |
| 1 ピクセルだけ動かしてから W | **例外が出て動かない** | 10.8 |

- F5 の例外(`SceneViewMotion.SetInputVector`)は、標準の Unity の両方の版で再現しました。右ボタンを押し、1 ピクセルだけ動かしてから W を押すと出ます。Omni の形では、すべての手順で例外は 0 件です。
- 重ね表示のあり・なしの両方で、次も確かめました。矢印キー、離す順番、窓の外で離す、フォーカスの移動、Esc、右クリックのメニュー、2D、物体の追従とその解除、クリックでの選択、飛行中に窓を閉じる。

変更前の版(コミット `ba9278502` 以降の状態)とも、同じ手順で比べました(6000.7.1f1)。

| 場面 | 変更前 | 変更後 |
| --- | --- | --- |
| 重ね表示あり: 視線、W、Shift、正投影の動き | - | 同じ。正投影の右ボタン + W で動かないのも、変更前から |
| 重ね表示あり: 別の窓へフォーカスが移った後 | **動き続ける** | 止まる |
| 重ね表示あり: Esc の後 | **動き続ける** | 止まる |
| 重ね表示あり: 矢印キーだけの飛行 | 動かない | 動く |
| 重ね表示なし: 1 ピクセルだけ動かしてから W | 動かない | 動く |
| 重ね表示なし: 物体を追従中の右ドラッグ | 何も起きない。追従が続く | 見回す。追従は外れる(重ね表示ありと同じ) |

6000.6.12f1 でも、変更前と変更後で同じ手順を最後まで流しました。違いは上の表と同じです。変更後の例外は 0 件です(重ね表示なしの W を 1 秒: 10.9、離した後に滑る距離: 1.05)。

重ね表示なしの正投影で W を 0.4 秒押すと、変更前は約 15 動きました。変更後は 3.38 で、標準の Unity(3.35)とそろいました。

**SSAO と画面の影(F1・E8・E9)。** 自作の場面を、標準、対数、標準へ戻す、の順に撮りました。1 つの機能を切った絵と比べ、差が出た画素を数えています。

| 比べたもの | 6000.6.12f1 変更前 | 6000.6.12f1 変更後 | 6000.7.1f1 変更後 |
| --- | --- | --- | --- |
| 標準: SSAO を切る | 33,326 | 33,326 | 20,625 |
| 対数: SSAO を切る | 33,284 | 33,284 | 20,643 |
| 標準: 影を切る | 1,479 | 1,479 | 1,481 |
| 対数: 影を切る | 1,480 | 1,480 | 1,481 |
| 描画器を作り直した最初のフレーム | 0 | 0 | 0 |
| 標準へ戻した後と、最初の標準の絵 | 0 | 0 | 2(最大 1 段) |

- 6000.6.12f1 では、変更前と変更後で、測った数値がすべて同じでした。SSAO の隠し材質の数も同じです。
- 版によって SSAO の効き方が違います。Omni が関わらない標準の絵でも違うので、Unity 側の差です。

**霧と水面(R3・R4)。** 替える前と後で、同じ場面を撮って比べました。霧の対数と、水面の標準は、差が 0 です。水面の対数は、波の時刻だけが違います。

**選択枠(F8)。** 素の Unity の両方の版(6000.6.12f1 と 6000.7.1f1)で Cube を選び、枠の色の画素を数えました。

| 状態 | 枠の色の画素 |
| --- | --- |
| 選択なし | 99 |
| 選択あり | 852 |
| 内部の設定で枠を消す(変更前の製品の方法) | 99 |
| `SetSelectedRenderState` に `Wireframe` または `Hidden` を渡す | 852(**消えない**) |
| 公開の `SerializedObject` で同じ設定を消す(今の製品の方法) | 99。変更前の方法と全画素が同じ |

元へ戻した後の絵も、最初の絵と全画素が同じでした。

製品でも、選択枠だけの手順を変更前と変更後で撮って比べました(6000.6.12f1)。重ね表示のあり・なし、`LogicalTransform` のあり・なしの 4 通りで、36 枚すべて、差は 0 画素です。Unity 標準の枠は消え、Omni の枠だけが出ます。6000.7.1f1 の変更後も、枠の色の画素の数は同じでした。

- 画面に出さないデスクトップでは、`Selection.selectionChanged` が 1 回も届きませんでした。変更前の版でも同じです。そのままでは Omni の枠の対象が集まらないので、この試験では集め直しを直接呼びました。**選択が変わった合図から枠が出るまでの流れは、この試験では確かめていません。** この部分のコードは変えていません。

**自動の試験。** 変えた所に近い 16 組、426 件を流し、6000.6.12f1 と 6000.7.1f1 の両方で全部合格しました。

- 霧、SSAO、変換の全組と、正式な受入は流していません。
- `OmniExternalInputBridgeTests` の 11 件は、この組に入れていません。リポジトリにないスクリプトを読むため、変更前から失敗します。
- `OmniFlightInputTests` は、最初は試験の書き方のせいで失敗していました。製品の側は直していません。

### 7.8 段階 7・8(試作 2026-12-24、本体へ反映 2026-12-25)

| 対象 | 試した形 | 結果 |
| --- | --- | --- |
| C1 | 自動の変換を、開発用の `Omni.ShaderManufacturing` へ移す。Core は、古い形式を見分けて、保存し直す案内を出して止まる | 試験は合格。Core からリフレクションが消えた |
| 段階 8 | Core の全 C#(`~` のフォルダーを含む)を調べる試験 `OmniCoreEditorApiPolicyTests`。許すファイルを理由つきで並べる | 試験は合格。今の例外は、VFX の 2 つと、問題のない使い方の 4 つ |
| E7 | 変換した Shader Graph を、文字列に直さずそのまま使う。位置を物理の距離へ戻す処理は、変換器がすでに入れている。`FullScreenFogWorldPosition.hlsl.txt` は不要になった | 前の方法との色の差は最大 1(255 段階)。下の「霧の比較」 |

**霧の比較(2026-12-25、D3D12、`urpfog` の複製)。** 同じ場面で、前の方法と今の方法のシェーダーだけを替えて撮りました。霧の種類は、奥行き、距離、距離の指数、高さ、高さの指数、むらの 6 つです。

| 見る所 | 箱までの距離 | 6000.7.1f1 | 6000.6.12f1 |
| --- | --- | --- | --- |
| Game View | 100 m〜1 億光年 | 最大 12 画素、色の差 1 | 最大 12 画素、色の差 1 |
| Scene View(対数の探索) | 100 m〜100 光年 | 最大 3 画素、色の差 1 | 最大 4 画素、色の差 1 |

- 箱は約 58,600 画素あります。変換していない元の霧では、霧が見える条件のすべてで差が出ました。違いを見分けられる撮り方です。
- 100 光年以上の指数の霧 2 種は、霧の濃さの設定が小さすぎて 0 に丸まり、霧そのものが見えません。この 2 種は比較の証拠になりません。元の霧の限界で、標準の描画でも同じです。
- Scene View の 1 億光年は、箱が写らず、比べていません。Player は、正式な受入で確かめます。

- 6000.6.12f1 では、変換と版別の一式の試験 81 件に合格しました。実際のシェーダーの描画は確かめていません。
- 6000.7.1f1 では、配布物の試験も足した 111 件のうち、110 件に合格しました。失敗した 1 件は `UrpShaderCoverageTests.EveryUrpShader_IsClassified` でした。URP 17.7.0 で増えた `Shadow2D.shader` と `BatchingTypeDebug.shader` が、分類表になかったためです。どちらも内部用なので、「変換しない」に足しました。
- 本体へ反映した後の内容で、同じ 111 件を流しました。6000.6.12f1 と 6000.7.1f1 の両方で、すべて合格しました(2026-12-25)。
- **URP に付属する `AutodeskInteractive` の 3 つも、古い形式です。** 版別の一式には、開発元で変換した物が入ります。一式がない版の Unity では、この 3 つは変換できなくなります。FBX の取り込みで、この 3 つが自動で割り当てられることがあります。
- 版別の一式と `ConverterSources~` には、古い変換の写しが残っています。一式を作り直すと消えるので、それまでは検査の例外にします。

## 8. 全部は除けないときの方針

| 案 | 内容 | 審査 | 利用者への影響 | 作業 |
| --- | --- | --- | --- | --- |
| **1(採用)** | 全部を除く。代わりがない機能は作り直すか、なくす | 2.5.g の問題はなくなる | 対数の VFX は、写しの方式へ作り直す。一部の種類は使えない | 最大 |
| 2 | Asset Store 版の Core からは全部なくす。代わりがない機能は別の配布物に分ける | Asset Store 版は 2.5.g の問題がなくなる | 対数の VFX を使う人は、別の配布物を入れる | 大 |
| 3 | 実行時と毎描画だけ除き、残りは理由を説明して提出する | 却下の可能性がある。条文に例外はない | 今の機能を保てる | 中 |
| 4 | 今のまま説明して提出する | 却下の可能性が高い(推測) | なし | 最小 |
| 5 | Asset Store を使わず、自分で配る | 対象外 | 見つけてもらいにくい。更新の案内を自分で行う | 小 |

対数の VFX を写しの方式で作り直すと決まったので、案 1 になります。VFX 以外は、7 節の段階で外します。

**対数の VFX の扱い: 写しを作る方式に決定(2026-12-24、利用者の決定)**

比べた 3 通りは次の通りです。

| 扱い | リフレクション | 利用者への影響 |
| --- | --- | --- |
| 別の配布物に分ける | **別の配布物の側に残る。** Asset Store 版からなくなるだけ | 追加で入れる手間がある。機能は今のまま |
| 対数の VFX をやめる | なくなる | 対数カメラで VFX を使えない |
| 写しを作る方式へ作り直す(6.4 節) | なくなる見込み | 切り替えで粒子がやり直しになる。Unity の更新のたびに確認が要る |

写しの方式にするので、VFX のための別の配布物は不要になります。

| 対象 | 決まったこと |
| --- | --- |
| 利用者が自分で作った VFX | 利用者のプロジェクトの中で写しを作る |
| 配るデモの VFX で、URP 標準のもの | 対数用のものを同梱する |
| 配るデモの VFX で、独自のもの | 利用者が作ったものと同じに扱い、写しを作る |

配るデモの VFX は、今は次の 4 個です。**4 個とも独自のものに当たるので、同梱せず、写しを作ります。** 描画の出力は URP 標準(照明なしの板)ですが、粒子の動きは、Omni のデモ用に書いた独自の HLSL です。「URP 標準」は、独自の HLSL や Shader Graph を使わない VFX と解釈しました。

| VFX | 独自の HLSL |
| --- | --- |
| `Earth2GiantBeam` | `BeamUpdate` |
| `Earth2LightningBolt` | `BoltUpdate` |
| `Earth2Rain` | `RainInit`、`RainMove` |
| `SolarMarsDust` | `DustInit`、`DustOutput` |

**製品にする時に決めること、作るもの**

詳しい計画は [写しの方式の実装計画](VfxCopyImplementation.md) にあります。

- 写しを作る時機。使う VFX だけを、自動で作る(2026-12-25 に決定)。
- 写しが古くなった時。自動で作り直す(2026-12-25 に決定)。
- 描画のパスが消えていないかの検査。
- 画面の奥行きを読む Shader Graph を使う VFX では、Shader Graph の写しも作る(6.4 節)。
- 写しで扱えない種類があれば、黙って違う絵を出さず、エラーで知らせる。切り替えとビルドも止める(2026-12-25 に決定)。

段階 1(足す HLSL だけ)は、2026-12-25 に製品へ入れました。まだ使っていないので、リフレクションの数は変わりません。段階 2 からは、利用者の承認の後に始めます。

**「説明して残す」を選ぶときに書くこと**: 相手の型とメンバー、使う理由、公開の代わりがないこと、相手がなくなったときの動き、対応する Unity の版。

**審査の窓口への質問文の下書き(英語。まだ送っていません)**

> Our package targets URP. (1) Does guideline 2.5.g also cover non-public members of URP runtime assemblies, or only UnityEditor assemblies? (2) Does it cover reading serialized property names such as "m_RendererFeatures" through SerializedObject?

## 9. 分かっていないこと

- 2.5.g が、URP の実行時の非公開と `SerializedObject` の保存名まで含むか。
- F8 で使う `Unsupported` クラスは公開だが、説明書のない型である。審査で問題にされないか。リフレクションは使っていない。
- VFX の写しの方式が、配るデモの場面そのものでも動くか。ほかの未確認は、6.4 節と [実装計画の 5 節](VfxCopyImplementation.md) にあります。
- **デモと Experimental は、この計画の対象外です。** Unity の非公開 API を呼ぶ箇所が残っています(`NonPublic` の検索で見つけた分。全部は数えていません)。一緒に提出するなら、別に直す必要があります。
  - デモ: `CosmicScaleAutomation.cs`(Game View の大きさ)、`CosmicScaleTimelineAuthoring.cs`(Timeline の停止)、`SolarExplorationProfiler.cs`(診断)
  - Experimental: `VirtualGeometryShaderImporter.cs`、`VirtualGeometryRenderFeature.cs`、`Dots` の Editor の 2 ファイル
  - デモの Player を作るコードは、Omni 自身の `OmniSsaoResourceAdapter` を名前で呼びます。非公開 API ではありませんが、名前を変えると止まります。
- 別の要件への適合: Domain Reload を切った Play(2.5.h)と、`[InitializeOnLoad]` の使い方(2.5.1.d)。この調査の対象外なので、別に確かめます。

## 10. 調べ方と計測のやり直し方

道具と計測用のプロジェクトは、リポジトリの外の `D:\CodexTemp\omni-reflection-survey` にあります。一時的な置き場所なので、消えることがあります。

| 名前 | 内容 |
| --- | --- |
| `ilscan` | DLL の IL から、リフレクションの呼び出しを全部書き出す。結果は `il.tsv` |
| `sites.py` | `il.tsv` を、ファイルと「取得行」で数える |
| `apidump` | Unity の DLL から、型とメンバーが公開かどうかを表示する |
| `bench66`、`bench67` | 6000.6.12f1 と 6000.7.1f1 の計測用プロジェクト。製品のコードの写しで測る |
| `vfx/shared` | VFX の写しの試作の元。HLSL、写しを作るコード、撮影のコード |
| `vfx/hook66` | 今の方法で撮る 6000.6.12f1 のプロジェクト。比較の基準 |
| `vfx/copy66`、`vfx/copy67` | 写しで撮る 6000.6.12f1 と 6000.7.1f1 のプロジェクト。結果は `shots`(エディタ)、`shots-original`(元の VFX)、`shots-player`(Player) |
| `cmp`、`vfx/zcmp.py` | 撮影どうしの色と形、深度の生の値を比べる |
| `vfx/shared/Real`、`RealShot.cs`、`Editor/Real.cs` | 実際の VFX 16 個の写しと、その撮影のコード。結果は `real`(エディタ)、`real-original`(元の VFX)、`real-player`(Player) |
| `vfx/graphcopy.py`、`vfx/shared/OmniSceneEye.hlsl` | Shader Graph の写しを作り、奥行きを直すノードを挟む |
| `sand.sh` | 時刻を固定して、砂などの VFX を今の方法で 2 回、写しで 1 回撮り、比べる |
| `vfx/rcmp.py`、`vfx/edge.py` | 実際の VFX の撮影どうしを比べる。`edge.py` は、差が 1 画素以内のずれで説明できるかと、明るさの合計を出す |
| `vfx/hook67` | 今の方法で撮る 6000.7.1f1 のプロジェクト。段階 0 の実験で足した |
| `vfx/shared/stage0`、`Editor/DecalProbe.cs`、`Editor/ShadowProbe.cs` | 段階 0 の実験のコード(差し替え、速さ、動きの情報、デカール、影) |
| `all.sh`、`run2.sh` | 撮影、比較、Player の組み立てと実行を続けて行う。メモリの空きを待ち、誤りかパスの数の違いがあれば止まる |

- 走査した DLL は `Library/ScriptAssemblies` です。行番号は 2026-12-24 時点の、コミット前の変更を含むソースのものです。
- 計測は `Setup.Run`(エディタ)と、`Setup.Build` で作る `Player/Bench.exe`(IL2CPP)で行います。Unity には `-force-d3d12` を付けます。
- Player の組み立ては、`runner.cmd` で `BEE_BUILD_THREADS=4` にしています。裏で動かす仕組みは、同時に 64 プロセスまでのためです。
- 直した後は、写しを新しいコードへ差し替え、同じ手順で測って比べます。
