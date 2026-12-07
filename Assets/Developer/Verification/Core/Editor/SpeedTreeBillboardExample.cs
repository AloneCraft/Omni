using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Editor
{
    /// <summary>固定視点の3列比較で、同じ輪郭・UVを使うネイティブビルボードと CPU の見本を用意します。</summary>
    internal static class SpeedTreeBillboardExample
    {
        internal const string Module = "05_SpeedTree7Billboard";
        private const float Width = 1.8f;
        private const float Height = 2.4f;
        private const int MaskSize = 64;

        // BillboardAsset の0–1座標を、そのまま CPU の UV と形の両方に使います。
        private static readonly Vector2[] s_Corners =
        {
            new(0, 0), new(1, 0), new(0, 1), new(1, 1)
        };
        private static readonly ushort[] s_Indices = { 0, 2, 1, 1, 2, 3 };

        internal static void Add(ShaderComparisonExampleBuilder.ExampleScene scene, Material source,
            string folder, Vector3 position)
        {
            Texture2D mask = LoadOrCreateMask(folder + "/SpeedTree7BillboardCutout.asset");
            string materialPath = folder + "/SpeedTree7BillboardCutout.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(source) { name = "SpeedTree7BillboardCutout" };
                AssetDatabase.CreateAsset(material, materialPath);
            }
            else
            {
                material.shader = source.shader;
                material.CopyPropertiesFromMaterial(source);
            }
            material.SetTexture("_MainTex", mask);
            EditorUtility.SetDirty(material);

            string billboardPath = folder + "/SpeedTree7Billboard.asset";
            BillboardAsset billboard = AssetDatabase.LoadAssetAtPath<BillboardAsset>(billboardPath);
            bool newBillboard = billboard == null;
            if (newBillboard) billboard = new BillboardAsset { name = "SpeedTree7Billboard" };
            billboard.width = Width;
            billboard.height = Height;
            billboard.bottom = 0f;
            billboard.material = material;
            billboard.SetVertices(s_Corners);
            billboard.SetIndices(s_Indices);
            billboard.SetImageTexCoords(new[] { new Vector4(0, 0, 1, 1) });
            if (newBillboard) AssetDatabase.CreateAsset(billboard, billboardPath);
            else EditorUtility.SetDirty(billboard);

            foreach (bool logarithmic in new[] { false, true })
            {
                GameObject owner = scene.MakeObject(logarithmic, "SpeedTree 7 Billboard", position, Quaternion.identity, Vector3.one);
                var renderer = owner.AddComponent<BillboardRenderer>();
                renderer.billboard = billboard;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            string referencePath = folder + "/SpeedTree7BillboardReference.asset";
            Mesh reference = AssetDatabase.LoadAssetAtPath<Mesh>(referencePath);
            bool newReference = reference == null;
            if (newReference) reference = new Mesh { name = "SpeedTree7BillboardReference" };
            else reference.Clear();
            // 視点の方位が -Z のとき、板は世界の X–Y 面で正面を向きます。
            reference.vertices = s_Corners.Select(uv => new Vector3((uv.x - .5f) * Width, uv.y * Height, 0)).ToArray();
            reference.uv = s_Corners;
            reference.triangles = s_Indices.Select(index => (int)index).ToArray();
            reference.RecalculateNormals();
            reference.RecalculateBounds();
            if (newReference) AssetDatabase.CreateAsset(reference, referencePath);
            else EditorUtility.SetDirty(reference);
            scene.AddReferenceMesh("SpeedTree 7 Billboard (CPU)", reference, new[] { material }, position,
                Quaternion.identity, Vector3.one);

            AssetDatabase.SaveAssetIfDirty(material);
            AssetDatabase.SaveAssetIfDirty(billboard);
            AssetDatabase.SaveAssetIfDirty(reference);
        }

        private static Texture2D LoadOrCreateMask(string path)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture != null) return texture;

            // 単一の切り抜き画像です。ミップ無しの点サンプリングで輪郭の比較条件を揃えます。
            texture = new Texture2D(MaskSize, MaskSize, TextureFormat.RGBA32, false)
            {
                name = "SpeedTree7BillboardCutout",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            var pixels = new Color32[MaskSize * MaskSize];
            for (int y = 0; y < MaskSize; y++)
            for (int x = 0; x < MaskSize; x++)
            {
                float u = (x + .5f) / MaskSize - .5f;
                float v = (y + .5f) / MaskSize;
                bool trunk = Math.Abs(u) < .06f && v < .4f;
                bool crown = v >= .2f && Math.Abs(u) < (.98f - v) * .58f;
                bool opening = u * u + (v - .43f) * (v - .43f) < .0035f;
                pixels[y * MaskSize + x] = new Color32(255, 255, 255, (byte)((trunk || crown) && !opening ? 255 : 0));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            AssetDatabase.CreateAsset(texture, path);
            return texture;
        }
    }
}
