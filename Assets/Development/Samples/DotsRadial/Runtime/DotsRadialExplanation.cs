using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Development.DotsRadial
{
    /// <summary>吹き出しが説明する展示対象の役割です。</summary>
    public enum DotsRadialExplanationKind : byte
    {
        ShaderExhibit,
        Architecture,
        LoadGroup,
    }

    /// <summary>22 Shaderの表示用説明文です。</summary>
    public readonly struct DotsRadialExplanationCopy
    {
        public DotsRadialExplanationCopy(
            string id,
            string summary,
            string detail,
            string meshLabel)
        {
            Id = id;
            Summary = summary;
            Detail = detail;
            MeshLabel = meshLabel;
        }

        public string Id { get; }
        public string Summary { get; }
        public string Detail { get; }
        public string MeshLabel { get; }
    }

    /// <summary>Logical位置を正本とする吹き出し対象です。</summary>
    public readonly struct DotsRadialExplanationTarget
    {
        public DotsRadialExplanationTarget(
            string id,
            string title,
            string summary,
            string detail,
            string shaderName,
            string familyLabel,
            string routeLabel,
            string meshLabel,
            DotsRadialExplanationKind kind,
            Omni.Logical.Position3 position,
            Vector3 logicalSize,
            Color color,
            int priority,
            bool alwaysShowMarker)
        {
            Id = id;
            Title = title;
            Summary = summary;
            Detail = detail;
            ShaderName = shaderName;
            FamilyLabel = familyLabel;
            RouteLabel = routeLabel;
            MeshLabel = meshLabel;
            Kind = kind;
            Position = position;
            LogicalSize = logicalSize;
            Color = color;
            Priority = priority;
            AlwaysShowMarker = alwaysShowMarker;
        }

        public string Id { get; }
        public string Title { get; }
        public string Summary { get; }
        public string Detail { get; }
        public string ShaderName { get; }
        public string FamilyLabel { get; }
        public string RouteLabel { get; }
        public string MeshLabel { get; }
        public DotsRadialExplanationKind Kind { get; }
        public Omni.Logical.Position3 Position { get; }
        public Vector3 LogicalSize { get; }
        public Color Color { get; }
        public int Priority { get; }
        public bool AlwaysShowMarker { get; }
    }

    /// <summary>Shaderごとの説明文を一元管理します。</summary>
    public static class DotsRadialExplanationCatalog
    {
        private static readonly DotsRadialExplanationCopy[] s_All =
        {
            Copy("01", "ベイク済み照明向けの軽量Surfaceです。",
                "Entities Graphics経路でBakedLitのRadial Material packetと基本的なベイク照明入力を観測します。実ベイク済みLightmapの品質評価ではありません。", "Sphere"),
            Copy("02", "高機能PBR Surfaceの経路確認です。",
                "Entities Graphics経路でComplexLitのRadial Material packetを観測します。Clear Coatなど実コンテンツ固有の質感評価は対象外です。", "Cube"),
            Copy("03", "URP標準PBR LitのRadial版です。",
                "Entities Graphicsで拒否されたため、Entity所有のExplicit Forward+ adapterからForward passを描画します。", "Sphere"),
            Copy("04", "SpeedTree 7植生シェーダーの経路確認です。",
                "Capsuleは描画経路を見せる代替形状です。実SpeedTree mesh、風、LOD、樹木固有頂点の受入結果ではありません。", "Capsule"),
            Copy("05", "SpeedTree 7 Billboard経路の確認です。",
                "Capsuleを代替入力に使っています。実Billboard形状とLOD遷移は未検証です。", "Capsule"),
            Copy("06", "SpeedTree 8植生シェーダーの経路確認です。",
                "Capsuleは経路確認用です。SpeedTree 8固有頂点、風、LOD遷移は未検証です。", "Capsule"),
            Copy("07", "Lightingを受けるParticle Materialです。",
                "Entities Graphics経路でQuadを描画します。ParticleSystemのBillboard、寿命、ストリームなどの意味論は検証していません。", "Quad"),
            Copy("08", "簡易LightingのParticle Materialです。",
                "Entities Graphics経路でQuadを描画します。ParticleSystem固有の頂点ストリームは未検証です。", "Quad"),
            Copy("09", "Lighting非依存のParticle Materialです。",
                "Entities Graphics経路でQuadを描画します。これはMaterial経路の確認であり、ParticleSystem全体の受入ではありません。", "Quad"),
            Copy("10", "低コストな簡易Lighting Surfaceです。",
                "Entities Graphics経路でSimpleLitのRadial packetと基本Lightingを観測します。", "Cube"),
            Copy("11", "Spatial Mappingを遮蔽へ使うMaterialです。",
                "Explicit Forward+経路で描画します。黒い出力はOcclusion用途に対応しますが、実XR空間meshは未検証です。", "Cube"),
            Copy("12", "Spatial MappingのWireframe表示です。",
                "Explicit Forward+経路で汎用Cubeを描画します。実XR meshのTopologyと線品質は未検証です。", "Cube"),
            Copy("13", "Terrainの主Lit passです。",
                "Explicit Forward+経路でGridを描画します。Terrain layer、splat、holeを含むTerrain closure全体の受入ではありません。", "Grid"),
            Copy("14", "Terrain追加layer用の加算passです。",
                "Explicit Forward+経路でGridを描画し、TerrainLitAdd passの存在とRadial packet適用を観測します。", "Grid"),
            Copy("15", "TerrainのBase fallback passです。",
                "Explicit Forward+経路でGridを描画します。実Terrainのfallback切替条件までは検証していません。", "Grid"),
            Copy("16", "Terrain Basemap生成用passです。",
                "Explicit Forward+経路でpass実行を観測します。生成済みBasemapの画質評価ではありません。", "Grid"),
            Copy("17", "Lighting非依存の標準Surfaceです。",
                "Explicit Forward+経路でUnlitのRadial位置変換と色出力を観測します。現行生成ShaderはSRP Batcher非互換のためEntities Graphicsへは提出しません。", "Sphere"),
            Copy("18", "2D Lightingを受けるMesh Materialです。",
                "Entity所有のRenderer2D adapterがMesh2D-Lit-Defaultを描画します。", "Quad"),
            Copy("19", "Lighting非依存の2D Mesh Materialです。",
                "Entity所有のRenderer2D adapterがMesh2D-Unlit-Defaultを描画します。", "Quad"),
            Copy("20", "2D Lightingを受けるSprite Materialです。",
                "Entity所有adapterがSpriteRenderer相当のneutral per-draw値を供給して描画します。", "Quad"),
            Copy("21", "Sprite Mask書込み専用のMaterialです。",
                "ColorMask 0のため色が見えない空き枠が正常です。薄い?マーカーは説明対象の位置だけを示します。", "Quad"),
            Copy("22", "Lighting非依存のSprite Materialです。",
                "Entity所有adapterがSprite-Unlit-DefaultのRadial位置変換と色出力を観測します。", "Quad"),
        };

        public static IReadOnlyList<DotsRadialExplanationCopy> All => s_All;

        public static bool TryGet(string id, out DotsRadialExplanationCopy copy)
        {
            for (int index = 0; index < s_All.Length; index++)
            {
                if (string.Equals(s_All[index].Id, id, StringComparison.Ordinal))
                {
                    copy = s_All[index];
                    return true;
                }
            }

            copy = default;
            return false;
        }

        public static string FamilyLabel(DotsRadialShaderFamily family) => family switch
        {
            DotsRadialShaderFamily.Surface => "Surface",
            DotsRadialShaderFamily.Vegetation => "Vegetation",
            DotsRadialShaderFamily.Particle => "Particle",
            DotsRadialShaderFamily.SpatialMapping => "Spatial Mapping",
            DotsRadialShaderFamily.Terrain => "Terrain",
            DotsRadialShaderFamily.Renderer2D => "Renderer2D",
            _ => "Unknown",
        };

        public static string RouteLabel(DotsRadialRenderRoute route) => route switch
        {
            DotsRadialRenderRoute.EntitiesGraphics => "Entities Graphics",
            DotsRadialRenderRoute.Explicit3D => "Explicit Forward+",
            DotsRadialRenderRoute.Renderer2D => "Renderer2D Adapter",
            _ => "Unknown",
        };

        private static DotsRadialExplanationCopy Copy(
            string id,
            string summary,
            string detail,
            string meshLabel) => new(id, summary, detail, meshLabel);
    }
}
