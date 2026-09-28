using UnityEngine;

namespace Omni.Development.DotsRadial
{
    /// <summary>経路比較Sceneで表示する描画経路です。</summary>
    public enum DotsRadialComparisonRoute
    {
        /// <summary>製品の通常MeshRenderer経路（Scene BRG対象外）。比較の基準です。</summary>
        GameObject = 0,
        /// <summary>DotsRadialBootstrapが所有するEntities Graphics／明示adapter経路です。</summary>
        Dots = 1,
    }

    /// <summary>
    /// 同じMaterial・Mesh・Logical姿勢で置いたGameObject版とDOTS版を、同じCameraから
    /// 一方ずつ表示します。両方を同時に表示すると互いに遮蔽するため、常に片方だけを有効にします。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DotsRadialRouteComparison : MonoBehaviour
    {
        [SerializeField] private DotsRadialComparisonRoute route = DotsRadialComparisonRoute.Dots;
        [SerializeField] private bool radialEnabled = true;
        [SerializeField] private GameObject gameObjectRoute;
        [SerializeField] private DotsRadialBootstrap dotsRoute;
        [SerializeField] private Omni.RadialCamera radialCamera;

        /// <summary>現在表示している経路です。</summary>
        public DotsRadialComparisonRoute Route => route;

        /// <summary>比較CameraのRadialが有効かを返します。</summary>
        public bool RadialEnabled => radialEnabled;

        /// <summary>DOTS版のBootstrapです。</summary>
        public DotsRadialBootstrap DotsRoute => dotsRoute;

        /// <summary>GameObject版のRootです。</summary>
        public GameObject GameObjectRoute => gameObjectRoute;

        /// <summary>比較Cameraです。</summary>
        public Camera ComparisonCamera => radialCamera != null ? radialCamera.GetComponent<Camera>() : null;

        /// <summary>Scene生成器が参照を設定します。</summary>
        public void Configure(
            GameObject gameObjectRouteRoot,
            DotsRadialBootstrap dotsRouteOwner,
            Omni.RadialCamera comparisonRadialCamera)
        {
            gameObjectRoute = gameObjectRouteRoot;
            dotsRoute = dotsRouteOwner;
            radialCamera = comparisonRadialCamera;
        }

        /// <summary>表示経路とRadialの有無を切り替えます。</summary>
        public void Apply(DotsRadialComparisonRoute nextRoute, bool nextRadialEnabled)
        {
            route = nextRoute;
            radialEnabled = nextRadialEnabled;
            if (gameObjectRoute != null)
            {
                // GameObjectは常にactiveのまま、Rendererだけを切り替えます。非activeにすると
                // RadialSceneBatchRendererExclusionが無効になり、Scene BRGの自動収集が
                // このSceneのMaterialへ共有sidecarを生成してしまうためです。
                bool visible = route == DotsRadialComparisonRoute.GameObject;
                foreach (MeshRenderer renderer in
                         gameObjectRoute.GetComponentsInChildren<MeshRenderer>(true))
                {
                    renderer.enabled = visible;
                }
            }

            if (dotsRoute != null)
            {
                dotsRoute.enabled = route == DotsRadialComparisonRoute.Dots;
            }

            if (radialCamera != null)
            {
                radialCamera.enabled = radialEnabled;
            }

            // Renderer集合とCamera設定の変更を、次の描画で製品側の収集へ反映させます。
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

        private void OnEnable()
        {
            Apply(route, radialEnabled);
        }
    }
}
