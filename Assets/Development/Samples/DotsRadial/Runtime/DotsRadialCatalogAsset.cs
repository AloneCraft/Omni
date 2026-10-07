using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Development.DotsRadial
{
    /// <summary>Developmentサンプルが所有する17 ShaderのMaterial、Mesh、Logical配置です。</summary>
    [CreateAssetMenu(menuName = "Omni Development/DOTS Radial Catalog")]
    public sealed class DotsRadialCatalogAsset : ScriptableObject
    {
        /// <summary>1つの展示Entityを生成するためのデータです。</summary>
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private string id;
            [SerializeField] private string displayName;
            [SerializeField] private string shaderName;
            [SerializeField] private string standardShaderName;
            [SerializeField] private DotsRadialShaderFamily family;
            [SerializeField] private DotsRadialRenderRoute route;
            [SerializeField] private Material material;
            [SerializeField] private Mesh mesh;
            [SerializeField] private Omni.Logical.ScalarField logicalX;
            [SerializeField] private Omni.Logical.ScalarField logicalY;
            [SerializeField] private Omni.Logical.ScalarField logicalZ;
            [SerializeField] private Vector3 logicalScale = Vector3.one;
            [SerializeField] private Color displayColor = Color.white;

            /// <summary>安定IDです。</summary>
            public string Id => id;
            /// <summary>展示名です。</summary>
            public string DisplayName => displayName;
            /// <summary>変換後のRadial版のShader名です。</summary>
            public string ShaderName => shaderName;
            /// <summary>保存時の標準URPのShader名です。</summary>
            public string StandardShaderName => standardShaderName;
            /// <summary>Materialが今使っているShader名です（無ければRadial版の名前）。</summary>
            public string CurrentShaderName =>
                material != null && material.shader != null ? material.shader.name : shaderName;

            /// <summary>標準版またはRadial版のどちらかのShaderかを返します。</summary>
            public bool IsExpectedShader(Shader shader)
            {
                return shader != null &&
                    (string.Equals(shader.name, shaderName, StringComparison.Ordinal) ||
                     string.Equals(shader.name, standardShaderName, StringComparison.Ordinal));
            }

            /// <summary>MaterialがRadial版のShaderに変換済みかを返します。</summary>
            public bool UsesRadialShader =>
                material != null && material.shader != null &&
                string.Equals(material.shader.name, shaderName, StringComparison.Ordinal);
            /// <summary>展示用途です。</summary>
            public DotsRadialShaderFamily Family => family;
            /// <summary>実測互換性に基づく描画経路です。</summary>
            public DotsRadialRenderRoute Route => route;
            /// <summary>Entityへ割り当てるMaterialです。</summary>
            public Material Material => material;
            /// <summary>Entityへ割り当てるMeshです。</summary>
            public Mesh Mesh => mesh;
            /// <summary>Logical basisへ組み込むScaleです。</summary>
            public Vector3 LogicalScale => logicalScale;
            /// <summary>HUDとMaterialで共有する識別色です。</summary>
            public Color DisplayColor => displayColor;

            /// <summary>Editor生成器が決定済み値を一括設定します。</summary>
            public void Configure(
                in DotsRadialShaderDefinition definition,
                string standardShader,
                Material targetMaterial,
                Mesh targetMesh,
                string x,
                string y,
                string z,
                Vector3 scale,
                Color color)
            {
                id = definition.Id;
                displayName = definition.DisplayName;
                shaderName = definition.ShaderName;
                standardShaderName = standardShader;
                family = definition.Family;
                route = definition.Route;
                material = targetMaterial;
                mesh = targetMesh;
                logicalX = Omni.Logical.ScalarField.FromString(x);
                logicalY = Omni.Logical.ScalarField.FromString(y);
                logicalZ = Omni.Logical.ScalarField.FromString(z);
                logicalScale = scale;
                displayColor = color;
            }

            /// <summary>シリアライズ済みraw ScalarからLogical位置を構築します。</summary>
            public bool TryGetLogicalPosition(out Omni.Logical.Position3 position)
            {
                position = Omni.Logical.Position3.Zero;
                Omni.Logical.Scalar x = logicalX;
                Omni.Logical.Scalar y = logicalY;
                Omni.Logical.Scalar z = logicalZ;
                position = new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
                return true;
            }
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        /// <summary>manifest順の展示項目です。</summary>
        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>Editor生成器が全項目を原子的に置換します。</summary>
        public void ReplaceEntries(Entry[] value)
        {
            entries = value ?? Array.Empty<Entry>();
        }
    }
}
