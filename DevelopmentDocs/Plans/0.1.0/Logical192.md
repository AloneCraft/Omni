# Logical の 192 bit 化（残り: 速さの確認）

`Scalar` の Q95.96（192 bit）化は実装済みで、現行の仕様は `DevelopmentDocs/OmniUniversalInvariants.md` の「座標と有限値への変換」にある。本書には未完了の手順だけを残す。完了したら本書を消す。

## 残っている手順: 速さの計測と最適化

- 状態: Player の前後比較は未実施（2026-10-09 時点で結果は 0 件）。共有 Editor のテストや他のビルドと重なると計測が始まらないため、静かな時間に回している。
- 受け入れ条件（2026-10-05 のユーザーの判断）: CosmicScale（と CosmicHierarchy）の Player で、変更前後のフレーム時間（平均・p99）の悪化が 5% 以内なら受け入れ、超えたら最適化する。5% 以内でも、ある程度は最適化する。比べる指標の中心は `cpuMainMs`。単独の Galaxy Scene は削除済み（1c156aca）なので、Galaxy の代わりをどうするかは未決。
- 比べるコミット: `f4001cb9`（手順1: 回転を 128 bit の別の型へ。Scalar は Q95.32 のまま）と `2e5dc63d`（手順2: Scalar を Q95.96 へ）。1 コミット違いなので、Scalar の拡幅だけの差を測れる。
- 計測の道具は追跡外（隔離 worktree `F:\Unity\OmniPerf192` でビルドした Player が `F:\Unity\OmniPerf192Results\<commit>\` にある。交互に 4 周する計測と集計のスクリプトはローカルの作業フォルダ）。

## 適用済みの最適化

- `Scalar.TryReciprocalSqrt`（`Quaternion.Normalize` の逆平方根）の Newton 法は、固定回数（Q.96 で 150 回）回していた。値が動かなくなった時点（不動点、または 2 周期）で止めるようにした（2026-10-09）。結果は固定回数と全入力でビット単位で一致する（保存データは変わらない）。`ScalarReciprocalSqrtTests` が境界・広い範囲の乱数・`Normalize` で固定回数の参照実装と比べる。Unity を使わない .NET の比較では、1 付近で約 80 倍、乱数の四元数の正規化で約 16 倍速い。最上位ビットが 112 以上（約 2^16 以上）の入力は 150 回以内に周期へ入らず、従来どおり最後まで回る。

## 最適化の候補（未実施。プロファイラで重い箇所を確かめてから選ぶ）

- 回転と位置の積（`RotationScalar × Scalar`）は、今は回転を 192 bit へ広げて 192 bit の積を使っている。2×3 limb の専用の積にすると速くなる見込みがある。
- `Matrix3x3` の積の展開、`WideInt` の乗算で最下位の部分積を省く、`Multiply64` のハードウェア乗算。

## 検証

- CosmicScale と CosmicHierarchy の Player のフレーム時間を、同じ条件で交互に取る（`cpuMainMs`、平均、p99）。
