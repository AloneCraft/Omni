# 実形状地表の近平面による描画欠落を修正する

## 背景

SolarSystemの固体27体への接続において、実形状メッシュのMimasで高度5mの地面がほぼ消える。元の三角形と同じ形状で接地し、描画と選択判定を一致させるという承認済み要件を維持して修正する。

## 現状の観察

Mimasの実メッシュと描画フレームのカメラを照合した独立計算では、画面格子375本中263本が同じ接地面5343へHitする。面法線と半径方向の内積は0.999743で急斜面ではない。頂点は視点面をまたぎ、カメラから約5.9〜8.9km離れるが、面への接地高度は5mである。

通常条件の対象描画寄与は3.716%。診断でRadial倍率を約9.54e-7 log2の差以内に保ち、投影Nearだけ0.3から0.003へ変更すると5mで70.188%、2mで69.946%となる。診断は元のCamera Nearと論理Nearを復元し、DiagnosticOnlyとして保存している。近平面による欠落の強い根拠であり、設定値を小さくすることを製品の解決とはしない。

証拠は `TestResults/SolarCompletion/20261028/SurfaceAccepted/mimas-camera-trace.json` と `TestResults/SolarSystem/OwnedEditorMesh/Mimas/` の各runを正本とする。CPUモデルはGPUの全packetや深度処理を再現したものではない。

## 過去設計から引き継ぐ仕様

`SolarSystemSurfaceCoverage.md`、`OmniUniversalInvariants.md`、`Architecture.md` のLogical正本、Radialの空間契約、同じ形状への接地、Hit/Miss/Unavailable、各Cameraの観測、DepthとPickingの一致を維持する。物理的な座標、mesh、尺度、照明、Near設定は修正のために変更しない。

## 目的

視点をまたぐ粗大三角形が、頂点だけを距離圧縮した後の近平面で誤って切られることを防ぐ。fragmentで求める真の深度と、元の物理三角形の透視補間を正本にする。

## 非目的

Core全shaderの投影を無条件に変更すること、Nearの恒久的な縮小、Legacy強制、面の大量細分化、形状の球への置換、合格閾値の緩和、Moon2への横展開は行わない。

## 提案設計

明示した能力Tagと既定0の汎用material属性で、fragment深度を全対象passで書けるshaderだけがopt-inする。CoreはSolar固有の天体IDやkindを知らない。SolarBodyの実形状3体だけを有効化し、SceneBuilderと既存3materialの設定を一致させる。GUIDと既存propertyを保持する。

対象の自心・透視・非剛体Radialでは、画面位置を決めるclipのx/y/wを維持し、raster用zを保守的にする。真のnear/far判定と深度書込みはfragmentで行う。正の放射倍率は頂点への視線方向を保つが、頂点間を結ぶ面と近平面との交差を保つとは限らないため、この二つを分ける。wの符号、視点面横断、非Logical、正投影、客観表示、剛体アンカー、診断による深度書込み無効化の扱いは実装と試験で明示し、非対象の既存経路を維持する。

Forward、DepthOnly、DepthNormals、shader自身のPicking/Selectionは同じopt-inと真深度の規約を使う。SV_Depthを書かないShadow等へ自動適用しない。Depth Primingの各passの計算を一致させる。

自己中心GPU pickerの代替material経路にも、元materialの能力と実効opt-inをdrawごとに渡す。submesh MPB、renderer MPB、materialの優先順位と、前のdrawの状態が残らないことを検査する。非対応をMissと断定せずUnavailableとするが、可視と選択の不整合を残したまま受入済みにはしない。

## 影響範囲

Coreの追加HLSL helper、既存Pickingの明示opt-in経路、SolarBody shader、専用3material、SceneBuilder、回帰試験と文書。Terrain/Ringと既存24体は既定0を保つ。BRG sidecarは正規生成器で更新し、生成済みshaderだけを直接編集しない。

## 移行手順

1. sourceと3materialの実体・GUID・既存property、生成器とmanifestを確認し、保全する。
2. 専用stageで候補を作り、Coreがデモを参照しないことと非opt-in経路の互換を確認する。
3. opt-in伝搬、視点面横断、深度、Pickingの短時間試験を行う。
4. 共有Editorへ一括適用し、正規sidecar生成後のshader compileと実Mimasの元Near条件を確認する。
5. Phobos/Deimos、既存球体と地形、各Pickingの影響先を確認し、所有差分だけをcommitする。
6. 最後にまとめたWindows/WebGPU buildと、それぞれの描画・着陸・操作を受け入れる。

## テスト計画

非opt-inの画像互換、opt-inの面被覆と真のnear/far clip、前後面、視点面横断、Forward/Depth/DepthNormalsの一致を確認する。Pickerは同じCameraのHit/Miss/Unavailableと対象画素、MPBの優先順位、隣接drawの状態非漏洩を確認する。Legacy/BRG、Editor/Player/WebGPUの結果は分ける。変更していない巨大地形データの全hash試験を繰り返さず、対象shaderと境界に絞る。

## リスクと対策

保守的raster化で不要なfragmentが増える可能性があるため3materialに限定する。true depthによる範囲clipと、depth書込みを持つ全対象passの整合が前提。早期Z、Depth Priming、Picking専用投影の差を実GPUで確認する。元のNearを小さくした診断や、背景だけの一致を合格に使わない。

## 未決事項

Editor D3D12では、元Near0.3・非診断・BRGのMimas/Phobos/Deimos各10段階と2m着陸、入力不変・状態復元を確認した。Mimasの5m寄与は70.188%で、形状・尺度・Nearを変更せずに復帰した。所有RTのGPU試験は同Shader Pickingと汎用PickerのID・空画素・真near/far外を検査しPassed。実効material/MPB試験はタグ値の大小文字を厳密比較した不具合で一度Failedとなり、URP SubShaderからの安定読取りと大小文字を無視する比較へ修正してPassed。警告比較は現includeを使う新旧メモリshaderのDX12・5passで同じ2件、追加0である。

実SceneView入力、Pickingの深度値そのものの一致、Player/WebGPUの受入は別工程。上記の直接Shader GPU試験を実操作の成功へ拡張しない。Player側の受入と既存非opt-inの回帰が完了するまで、製品全体の完了とはしない。

## 合意状態

ユーザーの即時実装・SolarSystem完成・不具合修正継続の指示に基づく技術的な具体化である。既存の描画・接地・選択の不変条件を維持する範囲で進める。この案について個別の新たな承認を得たとは主張しない。公開、push、既存未保存変更の破棄、別Editorやホスト入力へ範囲を拡張しない。
