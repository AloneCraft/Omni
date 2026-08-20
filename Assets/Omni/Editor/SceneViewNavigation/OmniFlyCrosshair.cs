using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Fly Navigation中、画面中央にクロスヘアを表示します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 仕様§4.1「RMBを押している間、画面中央にクロスヘアを表示する」の実装です。
    /// <see cref="OmniSurfaceRaycast"/>は既に<c>camera.transform.forward</c>を基準に
    /// 画面中央からRayを飛ばしていますが、それを可視化する処理が無かったため、
    /// ユーザーが「Nav表示が何を測っているのか分からず、常に変化しているように見える」
    /// という指摘を受けて追加しました。
    /// </para>
    /// <para>
    /// <b>Hit有無で見た目を変えます。</b>表面を捉えているときは実線、捉えていないときは
    /// 薄い表示にします。<see cref="OmniNavigationState.HasCentreHit"/>は
    /// <see cref="OmniNavigationDriver"/>が中央Rayの判定と同時に更新しているものを読むだけで、
    /// ここで別途Rayを飛ばし直すことはしません（同じ判定結果を共有するため、表示と実際の
    /// 挙動が食い違うことがありません）。
    /// </para>
    /// <para>
    /// <b>GUI座標へ描きます。</b>3D Handlesはnear/far clipに縛られ、Omniが扱う距離では
    /// 使えません（<c>OmniSelectionOutline</c>のdocと同じ理由）。
    /// <c>SceneViewLogicalViewportController.DrawPrecisionFallbackStatus</c>と同じ
    /// <c>Handles.BeginGUI()</c>パターンを使います。
    /// </para>
    /// </remarks>
    internal static class OmniFlyCrosshair
    {
        /// <summary>クロスヘアの半分の長さ（ピクセル）です。</summary>
        private const float HalfLength=8.0f;

        /// <summary>中心の隙間（ピクセル）です。中心に対象が隠れないよう空けます。</summary>
        private const float Gap=3.0f;

        private static readonly Color HitColor=new(1.0f,1.0f,1.0f,0.9f);
        private static readonly Color MissColor=new(1.0f,1.0f,1.0f,0.35f);

        /// <summary>
        /// クロスヘアを描きます。Repaint以外のイベントでは何もしません。
        /// </summary>
        internal static void Draw(SceneView sceneView,OmniNavigationState navigation)
        {
            if(Event.current==null||Event.current.type!=EventType.Repaint)
            {
                return;
            }

            if(sceneView==null||sceneView.camera==null||!navigation.IsFlying)
            {
                return;
            }

            float centreX=sceneView.camera.pixelWidth*0.5f;
            float centreY=sceneView.camera.pixelHeight*0.5f;
            Color color=navigation.HasCentreHit?HitColor:MissColor;

            Handles.BeginGUI();
            Color previous=Handles.color;
            Handles.color=color;
            try
            {
                Handles.DrawAAPolyLine(
                    2.0f,
                    new Vector3(centreX-HalfLength,centreY,0.0f),
                    new Vector3(centreX-Gap,centreY,0.0f));
                Handles.DrawAAPolyLine(
                    2.0f,
                    new Vector3(centreX+Gap,centreY,0.0f),
                    new Vector3(centreX+HalfLength,centreY,0.0f));
                Handles.DrawAAPolyLine(
                    2.0f,
                    new Vector3(centreX,centreY-HalfLength,0.0f),
                    new Vector3(centreX,centreY-Gap,0.0f));
                Handles.DrawAAPolyLine(
                    2.0f,
                    new Vector3(centreX,centreY+Gap,0.0f),
                    new Vector3(centreX,centreY+HalfLength,0.0f));
            }
            finally
            {
                Handles.color=previous;
                Handles.EndGUI();
            }
        }
    }
}
