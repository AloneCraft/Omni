using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// メッシュの頂点・三角形・法線配列をメッシュ単位でキャッシュします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜキャッシュが要るのか。</b><see cref="Mesh.vertices"/>・<see cref="Mesh.triangles"/>・
    /// <see cref="Mesh.normals"/>は呼ぶたびに新しい配列を確保して返します。Repaintのたび、
    /// あるいは飛行中の毎フレーム読み直すと、そのままGCの圧力になります。
    /// </para>
    /// <para>
    /// <b>なぜ1か所へ集約するのか。</b>同じ配列を欲しがる利用者が複数あります。
    /// Scene Viewの自前選択輪郭（<c>OmniSelectionOutline</c>）と、
    /// スケール非依存ナビゲーションの画面中央Ray（<c>OmniSurfaceRaycast</c>）です。
    /// 別々に辞書を持つと同じメッシュの巨大な配列を二重に抱えることになるため、
    /// 辺トポロジーを集約している<see cref="MeshSilhouetteEdgeCache"/>と同じ理由・同じ形で
    /// ここへ集約します。
    /// </para>
    /// <para>
    /// <b>破棄の契機。</b>Domain Reload・Play Modeの出入り・Sceneの切り替えで捨てます。
    /// メッシュ差し替えやProcedural Meshの更新に自動追従はしません
    /// （<see cref="Mesh"/>インスタンスが同じまま中身だけ変わる場合は検出できません）。
    /// 追従が要る利用者は<see cref="Clear"/>を明示的に呼んでください。
    /// </para>
    /// </remarks>
    internal static class OmniMeshDataCache
    {
        private static readonly Dictionary<Mesh,(Vector3[] Vertices,int[] Triangles,Vector3[] Normals)> Entries=new();

        static OmniMeshDataCache()
        {
            // Domain Reloadのたびに静的コンストラクタが走るので、必ず解除してから購読します。
            AssemblyReloadEvents.beforeAssemblyReload-=Clear;
            AssemblyReloadEvents.beforeAssemblyReload+=Clear;
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged+=OnPlayModeStateChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened-=OnSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened+=OnSceneOpened;
        }

        /// <summary>
        /// メッシュの頂点・三角形・法線を返します。取得できないメッシュではfalseを返します。
        /// </summary>
        /// <remarks>
        /// 返す配列はキャッシュの実体です。<b>呼び出し側で書き換えないでください。</b>
        /// 防御的コピーを返すとキャッシュの意味が無くなるため、あえて共有しています。
        /// </remarks>
        internal static bool TryGetData(
            Mesh mesh,out Vector3[] vertices,out int[] triangles,out Vector3[] normals)
        {
            vertices=null;
            triangles=null;
            normals=null;
            if(mesh==null||mesh.vertexCount==0)
            {
                return false;
            }

            if(!Entries.TryGetValue(
                    mesh,out (Vector3[] Vertices,int[] Triangles,Vector3[] Normals) cached))
            {
                cached=(mesh.vertices,mesh.triangles,mesh.normals);
                Entries[mesh]=cached;
            }

            vertices=cached.Vertices;
            triangles=cached.Triangles;
            normals=cached.Normals;
            return vertices!=null&&triangles!=null&&triangles.Length>=3;
        }

        /// <summary>キャッシュを捨てます。</summary>
        internal static void Clear()
        {
            Entries.Clear();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            Clear();
        }

        private static void OnSceneOpened(
            UnityEngine.SceneManagement.Scene scene,UnityEditor.SceneManagement.OpenSceneMode mode)
        {
            Clear();
        }
    }
}
