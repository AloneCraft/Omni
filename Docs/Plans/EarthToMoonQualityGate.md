# Earth to Moon — Primitive / Lunar Quality Gate

ユーザー承認済みの計画に基づく最初の実装段階。地球・月の固定実距離配置、月全景から人間スケールへの連続移動、字幕・音・UI、自由カメラ、Timeline Scrub、Windows 実行版を対象とする。

月側の人間による Quality Gate が完了するまで、地球側施設を含む全編制作と高品質アセット段階へ進まない。

## 不変条件

- Omni Core を変更しない。位置・回転の正本は Omni.Logical。
- 地球・月の半径と中心間距離は CelestialCatalogRuntime から取得する。
- 全体は一つの論理世界。縮尺を変えた別世界への切り替えを行わない。
- Cinematic カメラと自由操作の書き込みを排他制御する。
- 全編は承認後に約270秒へ拡張。今回は地球―月間の移動確認と約85秒の月側シーケンスを先に完成させる。
- 人間による確認を合格扱いにしない。検証結果と制限を記録する。

## 科学・表現の区別

- 共有カタログの地球半径6,371,000 m、月半径1,737,400 m、中心間距離384,400,000 mを採用。
- 平均半径の球、固定配置、固定照明は科学的近似。
- 航路・移動時間・カメラ補間は演出。
- 月面施設、昇降施設はSF人工物。クレーターと岩は手続き生成した仮地形。
- 外部の高品質素材・巨大データセットは追加しない。

## 出典

- https://ssd.jpl.nasa.gov/planets/phys_par.html
- https://ssd.jpl.nasa.gov/sats/phys_par/
- https://science.nasa.gov/moon/facts/

制作結果・操作方法・測定結果はデモフォルダの README と Logs/EarthToMoon に記録する。
