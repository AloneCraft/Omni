# Saturn デモ再設計: 保護ベースライン

記録日時: 2026-08-27 (Asia/Tokyo)

## Git 基準

- HEAD: `8c3762278407f9b6e63fb9847a9f8fe34f89ca88`
- この記録では commit、stash、reset を実行していない。
- 未コミット変更はユーザーの作業として扱い、Saturn 実装では上書きしない。

## 記録時の未コミット差分

- `Assets/Scenes/Galaxy/Galaxy.unity`
- `Docs/Plans/SaturnDemoDesign.md`
- `Omni.slnx`
- `ProjectSettings/UnityConnectSettings.asset`
- `Assets/Omni/Runtime/Sequencer.meta` と `Assets/Omni/Runtime/Sequencer/`（未追跡）

## 対象ファイル SHA-256

| パス | SHA-256 |
| --- | --- |
| `Assets/Scenes/Galaxy/Galaxy.unity` | `A30B99F61D330AF28B06FDF513492817613F5958CE331F2A229CE4107B6B94DC` |
| `Docs/Plans/SaturnDemoDesign.md` | `0D774B0C0AD071D3D75AAB0DD89A8B0118F85302F4C4725C8DF597A5F4A1942E` |
| `Omni.slnx` | `EC1400FB9237D2DCBCD934DF9ED7B58E0CD9D3357759BB66DCDD6A1C913BC50B` |
| `ProjectSettings/ProjectSettings.asset` | `7ACED9B3D6625E5DC93A2C07190A6E663BFDA0F00B674D53D606FDD30DC52E49` |
| `ProjectSettings/UnityConnectSettings.asset` | `98F142992D8A623501C99648E1B7363ADCA08B67BB50390B566DF368D00BC9A0` |
| `Assets/Omni/Runtime/Sequencer.meta` | `2643E9BD8D74CC2426E4F25D0D42A45C820EBDA64BC91EE789B4B15FB942D507` |
| `Assets/Omni/Runtime/Sequencer/Omni.Logical.PoseBakeChannel.cs` | `3A049DF2B8EE9EB99CB90F9AAB418C846184AE534CCFA5BB9CB860CA9ED9A772` |
| `Assets/Omni/Runtime/Sequencer/Omni.Logical.PoseBakeRejection.cs` | `26A499D8EB268FC881234CC8DC92B341E33D445A2CABA696F66E437C78EB77B8` |
| `Assets/Omni/Runtime/Sequencer/Omni.Sequencer.Runtime.asmdef` | `31B0EEEDE6BC6226EFC1B9CAC413532398E1935393A6EB7CDA39562F74103A4D` |

## 資産ロック方針

v1 の外部音源・画像はまだ作業ツリーへ取り込まれていない。導入時は
`SaturnAssetManifest` に URL、規約 URL、取得日、生成日、SHA-256、クレジットを記録し、
不足している必須参照は Release Validation を失敗させる。VOICEVOX Engine、音声モデル、
ネットワーク取得処理は Player に含めない。
