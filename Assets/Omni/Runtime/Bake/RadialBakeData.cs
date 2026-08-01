using System;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// カメラ非依存の静的な事前計算結果です。カメラ位置と組み合わせる前の材料のみを持ち、
    /// ワープ後の座標そのものは保存しません（保存してもカメラが動いた瞬間に無効になるため）。
    /// シーンごとに1つ、Editor で明示的にベイクしてディスクへ保存します
    /// （運用感は Unity の Lightmap ベイクに準じ、シーン/ワープ設定の変更時は再ベイクが要る）。
    /// </summary>
    public sealed class RadialBakeData : ScriptableObject
    {
        [SerializeField] private string m_SceneGuid;
        [SerializeField] private Omni.ScaleSpaceRadialSettings m_BakedSettings;
        [SerializeField] private Bounds m_CameraRegion;
        [SerializeField] private string m_SceneContentHash;
        [SerializeField] private RadialBakeEntry[] m_Entries = Array.Empty<RadialBakeEntry>();
        [SerializeField] private RadialFarFieldGroup[] m_Groups = Array.Empty<RadialFarFieldGroup>();

        /// <summary>ベイク元シーンのアセットGUIDです。</summary>
        public string SceneGuid => m_SceneGuid;

        /// <summary>ベイク時点でのワープ設定です。RadialCameraの現在値と比較して陳腐化を検出します。</summary>
        public Omni.ScaleSpaceRadialSettings BakedSettings => m_BakedSettings;

        /// <summary>ベイク時に想定したカメラ可動範囲（入力）です。</summary>
        public Bounds CameraRegion => m_CameraRegion;

        /// <summary>ベイク時のシーン内容（Renderer構成・Transform・Mesh）のハッシュです。</summary>
        public string SceneContentHash => m_SceneContentHash;

        /// <summary>Rendererごとのベイク結果です。並びは対応する RadialBakeBinding の配列と一致します。</summary>
        public RadialBakeEntry[] Entries => m_Entries;

        /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
        public RadialFarFieldGroup[] Groups => m_Groups;

        /// <summary>ベイク結果を設定します。RadialBaker からのみ呼ばれる想定です。</summary>
        public void SetData(
            string sceneGuid,
            Omni.ScaleSpaceRadialSettings bakedSettings,
            Bounds cameraRegion,
            string sceneContentHash,
            RadialBakeEntry[] entries,
            RadialFarFieldGroup[] groups)
        {
            m_SceneGuid = sceneGuid;
            m_BakedSettings = bakedSettings;
            m_CameraRegion = cameraRegion;
            m_SceneContentHash = sceneContentHash;
            m_Entries = entries ?? Array.Empty<RadialBakeEntry>();
            m_Groups = groups ?? Array.Empty<RadialFarFieldGroup>();
        }
    }

    /// <summary>距離帯の分類です。</summary>
    public enum RadialBakeTier : byte
    {
        /// <summary>常に linearRadius 内（ThresholdLinearLog では恒等写像）。</summary>
        NearField,

        /// <summary>NearField と FarField の中間帯。</summary>
        MidField,

        /// <summary>遠景キャッシュ（RadialFarFieldCache）の対象になりうる帯。</summary>
        FarField,
    }

    /// <summary>Rendererごとのカメラ非依存ベイク結果です。</summary>
    [Serializable]
    public struct RadialBakeEntry
    {
        /// <summary>実空間での外接球中心（ワールド座標）。</summary>
        public Vector3 CenterWS;

        /// <summary>実空間での外接球半径。</summary>
        public float Radius;

        /// <summary>ベイク時の CameraRegion 内のどの点から見ても保証される最小放射距離。</summary>
        public float MinDistanceFromRegion;

        /// <summary>ベイク時の CameraRegion 内のどの点から見ても保証される最大放射距離。</summary>
        public float MaxDistanceFromRegion;

        /// <summary>距離帯の分類。</summary>
        public RadialBakeTier Tier;

        /// <summary>GameObject.isStatic ベースの静的判定。</summary>
        public bool IsStatic;

        /// <summary>
        /// 反射プローブのボックス投影がワープ後座標を使った場合に生じ得た誤差の見積り
        /// （描画単位。MaxDistanceFromRegion での mapped(d)-d）。診断・検証用の情報値であり、
        /// ランタイムのライティング自体はシェーダー側の実positionWS化で解決済みです。
        /// </summary>
        public float BoxProjectionError;

        /// <summary>所属する遠景グループ（<see cref="RadialBakeData.Groups"/>）のインデックス。無所属は-1。</summary>
        public int FarFieldGroup;
    }

    /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
    [Serializable]
    public struct RadialFarFieldGroup
    {
        /// <summary>グループの代表中心（実空間、メンバー中心の平均）。</summary>
        public Vector3 CenterWS;

        /// <summary>グループ内エントリの最小放射距離（CameraRegionから見た値）。</summary>
        public float MinDistance;

        /// <summary>カメラがこの距離だけ動くまで、ワープ結果のキャッシュを再利用してよい半径（δmax）。</summary>
        public float InvalidationRadius;

        /// <summary>このグループに属する <see cref="RadialBakeData.Entries"/> へのインデックス列。</summary>
        public int[] EntryIndices;
    }
}
