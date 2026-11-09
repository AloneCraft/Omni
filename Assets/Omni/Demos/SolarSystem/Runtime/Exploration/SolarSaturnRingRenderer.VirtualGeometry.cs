using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using VirtualizedGeometry;

namespace Omni.SolarSystem.Exploration
{
    internal sealed partial class SolarSaturnRingRenderer
    {
        private const int MaximumNearParticles = 2048;
        private VirtualGeometryGpuPage[] nearPages;
        private VirtualGeometryGpuPage nearPage=>nearPages==null?null:nearPages[0];
        private Material nearMaterial;
        private static Texture2D particleAtlas;
        private static readonly float[] shapeAreas=new float[8];
        internal static void EnsureParticleAtlas()
        {
            if (particleAtlas != null) { return; }
            for(uint shape=0;shape<8;shape++)shapeAreas[shape]=SaturnRingAppearance.AreaFactor(shape);
            Shader.SetGlobalFloatArray("_SaturnShapeAreas",shapeAreas);
            const int size = 512;
            var values = SaturnRingParticleField.BuildOpticalDepthAtlas(size,out var radiusWeighted);
            var colors = new Color[values.Length];
            double total=0,weightedTotal=0;
            for (int i = 0; i < colors.Length; i++) { colors[i] = new Color(values[i], radiusWeighted[i], 0, 1);total+=values[i];weightedTotal+=radiusWeighted[i]; }
            particleAtlas = new Texture2D(size, size, TextureFormat.RGHalf, true, true)
            { name = "Saturn fixed grain optical depth", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave };
            particleAtlas.SetPixels(colors); particleAtlas.Apply(true, true);
            Shader.SetGlobalTexture("_SaturnRingParticleAtlas", particleAtlas);
            Shader.SetGlobalVector("_SaturnRingParticleStatistics", new Vector4((float)SaturnRingParticleField.MeanOpticalDepth, (float)(weightedTotal/total), 0, 0));
        }
        internal static void ReleaseParticleAtlas()
        {
            var owned=particleAtlas;particleAtlas=null;Shader.SetGlobalTexture("_SaturnRingParticleAtlas",null);
            if(owned!=null){VirtualGeometryRetiredResources.Retire(()=>Release(owned));VirtualGeometryRetiredResources.Drain();}
        }
        private readonly Dictionary<Camera, ParticleView> particleViews = new Dictionary<Camera, ParticleView>();
        private sealed class ParticleView
        {
            internal int Used;
            internal string Unsupported;
            internal readonly List<Particle> Items = new List<Particle>();
            internal Mesh Billboards;
            internal readonly List<Vector3> Corners = new List<Vector3>();
            internal readonly List<Vector4> Grains = new List<Vector4>();
            internal readonly List<Vector2> Seeds = new List<Vector2>();
            internal readonly List<Vector2> Coverage = new List<Vector2>();
            internal readonly List<int> Indices = new List<int>();
        }
        /// <summary>同じcameraの一描画中は変更しない粒の配置と物理照明。選択は既存VG pageで行う。</summary>
        private sealed class Particle : IVirtualGeometryMotionDrawable
        {
            internal SolarSaturnRingRenderer Owner;
            internal bool Active;
            internal int DrawLayer;
            internal int Shape;
            internal VirtualGeometryDrawPlacement Placement;
            public Shader ApprovedShader => Owner.nearMaterial.shader;
            public bool IsAlive => Active && !Owner.disposed;
            public int Layer => DrawLayer;
            public bool EnableFrustumCulling => false;
            public bool EnableOcclusionCulling => false;
            public float LodErrorThresholdPixels => SaturnRingAppearance.QualityLevel>=2?1f:.5f;
            public float LodHysteresis => 0.1f;
            public VirtualGeometryDebugView DebugView => VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera, out VirtualGeometryGpuPage page) { page = Owner.nearPages[Shape]; return IsAlive && page != null; }
            public bool TryPlace(Camera camera, in VirtualGeometryClusterView view, Plane[] planes, out VirtualGeometryDrawPlacement placement)
            { placement = Placement; placement.ViewProjection = view.ViewProjection; placement.NearPlane = view.NearPlane; return IsAlive; }
            public bool TryResolveDrawMaterial(int slot, out Material material, out int pass)
            { material = Owner.nearMaterial; pass = material != null ? material.FindPass(VirtualGeometryMaterials.PassName) : -1; return slot == 0 && pass >= 0; }
            public void MarkVirtualDrawn() { }
        }
        private void EnsureNearPage()
        {
            if (nearPage != null) { return; }
            var bytes = Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage");
            var shader = Resources.Load<Shader>("SolarSystem/SaturnRingIceMesh");
            if (bytes == null || shader == null || !shader.isSupported) { LastFailure = "VgIceResourcesUnavailable"; return; }
            nearMaterial = new Material(shader) { name = "Saturn VG ice (owned)", hideFlags = HideFlags.HideAndDontSave };
            nearPages=new VirtualGeometryGpuPage[8];
            for(int shape=0;shape<8;shape++){
                var data=Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage"+(shape==0?"":shape.ToString()));
                if(data==null)throw new System.InvalidOperationException("Missing generated ice shape "+shape);
                var page=VirtualGeometryGpuPage.Load(VirtualGeometryPageCodec.Read(data.bytes));nearPages[shape]=page;
                page.RequireVisibleIndexBudget(this,MaximumNearParticles*page.VisibleIndexCapacity,15*1024*1024/4);
            }
        }
        private void BeginParticles(Camera camera)
        {
            if (!particleViews.TryGetValue(camera, out var view)) { view = new ParticleView(); particleViews.Add(camera, view); }
            view.Used = 0;
            view.Corners.Clear(); view.Grains.Clear();view.Seeds.Clear(); view.Coverage.Clear(); view.Indices.Clear();
            foreach (var particle in view.Items) { particle.Active = false; }
        }
        private int ParticleCount(Camera camera) => particleViews[camera].Used;
        private void AddParticle(Camera camera, MaterialPropertyBlock properties, Double3 relative, Matrix3 orientation, float diameter, int layer,int shape)
        {
            var view = particleViews[camera];
            if (view.Used == view.Items.Count) { view.Items.Add(new Particle { Owner = this }); }
            var particle = view.Items[view.Used++]; particle.Active = true; particle.DrawLayer = layer;particle.Shape=shape;
            var basis = Matrix4x4.identity;
            basis.SetColumn(0, new Vector4((float)orientation.M00, (float)orientation.M10, (float)orientation.M20, 0) * diameter);
            basis.SetColumn(1, new Vector4((float)orientation.M01, (float)orientation.M11, (float)orientation.M21, 0) * diameter);
            basis.SetColumn(2, new Vector4((float)orientation.M02, (float)orientation.M12, (float)orientation.M22, 0) * diameter);
            particle.Placement = new VirtualGeometryDrawPlacement
            {
                ObjectToWorld = Matrix4x4.identity,
                ObjectToCull = Matrix4x4.Translate(new Vector3((float)relative.X, (float)relative.Y, (float)relative.Z)) * basis,
                CameraPosition = Vector3.zero, MaximumScale = diameter, Properties = properties, OcclusionAllowed = false,
            };
        }
        private void AddBillboard(Camera camera, Double3 offset, float diameter, float near, float resolved,uint seed)
        {
            var view = particleViews[camera]; int first = view.Corners.Count;
            view.Corners.Add(new Vector3(-.5f, -.5f)); view.Corners.Add(new Vector3(.5f, -.5f));
            view.Corners.Add(new Vector3(.5f, .5f)); view.Corners.Add(new Vector3(-.5f, .5f));
            var grain = new Vector4((float)offset.X, (float)offset.Y, (float)offset.Z, diameter);
            for (int i = 0; i < 4; i++) { view.Grains.Add(grain);view.Seeds.Add(new Vector2(seed&65535u,seed>>16)); view.Coverage.Add(new Vector2(near, resolved)); }
            view.Indices.Add(first); view.Indices.Add(first + 2); view.Indices.Add(first + 1);
            view.Indices.Add(first); view.Indices.Add(first + 3); view.Indices.Add(first + 2);
        }
        private bool RenderBillboards(Camera camera, int layer, Omni.Rendering.Radial.ViewSnapshot snapshot, Matrix3 frame, BuildLighting lighting)
        {
            var view = particleViews[camera]; if (view.Corners.Count == 0) { return true; }
            if (!lighting(snapshot.Eye.Value, 512, out var solar)) { Fail("PhysicalLightingUnavailable"); return false; }
            if (view.Billboards == null) { view.Billboards = new Mesh { name = "Saturn camera 2D grains", hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; view.Billboards.MarkDynamic(); }
            view.Billboards.Clear(); view.Billboards.SetVertices(view.Corners); view.Billboards.SetUVs(1, view.Grains); view.Billboards.SetUVs(2, view.Coverage);view.Billboards.SetUVs(3,view.Seeds);
            view.Billboards.SetTriangles(view.Indices, 0); view.Billboards.bounds = new Bounds(Vector3.zero, Vector3.one * 1100);
            var basis = new Omni.Logical.Matrix3x3(
                SolarSystemMath.Number(frame.M00),SolarSystemMath.Number(frame.M01),SolarSystemMath.Number(frame.M02),
                SolarSystemMath.Number(frame.M10),SolarSystemMath.Number(frame.M11),SolarSystemMath.Number(frame.M12),
                SolarSystemMath.Number(frame.M20),SolarSystemMath.Number(frame.M21),SolarSystemMath.Number(frame.M22));
            if (!Omni.Logical.RenderPose.TryCreate(snapshot.Eye, basis, true, out var pose) || !Omni.Rendering.Radial.DrawTransform.TryCreate(snapshot.WarpCenter, pose, out var draw)) { Fail("LogicalPoseUnavailable"); return false; }
            var properties = new MaterialPropertyBlock(); var gpu = snapshot.GpuFrame;
            Omni.RadialGlobalRenderSystem.WriteRadialTransformParameters(properties, in draw);
            Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(properties, in gpu);
            PreviousField(camera,properties);
            properties.SetFloat("_RingBatch", 1); properties.SetVector(SunId, solar.Sun); properties.SetFloat(AngleId, solar.SunAngle); properties.SetVectorArray(OccId, solar.Occluders);
            properties.SetFloat(DiameterId, 1024); properties.SetFloat(AlbedoId, .6f);
            properties.SetVector(Row0Id,new Vector4((float)frame.M00,(float)frame.M01,(float)frame.M02,0)/1024);
            properties.SetVector(Row1Id,new Vector4((float)frame.M10,(float)frame.M11,(float)frame.M12,0)/1024);
            properties.SetVector(Row2Id,new Vector4((float)frame.M20,(float)frame.M21,(float)frame.M22,0)/1024);
            var args = new RenderParams(material) { camera = camera, layer = layer, matProps = properties,
                worldBounds = new Bounds(camera.transform.position, Vector3.one * (camera.farClipPlane * 2)), motionVectorMode=MotionVectorGenerationMode.Object,shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMesh(args, view.Billboards, 0, Matrix4x4.identity);return true;
        }
        void IVirtualGeometryDrawableProvider.SetCameraSupport(Camera camera, string reason)
        { if (particleViews.TryGetValue(camera, out var view)) { view.Unsupported = reason; } }
        void IVirtualGeometryDrawableProvider.CollectDrawables(Camera camera, in VirtualGeometryClusterView view, List<IVirtualGeometryDrawable> output)
        {
            if (disposed || nearPage == null || !particleViews.TryGetValue(camera, out var particles) || particles.Unsupported != null) { return; }
            for (int i = 0; i < particles.Used; i++) { if (particles.Items[i].Active) { output.Add(particles.Items[i]); } }
        }
        private void ReleaseParticles()
        {
            VirtualGeometryDrawableProviders.Remove(this);
            foreach (var view in particleViews.Values) { foreach (var particle in view.Items) { particle.Active = false; } Release(view.Billboards); }
            particleViews.Clear();motionHistory.Clear();
            var pages = nearPages; var material = nearMaterial; nearPages = null; nearMaterial = null;
            VirtualGeometryRetiredResources.Retire(() => { if(pages!=null)foreach(var page in pages)page?.Dispose(); Release(material); });
        }
    }
}
