# Grass の実Scene共通1e21：静止描画の境界確認

全7ルートのLogical raw座標へ同じ1e21を加え、CameraとGrass所有者の両方が対象であることを事前に検査した。`actual-huge-shift-proof.json`には移動後もCameraが1000000000000000003112、所有者が1000000000000000004096であることを記録している。

通常のUnity Camera入力は巨大座標で(0,0,0)のplaceholderを読み、CPU視錐台/Computeが近距離とは異なる対象を選ぶ。明示登録した所有者のnativeフレームとLogicalのCamera差から通常座標のCamera位置・View・視錐台を求めると、近距離とのRGB全画素差は0になった。旧入力の画像は170,424画素異なり、GPU引数は322,851から642,196へ回復した。

巨大座標で草152,512画素、草の影24,493画素、霧と太陽影強度1。巨大座標での非表示復帰は差16超0、近距離復帰はRGB差0。全Logical raw座標と元入力を復元した。

- 01-near-anchored-all.png：近距離の基準。
- 02-huge-original-camera-input.png：Unity Camera入力のままの巨大座標。
- 03-huge-logical-camera-input.png：Logical差からCamera入力を求めた巨大座標。基準と全RGB一致。
- 04/05：草の影だけを除く対照と、草を非表示にする対照。
- 06/07：巨大座標での復帰と近距離への復帰。

時刻を固定した描画検査であり、native Physics、操作中の移動、複数Camera、Observer、初回から巨大座標で生成するシーン、正規生成・Playerを確認済みとは扱わない。13の対象漏れ、14/15の工程期限による失敗は元の結果を保持し、成功へ置き換えていない。
