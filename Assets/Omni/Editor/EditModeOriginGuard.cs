using Omni;
using Omni.Core;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>
    /// Edit Mode での Float Origin リベースを安全に許可するための番人です。
    /// <para>
    /// <see cref="LogicalFloatOriginRebaseSystem"/>のクラス doc が「かつての
    /// <c>AllowEditModeRebase</c>には保存の瞬間に Origin を0へ戻す仕組みが無かった」と
    /// 明記している、その欠けたピースがこのクラスです。保存直前・アセンブリリロード直前・
    /// Play Mode 突入直前・Editor 終了時の4つの境界で、<see cref="LogicalFloatOrigin.Origin"/>が
    /// 0 でなければ必ず0へ戻してから抜けます。これによりディスクへは常に
    /// <c>Origin == 0</c>（＝実座標）の状態で書き出されるため、Edit Mode でリベースしても
    /// 実座標が失われません。
    /// </para>
    /// <para>
    /// <b>巻き戻しは専用のスナップショットを持ちません。</b>
    /// <see cref="LogicalFloatOrigin.SetOrigin"/>を呼ぶだけで、既存の
    /// <see cref="LogicalFloatOriginRebaseSystem.OnOriginChanged"/>が Play Mode で毎フレーム
    /// 行っているのと全く同じ経路（デルタの加算・有限性検証・原子性の担保）でルートを
    /// 逆シフトできます。個別に位置を退避re-storeする独自ロジックを持つと、セッション中に
    /// ユーザーが手動で行った編集をこの経路が知らずに巻き戻してしまう恐れがありますが、
    /// この方式なら「今の Transform 値」を起点にするため手動編集も含めて正しく往復します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class EditModeOriginGuard
    {
        /// <summary>
        /// 境界での強制巻き戻し中だけ true にします。<see cref="OmniEditorSettings.EditModeOriginRebaseEnabled"/>
        /// が既にオフでも、境界の安全性はトグルの状態に関わらず保証する必要があるためです
        /// （オフにした直後に Origin がまだ非ゼロのまま保存されるケースを守ります）。
        /// </summary>
        private static bool s_ForceAllow;

        /// <summary>保存の巻き戻し～復元をまたいで往復させるための一時状態です。</summary>
        private static bool s_RevertedForSave;
        private static double3 s_OriginBeforeSave;

        /// <summary>
        /// <see cref="OmniEditorSettings.EditModeOriginRebaseEnabled"/>を反映した、
        /// 「能動的にリベースしてよいか」です。<see cref="SceneViewOriginFocus"/>はこちらを見ます。
        /// </summary>
        internal static bool IsEnabled => OmniEditorSettings.instance.EditModeOriginRebaseEnabled;

        static EditModeOriginGuard()
        {
            // Runtime アセンブリは Editor アセンブリを参照できないため、フック越しに委譲します
            // （RadialGlobalRenderSystem.SceneViewDriverProvider と同じ形）。
            LogicalFloatOriginRebaseSystem.EditModeRebaseArmed = () => IsEnabled || s_ForceAllow;

            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.quitting += OnQuitting;
        }

        /// <summary>
        /// 保存直前。Origin を0へ戻してから実際のシリアライズへ進ませます。
        /// 複数シーンの一括保存では sceneSaving が複数回発火しますが、最初の1回だけ
        /// 巻き戻せば全ロード済みシーンのルートがまとめて動くため、2回目以降は無視します。
        /// </summary>
        private static void OnSceneSaving(Scene scene, string path)
        {
            if (s_RevertedForSave)
            {
                return;
            }

            s_OriginBeforeSave = LogicalFloatOrigin.Origin;
            if (s_OriginBeforeSave.Equals(double3.zero))
            {
                return;
            }

            s_RevertedForSave = true;
            SetOriginForced(double3.zero);
        }

        /// <summary>
        /// 保存直後。<see cref="IsEnabled"/>が有効な間だけ、巻き戻す前の Origin へ復元して
        /// 編集を継続できるようにします。
        /// <para>
        /// 無効の間は Origin=0 が定常状態なので復元しません。ここで無条件に復元すると、
        /// トグルを無効化する前に残っていた非ゼロの Origin（無効化しただけでは 0 に戻らない）を
        /// 保存のたびに呼び戻してしまい、LogicalTransform の表示が保存直後だけまた
        /// ずれるという不具合になります。無効な間の保存はこれを消し去るきっかけでもあります。
        /// </para>
        /// </summary>
        private static void OnSceneSaved(Scene scene)
        {
            if (!s_RevertedForSave)
            {
                return;
            }

            s_RevertedForSave = false;

            if (!IsEnabled)
            {
                return;
            }

            SetOriginForced(s_OriginBeforeSave);
        }

        /// <summary>
        /// アセンブリリロード直前。ドメインリロードでこのクラス自体の static 状態が消えるため
        /// 復元はできませんが、それでよいものです。リロード後は Scene View がまだ Origin から
        /// 離れた位置にいれば、次のフレームで <see cref="SceneViewOriginFocus"/> が改めて
        /// リベースします（見た目は一瞬 Origin へ戻ってから追従し直すだけです）。
        /// </summary>
        private static void OnBeforeAssemblyReload()
        {
            SetOriginForced(double3.zero);
        }

        /// <summary>
        /// Play Mode 突入直前。このプロジェクトは Domain Reload / Scene Reload の両方を
        /// 無効化しているため、ここで戻さないと Transform は非ゼロ Origin ぶんシフトされたまま、
        /// <c>LogicalFloatOrigin.Origin</c>のbookkeeping だけが
        /// <see cref="LogicalFloatOrigin.Origin"/>の <c>RuntimeInitializeOnLoadMethod</c>によって
        /// 0へ戻り、世界が分裂します。
        /// </summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                SetOriginForced(double3.zero);
            }
        }

        /// <summary>Editor 終了時。開いたままのシーンを実座標の状態で終えます。</summary>
        private static void OnQuitting()
        {
            SetOriginForced(double3.zero);
        }

        /// <summary>
        /// <see cref="OmniEditorSettings.EditModeOriginRebaseEnabled"/>の設定に関わらず、
        /// このメソッド呼び出しの間だけ強制的にリベースを許可して Origin を変更します。
        /// <para>
        /// Origin変更に伴うルートシフトは、対象がロード済みシーン全体（今まさに保存対象の
        /// シーンだけではない）に及びます。巻き戻し→復元の往復だけで元の値に戻る変更でも
        /// Unityはdirtyフラグを立てるため、これに関わったシーンは往復後に「未保存の変更あり」
        /// 表示になり得ます。Unityにはシーンのdirtyフラグを保存せずに解除する公開APIが
        /// ないため（<c>EditorSceneManager</c>には<c>MarkSceneDirty</c>しかなく、
        /// <c>ClearDirtiness</c>系は<c>PrefabStage</c>専用です）、これは抑止せず許容します。
        /// 実座標が失われないという安全性には影響しません（dirtyフラグは表示上の見た目だけの
        /// 問題で、次に実際に保存すれば解消します）。
        /// </para>
        /// </summary>
        private static void SetOriginForced(double3 newOrigin)
        {
            if (LogicalFloatOrigin.Origin.Equals(newOrigin))
            {
                return;
            }

            s_ForceAllow = true;
            try
            {
                LogicalFloatOrigin.SetOrigin(newOrigin);
            }
            finally
            {
                s_ForceAllow = false;
            }
        }
    }
}
