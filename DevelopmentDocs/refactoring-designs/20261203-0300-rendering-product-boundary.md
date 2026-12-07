# Omni の製品境界と保守構造

## 背景と現状
Core の配布には Python と Unity Editor の書き出し経路がある。これまで両方の依存表が Timeline と Cinemachine を要求し、Verification の Hub を必須にしていた。Sequencer のアセンブリ名は既存の Timeline 資産の互換性に含まれる。

## 過去設計と合意
2026-12-03 に利用者が実装を承認。Experimental の独立配布、Logical を座標の正本とする契約、版別変換器の選択、既存の署名・受入手順を引き継ぐ。

## 目的・提案設計
| 機能 | 配布と依存 | 確認する操作 |
| --- | --- | --- |
| Logical、Radial、URP 変換、Quick Start | Core。標準の Camera を使い、Timeline・Cinemachine・Entities を任意にする | 空の URP プロジェクトで比較シーンを取り込み、Editor と Player で対象を描画 |
| Cinemachine | Unity パッケージの導入時だけ連携アセンブリを有効にする | 追加前後のコンパイル、Observer と標準 Camera の動作 |
| Timeline | 同じ版の任意 UPM。既存のスクリプト GUID、型名、Omni.Sequencer.Runtime を保つ | 旧版のシーンと playable を更新前に保存し、連携を追加して更新。キー、バインド、代表時刻の姿勢を比較 |
| 大型シーン | Samples の unitypackage。シーンの依存と Experimental の版を案内 | 既存 Core へ追加インポート |
| DOTS | Experimental の研究用。基本描画から Entities を参照しない | GameObject と Entities から同じカメラ相対位置計算を呼ぶ |

## 影響範囲・移行手順
配布物の内容と依存を固定し、比較シーンを同梱する。Timeline と Cinemachine の依存を個別に切り離す。開発用のシーンは参照をたどって本体の収録範囲から外す。Unity 資産のメタファイルを保存し、公開型名とファイルを対応させる。計算・Unity オブジェクト入出力・版別の処理を分離する。

## テスト計画とリスク
更新前後で同じシーン・入力・フレーム区間を使う。Position3.TryDifference の通常・巨大座標・境界値と定常反復時の管理ヒープ割り当て 0 B を確認する。描画全体は確保回数・バイト数・発生元を比較する。Python と Editor の各配布物を検査し、導入、コンパイル、描画、既存資産再生の順に進める。

## 版の保守と文書
新機能は最新の正式対応系列、導入不能・描画破綻・データ破損等の重要修正は直前の正式対応系列にも提供する。正式な対応表は受入実績で更新する。利用者向け手順は Documentation、開発・受入手順は Docs を正本とし、重複文書を統合する前に参照・履歴を照合する。正式な Entities API は将来の対象とする。
