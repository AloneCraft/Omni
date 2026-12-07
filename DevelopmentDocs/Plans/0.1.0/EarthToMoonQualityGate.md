# Earth to Moon デモ仕様と検証

## 範囲

Earth to Moon は、地表から月軌道規模までを Logical 座標、Radial 表示、Planet Surface を用いて連続的に扱うデモである。Scene、Timeline、カメラ操作、表示対象はデモ Scene と対応コンポーネントが正本であり、本書は利用上の契約だけを記載する。

## 現在の構成

- 時間進行とカメラ遷移は Scene の Timeline／Logical binding によって制御する。
- 天体の位置と姿勢は Logical 座標を正本とし、Unity の有限座標は表示境界で生成する。
- 月面は VG の地形で描き、月全体の標高は Moon デモと同じパック、着陸地点は SLDEM を使う（2026-11-12 から。`EarthToMoonDesign.md` の「月面の高さ」）。データの出典と配置は [月の基礎データの台帳](../../../ExternalData/Moon/base-data.manifest.json) を正本とする。地球は単色の Radial Lit 球と局所の地面で表す。
- Material と Radial 描画の変換は生成契約を満たすものを使う。[RadialGenerator](../../RadialGenerator.md) を参照する。

## 受入時の確認

Player で、時間進行、カメラ遷移、Logical 座標からの投影、地表 LOD、Material、入力経路を分けて確認する。画像が似ていることだけでは受入にしない。Gate と証拠の扱いは [Verification](../../Verification.md) を参照する。

## 既知の制限

影は、このデモの見た目と受入条件で有効性を確認できた経路だけを根拠に扱う。無効または未検証の Shadow 経路を、見た目の代替結果で有効とみなさない。
