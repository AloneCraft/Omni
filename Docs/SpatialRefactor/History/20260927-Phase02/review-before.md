# Phase02 実移行前の独立レビュー

対象root: D:\Unity\6.6\Omni。production/Assets/Unityを変更・操作せず、現在の実ソースと既存fixture本文を読み取った。親から既存8+9+29=46件PASS、Logical offline2241/GC0の報告を受領した。この担当はそれらを再実行していない。

## 判定

予定の所有移動に阻害事項は見つからない。既存型RadialProjectionContractへ上限とpredicate本体を移し、Globalの旧窓口とconst aliasを維持する変更で、実cullingとclip conditioningを同じ契約へ接続できる。新しい状態/型/asmdef、Shader、数値演算変更は不要。

## 全利用者と削除できるもの

- Assets/Omni/Runtime/RadialProjectionContract.cs:38: IsWellConditionedが旧Global predicateを呼ぶ。ここへ判定本体を置く。
- 同:58: TryConditionがGlobal constを読む。自型constへ変更。
- Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs:5919: const唯一の現在値は1_048_576f。移動後はRadialProjectionContractのconstへのaliasにする。
- 同:5926-5934: predicate本体。positive finite/順序検査→float除算→positive finite ratioと上限比較をそのまま保存し、旧methodは委譲だけにする。
- 同:6073: 実BuildRadialCullingMatrixの利用。旧methodへの呼出を保持しても新契約へ到達する。失敗時は広いfinite fail-open matrix(:6080)。この挙動を変えない。
- 同:6223: UpdateClipPlaneOverrideのTryCondition利用。false時はRestoreClipPlaneOverride(:6225)してreturn。変更不要。
- Global.IsPositiveFinite(:5937-5940)はファイル内検索で今回predicate内の2箇所だけが利用。Assets内でGlobal型の別partial定義を確認していない。predicate移動後にこのprivate helperだけ削除可能。ProjectionContract既存private IsPositiveFiniteはTryConditionも使うため維持する。
- 旧predicateのテスト利用はNearClipCullingTests:303,309,315,321,327,330,386,444とRadialFarClipTests:101。旧名を維持するので既存fixture改変は不要。
- production const/predicate/TryConditionへの他のC#利用はAssets/Tools検索で未発見（新draftはworkにあるため別扱い）。

## 関連コメント

- ProjectionContract:20のcrefは新所有者へ直す。
- ProjectionContract:19-26の説明は2^20の安全マージンと2^24近辺のfloat退化を区別する。現行「2^20を超えるとm22が厳密に-1」は上限直上でも必ず退化するという誤読を招くため、「数値退化へ近づく前の保守的上限」の意味へ直す。閾値/式は変更しない。
- Global:5917-5918の「こちらを唯一の正本」は所有移動後に無効。aliasが互換用で正本はProjectionContractであることへ置換する。
- Global:5905-5916の数学的根拠を新constへ移す場合、cullNear/MaxCullingFarClip等の管理側固有文脈は契約へ持ち込まない。理論上の崩壊点と16倍marginだけを必要十分に残せる。
- predicateはfar/near比の保守的安全性だけを判定する。最大finite near/farでratioが2でも、Matrix4x4.Perspective内部のあらゆる演算まで有限である保証へ拡大しない。
- State.mdの予定/現行逆依存・直接試験未発見等は今回成功時に現状へ更新。Phase01 Historyは採取時点の記録として維持できる。

## 既存fixtureの被覆

| 観点 | 実ソース上のassert | 限界 |
| --- | --- | --- |
| 透視/正投影切替 | NearClipCameraStateTests.PerspectiveAndOrthographicSwitch(:437-480): ApplyForCamera→perspective state→orthographic state/HardwarePlaneMatches/render near/cullingMatrix標準一致→perspective復帰 | 実Camera property/stateの検査。GPU画像の同一性ではない |
| 自己中心/Observer | RadialStandardCullingRegressionTests.SelfCenteredCamera_UsesFiniteStandardCullingMatrix(:99)、ObserverCamera_UsesFiniteStandardCullingMatrix(:121) | providerで経路を指定した一時Camera。実OS SceneView操作ではない。共通helper(:333-375)でnear/far・projection同期、TryGetCullingParametersとRestoreを検査 |
| 2 Camera A/B/A | RadialStandardCullingRegressionTests.ProjectionOverride_IsRestoredPerCamera_WhenStateReturnsToSameCamera(:158)、A_to_B_to_A_ShouldKeepCameraA_Independent(:226); RadialViewScaleFeedbackTests.InterleavedCameras_PreserveOwnScaleAndReleaseSavedNear(:99-129) | M、render near、revision、restore後のauthored near更新の分離。全GPU履歴一致を証明する試験ではない |
| projection復元 | NearClipCameraStateTests.SceneViewSynchronizesAndRestoresProjectionClipPlanes(:141)、RestoreAllCameraOverrides(:265)、EndCameraRendering_RestoresGameCameraProjection(:295)、SynchronizedGameCamera_RestoresExternalCustomProjection(:408); Standard helper(:348-353) | 通常成功後の完全復元を検査。TryConditionがfalseとなったUpdateClipPlaneOverride分岐そのもののfault injectionは今回の既存fixtureでは確認できなかった |
| culling fail-open | NearClipCullingTests.CullingFarPlaneStaysNonDegenerateAtExtremeRatio(:344)、ScaleSweepRangeNeverProducesDegenerateCullingMatrix(:403); RadialFarClipTests.FarPlane_ExtremeFarToNearRatio_UsesFiniteFailOpenVolume(:88-108) | unsafe ratioでfailOpen=true/finite matrix/AABBが可視のassert。全Observer画像一致ではない |
| 無効・境界ref保持 | 新draft RadialProjectionContractTestsの12ケース | 移動前に実行してcharacterizationとする。これだけで上位Camera restoreを実行したとしない |

今回の小さな数値所有移動には既存Camera fixture+新direct契約fixtureの組合せが有効。限定GPU比較は親のNextTaskに従い別の描画証拠で閉じる。上位false分岐の直接被覆が必要になっても、Scene/Cameraへ無理なNaN注入を追加して既存Unity警告を生ませる拡大は避け、実在する入力境界から再現可能かを先に確認する。

## バイト単位の変更前確認

Globalファイルの現在SHA256:
A62C57D5E0F90853FE3ABD49A462CDD3D2B0E3851572FFEB97E43C7236EB779C

ReadAllTextした現working内容の改行計数はCRCRLF=0、通常CRLF=6142、単独LF=525。CRLF+LFが混在する。全体のGet-Content/Set-Content再書込みや改行正規化をせず、固有anchorの一致数を確認して対象byte範囲だけ置換するのが適切。変更前hash再照合と変更後diffで、予定範囲外の改行差分がないことを確認する。
