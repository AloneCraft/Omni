using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>部品をこの camera で描く空間(<see cref="IVirtualGeometryDrawable.TryPlace"/> が返す)。配置の差し込み口が無ければ、Transform の行列と camera の world 空間。</summary>
    internal struct VirtualGeometryDrawPlacement{
        public Matrix4x4 ObjectToWorld;
        public Matrix4x4 ObjectToCull;
        public Vector3 CameraPosition;
        public Matrix4x4 ViewProjection;
        // 差し込み口が決めた cull 空間の平面(無ければ null で、camera の平面を使う)。
        public Plane[] Planes;
        // 復元した頂点の位置(object空間)に掛ける倍率。零ベクトルは等倍。共有の単位メッシュを、Cellごとの大きさで描く地形が使う(行列にscaleを入れると、描画のObjectToWorldが回転+平行移動でなくなるため、頂点側で掛ける)。
        public Vector3 VertexScale;
        // 動的な頂点の pool を使う page(地形の Cell)で、この instance の頂点の先頭(pool の頂点 buffer の番号)と、動的な cluster の bounds の表の位置(Cell の番号)。
        public int VertexBase;
        public int BoundsBase;
        public GraphicsBuffer CanonicalPositions;
        // 最大頂点移動量(object 空間)。cluster の視錐台・遮蔽判定を変形後も保守的にする。
        public float BoundsPadding;
        public float NearPlane;
        public float MaximumScale;
        public bool OcclusionAllowed;
        public MaterialPropertyBlock Properties;
    }

    /// <summary>
    /// VG の階層選択と描画(<see cref="VirtualGeometryRenderFeature"/>)が描く 1 つの instance。ビルド済みメッシュの <see cref="VirtualGeometryRenderer"/>(MonoBehaviour)と、
    /// 地形の Cell のような、実行時に数が変わる軽量な instance(<see cref="IVirtualGeometryDrawableProvider"/> が供給)の、共通の入口。
    /// </summary>
    internal interface IVirtualGeometryDrawable{
        /// <summary>false になった instance は、batch が slot を空ける(破棄された Unity の object、供給元が捨てた instance)。</summary>
        bool IsAlive{get;}
        int Layer{get;}
        bool EnableFrustumCulling{get;}
        bool EnableOcclusionCulling{get;}
        float LodErrorThresholdPixels{get;}
        float LodHysteresis{get;}
        VirtualGeometryDebugView DebugView{get;}
        /// <summary>この camera で描ける(有効、page が準備済み、専用描画を使える)なら true。</summary>
        bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page);
        /// <summary>この camera での姿勢を求める。描けない、または視錐台の外なら false。cameraPlanes は camera の視錐台(配置の差し込み口が無いときの cull に使う)。</summary>
        bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] cameraPlanes,out VirtualGeometryDrawPlacement placement);
        bool TryResolveDrawMaterial(int slot,out Material material,out int pass);
        void MarkVirtualDrawn();
    }

    /// <summary>camera ごとに、描く instance を差し込む供給元(地形など)。RenderGraph の記録中(main thread)に呼ばれる。prepass の段と forward の段の両方で、同じ frame に呼ばれうる。</summary>
    internal interface IVirtualGeometryDrawableProvider{
        void CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output);
        /// <summary>この camera では VG で描けない理由(描けるなら null)。描画の機能が camera ごとの準備(PreCull)で知らせる。</summary>
        void SetCameraSupport(Camera camera,string reason);
    }

    internal static class VirtualGeometryDrawableProviders{
        private static readonly List<IVirtualGeometryDrawableProvider> providers=new List<IVirtualGeometryDrawableProvider>();
        public static IReadOnlyList<IVirtualGeometryDrawableProvider> All=>providers;
        public static void Add(IVirtualGeometryDrawableProvider provider){if(provider!=null&&!providers.Contains(provider)){providers.Add(provider);}}
        public static void Remove(IVirtualGeometryDrawableProvider provider){providers.Remove(provider);}
    }
}
