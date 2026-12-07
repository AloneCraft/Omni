# Asteria Street の Android／Mech

統合計画の承認範囲は、既存配置へ Android と Mech を置き、手元の Idle・Walk_InPlace をその場で再生するローカル実装。後続の明示指示により、この承認済み作業の限定commitを行う。歩行ルート、公開アップロード、pushは含めない。

## 実装契約

- `AsteriaStreetActorLayout` が12 Android と2 Mechの配置・初期motionを定義する。元FBXは変更せず、生成Prefab・再束縛clip・SOを使用する。
- Actor rootを独立したLogical scene rootとし、Siteの位置・基底を正本にする。root有効化後にSite正本TRSを再同期してから `FiniteSkinnedPresentation` を有効にする。Unity native rootは有限な表示用placeholderであり、raw Logical座標の代替ではない。
- Graphはmanual評価。短期Hideではroot・Graphとraw TRSを保持し、30 Play frame後に破棄する。Streetのdisable時はGraphを即時解放し、enable時は直前にshownだった場合だけ戻す。
- `Asteria.unity` はActor SOとAndroid／Mechの正面補正（両方identity）、FacingValidated、Enabledを保存している。保存設定からの通常Playで12体のIdleと2体のWalk_InPlaceを確認した。未検証の向きは自動表示しない。診断用 `street:actors:configure` は非永続で、Sceneを保存しない。
- `AsteriaStructure` のKind4をActorの照明経路にする。主星、BH、通りの線光源、共通の露出補償を使う。UV0をそのまま使用し、既存KitのUV1／UV2分類へ入れない。
- AndroidのORMは確認済みPNGの R=AO、G=roughness、B=metallic。法線は既存のUnity用画像を使う。Mechの意味が未確定なNMR／ORMは接続せず、metallic=0、roughness=.5、AO=1を元材質の範囲として使う。
- 照明は既存AsteriaのBlinn-Phong等による近似。URP LitのGGX等価ではない。新しいActor shadow方式は実装していない。Nativeのplanet-relative位置補正はKind4内に限定し、他の既存Common利用箇所の受入へ広げない。
- `upgradeactorscenelighting` はEdit Modeで所有3MaterialのGUIDを保って移行する。Material／SO／subasset／Importerの事前dirtyを拒否する。既存Kind4の再実行は入力・参照・設定一致を確認して無変更で返す。元FBX、Prefab、Sceneを再生成・保存しない。

## ローカル入力と保存物

生成Prefabは元FBXのvariantで、meshを自己完結して内包していない。生成したStreetActorsの50ファイルに加え、Git対象外の元Android／Mech FBXと、GUID・Importer設定を保持する対応metaが必要になる。入力のproject相対path・SHA256・サイズ・GUIDは `DevelopmentDocs/LocalAssets/AsteriaStreetActorInputs.json` に記録する。元入力4点はローカルの保全コピーとhash一致を確認し、LocalAssets全体を追跡対象へ変更しない。

保存済みActor catalogのlitMaterialsとradialMaterialsは、Kind4のAsteriaStructureを使う同じ3 Materialを参照する。生成manifestに残る別のRadial URP Lit Materialは、この保存済みcatalogから参照しない。再生成時の経路は別に確認が必要である。

コード依存を分けたチェックポイントは、HEADへ必要差分を重ねた隔離C#コンパイルを確認する。これだけでUnity import・Shader・描画・生成物再構築の受入とは扱わず、保存済み14体の実行結果との対応と、未完了の品質Gateを明記する。

## 受入境界

Actorの14体・Graph・finite readiness、Hide／discard／disable／enable時のraw保持と、実カメラでの描画を別々に確認する。原点と遠方の自己比較だけでは、姿勢・足・高さの正しさを受け入れない。SSAO有効時のNative対照とのRGB差、足と床の一致、Player／WebGPU、GPU費用は独立したGateである。向き補正の保存とDX12の通常Playは確認済みだが、これらの未完了Gateを代替しない。

実行結果の正本は `TestResults/ChatConsolidation/20261026-163640/WorkLedger.md` と各Runのmanifest・JSON・XML。診断cameraによる頂点入力やAPI試験を、元の描画やOS入力の成功と同一視しない。
