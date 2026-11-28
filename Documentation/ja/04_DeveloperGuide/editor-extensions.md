---
id: developer.editor-extensions
status: draft
description: "Omni の Editor に、利用者が使ってよい正式な拡張点があるかを実装で調べた結果と、公開 API を使って自作の EditorWindow を作る方法を示します。Manager のタブの追加などは、現時点では正式にはできません。"
---
# 独自の Editor 拡張を作る

**結論: Omni 0.1 には、利用者が使うための正式な Editor の拡張点がありません。** Omni Manager のタブを足す入口も、Scene View の表示を差し替える入口もありません。できるのは、Omni の公開 API を呼ぶ、自作の `EditorWindow` やメニュー項目を作ることです。このページは、実装を調べて分かったことと、できる範囲を示します。

このページの内容は、ソースの読み取りで確かめたものです。実際に別のプロジェクトから組み込んで動かす確認は、していません(未検証)。

## 要点

- 正式な拡張点は無い。API リファレンスに載っている Editor の型は、ビルド、描画方式の設定、照明の準備、シェーダーの変換の登録用の資産、不具合の報告だけです。
- Omni Manager のタブは、利用者が足せません。タブの一覧は、ウィンドウの中で固定です。
- Scene View の表示の状態は、コード上は `public` の型で読めますが、正式な公開 API ではありません。
- 自作の `EditorWindow` から、API リファレンスの型を呼ぶことはできます。

## 調べたこと

| 調べた対象 | 分かったこと | 判定 |
| --- | --- | --- |
| Omni Manager のタブ(`IOmniManagerTab`) | インターフェースは `public` ですが、タブの一覧は `OmniManagerWindow` が `OnEnable` で固定の 4 つ(Materials、Shaders、Bake、Scene BRG)を作ります。タブを追加する登録の入口は、ありません | 拡張点なし |
| `Editor/Manager/Extensions` フォルダー | 中身が空です(`.meta` だけ) | 拡張点なし |
| Scene View の表示の状態(`OmniViewState`、`OmniViewStateRegistry`) | クラスは `public` です。ただし API リファレンスに載っておらず、安定を約束した公開 API ではありません | 正式ではない |
| Editor の設定(`OmniEditorSettings`) | `internal` です。ほかのアセンブリから使えません | 使えない |
| Manager のウィンドウ(`OmniManagerWindow`) | `Open()` と `OpenAndHighlight(string)` が `public` です。ただし API リファレンスに載っていません | 正式ではない |
| 公開 API として載っている Editor の型 | `OmniRadialBuildPreparation.Prepare`、`OmniRenderingModeSettings`、`OmniIssueReport`、照明の準備の `TryEnsureContract`、変換の登録用の資産 3 種 | 使ってよい |

### Manager のタブについて

`IOmniManagerTab` のソースの説明には、「新規タブを追加するときは、`OmniManagerWindow.s_Tabs` に追加してください」と書かれています。しかし、`s_Tabs` という名前のメンバーは、いまの `OmniManagerWindow` にありません。タブの配列は、`OnEnable` の中で `new IOmniManagerTab[] { ... }` と作られる、ウィンドウの内部のものです。したがって、この説明は、いまの実装と合っていません。**利用者は、この説明を拡張点の案内として読まないでください。**

## できる範囲: 公開 API を使った自作のウィンドウ

自作の `EditorWindow` から、API リファレンスの型を呼べます。

- `OmniRenderingModeSettings`: 描画方式の記録を読む・書く。
- `OmniRadialBuildPreparation`: ビルドの前に対数版を準備する。
- `OmniIssueReport`: 不具合の報告の撮影を自動で行う。
- `RadialCamera`、`RadialCameraToggle`、`Omni.Logical` の型: Scene のカメラや Logical Transform の操作。

使い方は、[Editor API の使い方](editor-api.md) と [C# から Omni を制御する](csharp-control.md) を見てください。

```csharp
#if UNITY_EDITOR
using Omni;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;

public sealed class MyOmniPanel : EditorWindow
{
    [MenuItem("Tools/My Project/Omni Panel")]
    private static void Open()
    {
        GetWindow<MyOmniPanel>("Omni Panel");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("描画方式の記録", OmniRenderingModeSettings.Mode.ToString());

        using (new EditorGUI.DisabledScope(Camera.main == null))
        {
            if (GUILayout.Button("Main Camera に RadialCamera を付ける"))
            {
                RadialCamera.GetOrAdd(Camera.main);
            }
        }
    }
}
#endif
```

- 自作のコードを、独自の `asmdef` に置くときは、Omni.Manager(Editor)や Radial.Runtime(Runtime)のアセンブリへの参照を足します。参照を足さないと、`Omni` の型は見えません。
- Editor のコードは、`Editor` フォルダー、または `includePlatforms: Editor` の `asmdef` に置きます。

## 正式ではない入口を使う場合

`OmniViewState`、`OmniViewStateRegistry`、`OmniManagerWindow.Open` は、コード上は `public` です。たとえば、`OmniViewStateRegistry.GetOrCreate(sceneView)` で Scene View ごとの表示の状態を取り、`SceneViewMode` や `ComparisonMode` を読み書きできるように見えます。

ただし、次の点を理解したうえで使ってください。

- API リファレンスに載っていません。**将来の版で、名前や挙動が変わる可能性があります。**
- 状態は、Scene View ごとに Editor のセッションへ保存される値と結び付いています。外から書き換えたときの、表示の更新や保存への影響は、確かめていません(未検証)。
- 不具合が出ても、サポートの対象にならない場合があります。

## 注意

- **Omni Manager のタブを足す方法は、ありません。** 自作の `EditorWindow` を別に作ってください。
- **名前空間 Omni.Editor.State の型を、正式な API として使わないでください。**
- **自作のコードで、Omni が生成した資産(`Assets/Radial` など)を書き換えないでください。** 変換器が作り直します。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| タブのインターフェース | `Assets/Omni/Core/Editor/Manager/OmniManagerTab.cs` | `IOmniManagerTab` |
| タブの一覧が固定であること | `Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs` | `OnEnable`、`m_Tabs`、`Open`、`OpenAndHighlight` |
| 拡張点のフォルダーが空であること | `Assets/Omni/Core/Editor/Manager/Extensions` | (`Extensions.meta` だけ) |
| Scene View の表示の状態 | `Assets/Omni/Core/Editor/State/OmniViewState.cs`、`OmniViewStateRegistry.cs` | `OmniViewStateRegistry.GetOrCreate`、`OmniViewState` |
| 内部の設定 | `Assets/Omni/Core/Editor/State/OmniEditorSettings.cs` | `internal sealed class OmniEditorSettings` |
| 正式な公開 API の範囲 | `Documentation/Tools/ApiGenerator/public-api.yaml` | `csharp` の `Editor` の区分 |

## 関連

- [Editor API の使い方](editor-api.md)
- [Runtime API の使い方](runtime-api.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [Scene View](../02_UserGuide/scene-view.md)
- [API リファレンス(Editor)](../APIReference/CSharp/Editor/index.md)
