using Omni.Bake;
using System;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Rendering.Radial
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Bake", sourceAssembly: null, sourceClassName: "RadialBakeData")]
    /// <summary>
    /// カメラ非依存の静的な事前計算結果です。空間値はすべてLogicalで保持し、
    /// ワープ後の座標そのものは保存しません（保存してもカメラが動いた瞬間に無効になるため）。
    /// シーンごとに1つ、Editorで明示的にベイクしてディスクへ保存します。
    /// </summary>
    public sealed class BakeData : ScriptableObject
    {
        /// <summary>決定的BVHを含む現行Bake schemaです。</summary>
        public const int CurrentSchemaVersion = 2;

        [SerializeField] private string m_SceneGuid;
        [SerializeField] private Omni.RadialSettings m_BakedSettings;
        [SerializeField] [global::UnityEngine.Serialization.FormerlySerializedAs("m_HasLogicalCameraRegion")]
private bool m_HasCameraRegion;
        [SerializeField] private Omni.Rendering.Radial.Aabb m_CameraRegion;
        [SerializeField] private string m_SceneContentHash;
        [SerializeField] private Omni.Rendering.Radial.BakeEntry[] m_Entries = Array.Empty<Omni.Rendering.Radial.BakeEntry>();
        [SerializeField] private Omni.Rendering.Radial.FarFieldGroup[] m_Groups = Array.Empty<Omni.Rendering.Radial.FarFieldGroup>();
        [SerializeField] private int m_SchemaVersion;
        [SerializeField] private string m_SpatialContentFingerprint;
        [SerializeField] private RadialBakeSpatialNode[] m_SpatialNodes =
            Array.Empty<RadialBakeSpatialNode>();
        [SerializeField] private int[] m_StaticEntryOrder = Array.Empty<int>();
        [SerializeField] private int[] m_FallbackEntryIndices = Array.Empty<int>();

        /// <summary>ベイク元シーンのアセットGUIDです。</summary>
        public string SceneGuid => m_SceneGuid;

        /// <summary>ベイク時点でのワープ設定です。RadialCameraの現在値と比較して陳腐化を検出します。</summary>
        public Omni.RadialSettings BakedSettings => m_BakedSettings;

        /// <summary>ベイク時に想定したLogicalカメラ可動領域を返します。</summary>
        public bool TryGetCameraRegion(out Omni.Logical.Aabb cameraRegion)
        {
            cameraRegion = default;
            return m_HasCameraRegion &&
                m_CameraRegion.TryGetValue(out cameraRegion);
        }

        /// <summary>ベイク時のシーン内容（Renderer構成・Transform・Mesh）のハッシュです。</summary>
        public string SceneContentHash => m_SceneContentHash;

        /// <summary>直列化されたBake schemaの版です。旧assetは0として扱います。</summary>
        public int SchemaVersion => m_SchemaVersion;

        /// <summary>現行schemaの完全なBVHペイロードを保持していればtrueです。</summary>
        public bool IsCurrentSchema => m_SchemaVersion == CurrentSchemaVersion;

        /// <summary>Entry内容と決定的BVH構造を対応付けるfingerprintです。</summary>
        public string SpatialContentFingerprint => m_SpatialContentFingerprint ?? string.Empty;

        /// <summary>Rendererごとのベイク結果です。並びは対応するRadialBakeBindingの配列と一致します。</summary>
        public Omni.Rendering.Radial.BakeEntry[] Entries => m_Entries ?? Array.Empty<Omni.Rendering.Radial.BakeEntry>();

        /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
        public Omni.Rendering.Radial.FarFieldGroup[] Groups => m_Groups ?? Array.Empty<Omni.Rendering.Radial.FarFieldGroup>();

        /// <summary>決定的BVHのpre-orderノードです。</summary>
        public RadialBakeSpatialNode[] SpatialNodes =>
            m_SpatialNodes ?? Array.Empty<RadialBakeSpatialNode>();

        /// <summary>BVH葉が参照する静的Entry IDの順序です。</summary>
        public int[] StaticEntryOrder => m_StaticEntryOrder ?? Array.Empty<int>();

        /// <summary>BVHへ入れず常に可視候補に残す静的Entry IDです。</summary>
        public int[] FallbackEntryIndices => m_FallbackEntryIndices ?? Array.Empty<int>();

        /// <summary>現行schemaの空間索引ペイロードを取得します。</summary>
        public bool TryGetSpatialIndex(out RadialBakeSpatialIndex spatialIndex)
        {
            spatialIndex = default;
            if (!this.IsCurrentSchema ||
                string.IsNullOrEmpty(this.SpatialContentFingerprint))
            {
                return false;
            }

            spatialIndex = new RadialBakeSpatialIndex(
                this.SpatialContentFingerprint,
                this.SpatialNodes,
                this.StaticEntryOrder,
                this.FallbackEntryIndices);
            return true;
        }

        /// <summary>ベイク結果を設定します。RadialBakerからのみ呼ばれる想定です。</summary>
        public void SetData(
            string sceneGuid,
            Omni.RadialSettings bakedSettings,
            in Omni.Logical.Aabb cameraRegion,
            bool hasCameraRegion,
            string sceneContentHash,
            Omni.Rendering.Radial.BakeEntry[] entries,
            Omni.Rendering.Radial.FarFieldGroup[] groups)
        {
            m_SceneGuid = sceneGuid;
            m_BakedSettings = bakedSettings;
            m_HasCameraRegion = hasCameraRegion;
            m_CameraRegion = hasCameraRegion
                ? Omni.Rendering.Radial.Aabb.From(cameraRegion)
                : default;
            m_SceneContentHash = sceneContentHash;
            m_Entries = entries ?? Array.Empty<Omni.Rendering.Radial.BakeEntry>();
            m_Groups = groups ?? Array.Empty<Omni.Rendering.Radial.FarFieldGroup>();
            m_SchemaVersion = CurrentSchemaVersion;
            m_SpatialContentFingerprint = string.Empty;
            m_SpatialNodes = Array.Empty<RadialBakeSpatialNode>();
            m_StaticEntryOrder = Array.Empty<int>();
            m_FallbackEntryIndices = Array.Empty<int>();
        }

        /// <summary>
        /// ベイク結果と決定的BVHを1回の更新で設定します。Bakerはこのoverloadを使い、
        /// schema、Entry配列、fingerprint、空間ノードを部分更新しません。
        /// </summary>
        public void SetData(
            string sceneGuid,
            Omni.RadialSettings bakedSettings,
            in Omni.Logical.Aabb cameraRegion,
            bool hasCameraRegion,
            string sceneContentHash,
            Omni.Rendering.Radial.BakeEntry[] entries,
            Omni.Rendering.Radial.FarFieldGroup[] groups,
            in RadialBakeSpatialIndex spatialIndex)
        {
            this.SetData(
                sceneGuid,
                bakedSettings,
                in cameraRegion,
                hasCameraRegion,
                sceneContentHash,
                entries,
                groups);
            m_SpatialContentFingerprint = spatialIndex.ContentFingerprint ?? string.Empty;
            m_SpatialNodes = spatialIndex.SpatialNodes ?? Array.Empty<RadialBakeSpatialNode>();
            m_StaticEntryOrder = spatialIndex.StaticEntryOrder ?? Array.Empty<int>();
            m_FallbackEntryIndices = spatialIndex.FallbackEntryIndices ?? Array.Empty<int>();
        }
    }

    /// <summary>Logical位置をUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct Position3
    {
        [SerializeField] private bool m_HasValue;
        [SerializeField] private Omni.Logical.ScalarField m_X;
        [SerializeField] private Omni.Logical.ScalarField m_Y;
        [SerializeField] private Omni.Logical.ScalarField m_Z;

        public bool HasValue => m_HasValue;

        public static Omni.Rendering.Radial.Position3 From(in Omni.Logical.Position3 value) => new Omni.Rendering.Radial.Position3
        {
            m_HasValue = true,
            m_X = value.Value.X,
            m_Y = value.Value.Y,
            m_Z = value.Value.Z,
        };

        public bool TryGetValue(out Omni.Logical.Position3 value)
        {
            value = Omni.Logical.Position3.Zero;
            if (!m_HasValue)
                return false;

            value = new Omni.Logical.Position3(new Omni.Logical.Vector3(m_X, m_Y, m_Z));
            return true;
        }
    }

    /// <summary>Logical差分ベクトルをUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct Vector3
    {
        [SerializeField] private bool m_HasValue;
        [SerializeField] private Omni.Logical.ScalarField m_X;
        [SerializeField] private Omni.Logical.ScalarField m_Y;
        [SerializeField] private Omni.Logical.ScalarField m_Z;

        public bool HasValue => m_HasValue;

        public static Omni.Rendering.Radial.Vector3 From(in Omni.Logical.Vector3 value) => new Omni.Rendering.Radial.Vector3
        {
            m_HasValue = true,
            m_X = value.X,
            m_Y = value.Y,
            m_Z = value.Z,
        };

        public bool TryGetValue(out Omni.Logical.Vector3 value)
        {
            value = Omni.Logical.Vector3.Zero;
            if (!m_HasValue)
                return false;

            value = new Omni.Logical.Vector3(m_X, m_Y, m_Z);
            return true;
        }
    }

    /// <summary>Logical AABBをUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct Aabb
    {
        [SerializeField] private Omni.Rendering.Radial.Position3 m_Center;
        [SerializeField] private Omni.Rendering.Radial.Vector3 m_Extents;

        public bool HasValue => m_Center.HasValue && m_Extents.HasValue;

        public static Omni.Rendering.Radial.Aabb From(in Omni.Logical.Aabb value) => new Omni.Rendering.Radial.Aabb
        {
            m_Center = Omni.Rendering.Radial.Position3.From(value.Center),
            m_Extents = Omni.Rendering.Radial.Vector3.From(value.Extents),
        };

        public bool TryGetValue(out Omni.Logical.Aabb value)
        {
            value = default;
            return m_Center.TryGetValue(out Omni.Logical.Position3 center) &&
                m_Extents.TryGetValue(out Omni.Logical.Vector3 extents) &&
                Omni.Logical.Aabb.TryCreate(center, extents, out value);
        }
    }

    /// <summary>距離帯の分類です。</summary>
    public enum BakeTier : byte
    {
        /// <summary>常にlinearRadius内（ThresholdLinearLogでは恒等写像）。</summary>
        NearField,

        /// <summary>NearFieldとFarFieldの中間帯。</summary>
        MidField,

        /// <summary>遠景キャッシュ（RadialFarFieldCache）の対象になりうる帯。</summary>
        FarField,
    }

    /// <summary>Rendererごとのカメラ非依存ベイク結果です。</summary>
    [Serializable]
    public struct BakeEntry
    {
[global::UnityEngine.Serialization.FormerlySerializedAs("LogicalBounds")]
        /// <summary>実空間の権威値であるLogicalワールドAABBです。</summary>
        public Omni.Rendering.Radial.Aabb Bounds;

        /// <summary>
        /// ベイク時に得たLogicalな保守半径です。LogicalBoundsが権威値であり、
        /// この値は診断および移行内容確認向けにだけ保持します。
        /// </summary>
        public Omni.Logical.ScalarField BoundingRadius;

        /// <summary>CameraRegion内のどの点から見ても保証される最小放射距離です。</summary>
        public Omni.Logical.ScalarField MinimumDistanceFromCameraRegion;

        /// <summary>CameraRegion内のどの点から見ても保証される最大放射距離です。</summary>
        public Omni.Logical.ScalarField MaximumDistanceFromCameraRegion;
[global::UnityEngine.Serialization.FormerlySerializedAs("HasLogicalDistanceRange")]

        /// <summary>距離レンジのLogical演算が成功した場合にtrueです。falseはfail-openです。</summary>
        public bool HasDistanceRange;

        /// <summary>距離帯の分類。</summary>
        public Omni.Rendering.Radial.BakeTier Tier;

        /// <summary>GameObject.isStaticベースの静的判定。</summary>
        public bool IsStatic;

        /// <summary>
        /// 反射プローブのボックス投影がワープ後座標を使った場合に生じ得た誤差の見積りです。
        /// 描画境界の診断情報であり、空間正本ではありません。
        /// </summary>
        public float BoxProjectionError;

        /// <summary>所属する遠景グループ（<see cref="Omni.Rendering.Radial.BakeData.Groups"/>）のインデックス。無所属は-1。</summary>
        public int FarFieldGroup;

        /// <summary>権威値のLogical AABBを取得します。</summary>
        public bool TryGetBounds(out Omni.Logical.Aabb bounds) =>
            Bounds.TryGetValue(out bounds);

        /// <summary>ベイク済みのLogical距離範囲を取得します。</summary>
        public bool TryGetDistanceRange(
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (!HasDistanceRange)
                return false;

            minimumDistance = MinimumDistanceFromCameraRegion;
            maximumDistance = MaximumDistanceFromCameraRegion;
            return true;
        }
    }

    /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
    [Serializable]
    public struct FarFieldGroup
    {
        /// <summary>グループの代表中心（実空間のLogicalワールド座標）です。</summary>
        public Omni.Rendering.Radial.Position3 RepresentativeCenter;

        /// <summary>グループ内エントリの最小放射距離（CameraRegionから見たLogical値）です。</summary>
        public Omni.Logical.ScalarField MinimumDistanceFromCameraRegion;

        /// <summary>カメラがこのLogical距離だけ動くまでキャッシュを再利用してよい閾値です。</summary>
        public Omni.Logical.ScalarField InvalidationDistance;
[global::UnityEngine.Serialization.FormerlySerializedAs("HasLogicalInvalidationDistance")]

        /// <summary>無効化距離のLogical演算が成功した場合にtrueです。falseは更新を省略しません。</summary>
        public bool HasInvalidationDistance;

        /// <summary>このグループに属する<see cref="Omni.Rendering.Radial.BakeData.Entries"/>へのインデックス列です。</summary>
        public int[] EntryIndices;

        /// <summary>キャッシュ再利用に使うLogical無効化距離を取得します。</summary>
        public bool TryGetInvalidationDistance(out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (!HasInvalidationDistance)
                return false;

            distance = InvalidationDistance;
            return true;
        }
    }
}