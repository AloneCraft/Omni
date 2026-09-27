# Phase04 投影数値契約・Phase02証跡の独立検収

2026-09-27。対象 D:\Unity\6.6\Omni。開始時実読HEADは51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb（親が別途Phase03 commitを進行）。共有AI_RULES→実AGENTS、Docs/README、OmniUniversalInvariants、SpatialRefactor Charter/State/NextTaskを読み、production/Assets/Docs/Unity/Gitを変更せず検収した。このwork文書だけ保存した。

## 優先指摘: Stateの「実culling」は旧診断経路へ訂正が必要

Fact: Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs:6000–6001 は BuildRadialCullingMatrix を「旧カリング行列の数値診断」「Runtimeはこの行列をCameraへ適用せず、回帰テストと診断だけが共有する純粋な入口」と明記している。:6022 の定義を全Assets C#から呼んでいるのは NearClipCullingTests、NearClipCameraStateTests、RadialFarClipTests。UpstreamContractTestsにはsource検査用の文字列がある。runtime内の呼出しは見つからない。

IsCullingPerspectiveRatioSafeのproduction定義内利用:6060はこの旧診断入口に含まれる。runtimeのCamera処理は:3445/3486/3521/3543/3564でNoteStandardCullingMatrixへ進み、projection側のUpdateClipPlaneOverrideは:6210でTryConditionを実際に呼ぶ。

したがって State.md:29 の「管理クラスの実カリング判定と投影clip条件付けが同じ正本」、依存図:78の「既存culling判定」、契約表:123/依存表:143の「実culling」は、実runtimeへ旧錐台を適用していると読ませるため修正する。正確には「runtime投影clip条件付けと、旧culling行列の数値診断・互換入口が、同じ数値契約を参照する」。

同じ契約表の入力も「有限描画near/far」だけでは狭い。TryConditionは投影clip距離を条件付け、旧culling診断のpredicate入力はConservativeCullingNear/逆写像far由来の実距離をfloat化した値（Global:6027–6058）である。純粋比率契約は同じ単位を持つfloat near/farの関係だけを知り、scene bounds/Logical型/写像を所有しない。例えば「float near/far（投影clip条件付け、または旧実距離culling診断）→比率判定。TryConditionだけがnear固定でfarを縮小」と分けると正確。

この訂正は以前の本担当review-before/final-reviewにもあった「実culling」という説明を訂正するもの。過去のAI説明を事実として固定せず、現在の実call graphを優先する。production変更は不要で、数値所有移動・runtime TryCondition利用・保存された試験成功は無効にならない。

## 数値契約と互換性: 問題なし

- 現行 RadialProjectionContract.cs と Global.cs、および恒久 RadialProjectionContractTests.cs は git diff 51a2ec1f で差分なし。
- git show 51a2ec1f により移動前後の実差分を実読。公開API/serialized field/Component/namespace/assembly/GUID変更はない。新constはinternal、旧internal const/methodは維持し、唯一private helperをGlobalから削除した。
- ProjectionContract:36 に正確なfloat 2^20=1_048_576fを所有。Global:5918–5919はconst alias。Global:5924–5927は引数をそのまま転送する互換入口。
- ProjectionContract:41–50はpositive finite near/far→far>near→float ratio=far/near→positive finite ratioかつratio<=上限という元の評価順。double、epsilon、除算の乗算比較への変形、丸めの変更なし。
- :57–76のTryConditionはsafeなら入力farを変更せずtrue。unsafeで有効なfar候補ならnear*2^20へ縮小する。ref farへの唯一の代入は全検査成功後:75なので、false時のNaN payload/-0等のbitを変更しない。
- Globalへの実行参照は消えている。ProjectionContractに残るGlobal名は互換警告のXML説明だけ。型にmutable state、static initializer、Camera/Shader API呼出しはない。
- Global:6210の実runtime TryCondition利用とfalse→RestoreClipPlaneOverride→return、旧診断:6060のfalse→finite fail-open matrixは元のまま。
- 2^20は安全余裕を持たせた保守的上限であり、閾値直上が必ず行列退化する意味ではない。最大finite near/farで比が2のケースを含め、比率predicateを任意Matrix4x4中間演算の有限保証へ拡大しない。

現在のSHA256は適用時candidate/applied.jsonのCandidateHashと一致:

| production | 現在SHA256 |
| --- | --- |
| RadialProjectionContract.cs | 5D87C6054F6C78656C07E3ED3D49492949D3FC53FA4E5FBFFB8E26C6F5630C00 |
| Render/RadialGlobalRenderSystem.cs | 96EB986B88544D7F31F3734A1763D5EC0DFC78C736AA981E9E8E41803AAA7794 |

51a2ec1fとの差分検索でAssets/Omni、ProjectSettings、Packagesにも追加差分なし。現在sourceが検証後に別挙動へ変更された兆候はない。

## 元JSON/XML/log/bin照合

正本Run directory: TestResults/SpatialRefactor/Phase02-20260927。保存版History/20260927-Phase02/verification-summary.jsonとRun側verification-summary.jsonはSHA256 AC5F70494A08938513C22AC18B6FBF8B6394A1E309DAE728B3E511B231D99271で一致。

| 証跡 | 今回のread-only確認 |
| --- | --- |
| baseline/candidate near-clip-culling/results.xml | 各8 Passed / failed0 / skipped0 |
| baseline/candidate radial-far-clip/results.xml | 各9 Passed / failed0 / skipped0 |
| baseline/candidate logical-projection/results.xml | 各29 Passed / failed0 / skipped0 |
| baseline/candidate projection-contract/results.xml | 各12 Passed / failed0 / skipped0 |
| 上記8個のsummary.json | XML件数・passed値・全test fullname集合が一致。responseSucceeded=true、xmlWrittenUtcはstartedUtcより後 |
| 成功GPU baseline | verification-summaryのgpuBaselineXml=baseline/projection-gpu-lit-emission/results.xmlを実読、1 Passed/failed0/skipped0 |
| 成功GPU candidate | candidate/projection-gpu/results.xmlを実読、1 Passed/failed0/skipped0 |
| baseline/candidate logical-math.log | 両方 PASS bits=128 fractional=32 checks=2241、Managed core allocation /100: 0 bytes |
| baseline/candidate gpu/report.json | 320×180、Direct3D12、capturesCompleted=true。Standard/Radialともnear赤2916/2916、far青2970/2970の全対象内部陽性。renderedNear=1、renderedFar=500 |

合計は各58件＋別GPU各1件。古いbaseline/projection-gpu/results.xml等の失敗を成功基準として集計していない。

保存済みbinを現在再ハッシュした結果、全4組が前後・verification-summaryの記録と一致。全ファイル1,900,808 bytes。

| bin | baseline=candidate SHA256 |
| --- | --- |
| radial-far-blue.bin | DD951944CDF00F588D811465D36592086035D029965F289929AF9BEE4465AB46 |
| radial-near-red.bin | 83DF266F5C082DD012DC4773089451C545D3D7ED8C1B7DFBEFE667634BAFE844 |
| standard-far-blue.bin | 5722B86AD40A0462A42A395F2B1F9D84001C56C4E56AC2949CBEBD31F4EE2643 |
| standard-near-red.bin | 317F7097C8EC670CB2269F6EB4216F530ADF989B92EDEA955198F18BB64C560D |

保存source VerifiedGpuFixture.cs.txt:291–319を実読。binはwidth/height、RGBA色列、depth入力Color列、bool mask列を保存し、candidateではbaselineとのSequenceEqualを要求する。byte数は8+320*180*(16+16+1)と一致する。:102–107がgenerated Litと固定2平面、:212以降が黒金属/emissionの設定。陽性を満たす同じfixtureで比較した限定証拠として対応する。

History/20260927-Phase02/compile-evidence.txtには最後のTundra成功が7948行として残り、summaryのlatestTundraLine=7948と整合。C# error0/changedSourceWarnings=[]という保存集計と矛盾する新しいソース変更はない。今回Unityを起動・実行して最新compileを測り直したものではない。

## 保証範囲とState整理

- 数値58件には直接境界/bit保持/GCと、透視・正投影、自己中心/Observer、2Camera、復元、ViewScale feedbackの既存試験が含まれる。実際の29件XML fullnameで確認した。
- 限定GPUは所有Game Camera/native Renderer/安全比率near1 far500の描画維持を示す。unsafe-clamp経路の全GPUや全BRG/Shader/SceneView/Playerを示さない。Stateは既にこの限定を記述している。
- TryCondition false→上位Camera restoreへの追加fault injectionはNOT RUNという既存限界を維持する。関数ref保持の直接characterizationと上位正常復元の別試験を同一視しない。
- SH方向/APV GPU/streaming/ベイク/性能、生成Unlit観測、旧Logical128 checker失敗は今回解決したものとして扱わない。
- Phase03コミットが完了した時点でState:25とNextTaskの「Phase03未コミット」、Phase04未開始/次候補という作業状態は親の最終整理で更新する。検収開始時HEADがまだ51a2ec1fだったため、その時点では矛盾ではない。

判定: productionに必須修正なし。現在Stateの旧culling診断を実runtime cullingと呼ぶ説明だけを訂正し、既存の証跡・限定保証を維持して本整理を閉じられる。追加のUnity/GPU再実行は不要。