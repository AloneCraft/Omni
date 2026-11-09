# Grass のCompute入力深度の整合：隔離近距離で確認

通常投影のchunkDepthと、Omniの写像されたsceneDepthを比較していた。両方を物理のraw深度へ揃えるため、実際に使用したCameraの曲線・投影Z行・視線を受け取り、sceneDepthを逆写像して通常投影で符号化し直した。既存の遮蔽判定と物理raw深度biasは保持し、影・霧も保持した。

同一プロセスのForward写像だけの状態ではGPU描画数26,423。入力深度を整合させると642,196へ戻り、草の有無151,396画素、草の影の有無23,020画素。反復、非表示からの復帰、元Shaderへの復帰はそれぞれRGB差16超の画素0。Cameraに対応したパラメータの結合は768回を観測した。全入力復元と元サンプルのハッシュ不変を確認した。

`radial/00b-forward-only.png` と `radial/01-native-all.png` が同時刻・同じ構図の変更前後。`02-native-no-grass-shadows.png` は草を残して影だけを除いた対照、`03-native-grass-off.png` は草の非表示対照。native-referenceは別プロセス・別時刻なので、標準との厳密な色・画素一致の判定には使わない。

この成功は専用コピーのD3D12・自己中心・有限native worldの近距離条件。製品のMaterial収集・正規生成・Runtime配布への反映は未実施。巨大Logicalアンカー、複数Camera、Observer、履歴、任意投影を対応済みとはしない。

元09の中断と10の監視期限によるFailedは保存している。11は通常処理の実完了を境に撮影用の有限60秒監視へ一度だけ切り替え、全体240秒上限を保持した。Shaderコードは変更していない。
