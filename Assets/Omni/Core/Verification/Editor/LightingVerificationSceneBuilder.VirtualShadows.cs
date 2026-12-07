using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Omni.BatchRendering;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 仮想シャドウマップ(DevelopmentDocs/Plans/VirtualShadowMaps.md)の検証 Scene の配置。100 km 四方の地面に、手前 2 m から 10 km 先まで、距離に比例した大きさの壁を置く。
    /// 壁ごとに視点(距離に比例した高さと離れ)を持ち、壁の上辺が地面に落とす影の縁(直線)の階段を測る。
    /// </summary>
    public static class VirtualShadowVerificationLayout
    {
        /// <summary>壁の中心までの水平距離(m)。</summary>
        public static readonly double[] Distances = { 2, 10, 50, 300, 2000, 10000 };
        /// <summary>太陽の向き(仰角 30 度)。</summary>
        public static readonly Quaternion LightRotation = Quaternion.Euler(30f, -60f, 0f);
        public const float GroundHalfMeters = 50000f;

        public readonly struct Wall
        {
            public readonly int Index;
            public readonly double Distance;
            public readonly Vector3 Center;
            public readonly Vector3 Along;
            public readonly float Length, Height, Thickness;
            public readonly Vector3 CameraPosition;
            public readonly Quaternion CameraRotation;

            public Wall(int index, double distance, Vector3 center, Vector3 along, float length, float height, float thickness,
                Vector3 cameraPosition, Quaternion cameraRotation)
            {
                this.Index = index; this.Distance = distance; this.Center = center; this.Along = along;
                this.Length = length; this.Height = height; this.Thickness = thickness;
                this.CameraPosition = cameraPosition; this.CameraRotation = cameraRotation;
            }

            /// <summary>壁の上辺が地面に落とす影の縁の両端(Scene の座標)。</summary>
            public void ShadowEdge(Vector3 lightForward, out Vector3 a, out Vector3 b)
            {
                Vector3 top = this.Center + Vector3.up * this.Height;
                float run = this.Height / Mathf.Max(-lightForward.y, 1e-3f);
                Vector3 offset = lightForward * run;
                a = top - this.Along * (this.Length * 0.5f) + offset;
                b = top + this.Along * (this.Length * 0.5f) + offset;
                a.y = 0f; b.y = 0f;
            }
        }

        /// <summary>壁と視点。壁は距離ごとに向き(方位)を変えて重ならないようにし、長さは距離の 0.5 倍、高さは 0.1 倍。</summary>
        public static IReadOnlyList<Wall> Walls
        {
            get
            {
                var walls = new List<Wall>();
                Vector3 lightForward = LightRotation * Vector3.forward;
                for (int i = 0; i < Distances.Length; i++)
                {
                    float d = (float)Distances[i];
                    float azimuth = i * 55f * Mathf.Deg2Rad;
                    var direction = new Vector3(Mathf.Sin(azimuth), 0f, Mathf.Cos(azimuth));
                    Vector3 center = direction * d;
                    // 壁は光の水平な向きに対して斜め(45 度)に置き、影の縁が画面で斜めの直線になるようにする。
                    Vector3 lightFlat = new Vector3(lightForward.x, 0f, lightForward.z).normalized;
                    Vector3 along = (Quaternion.AngleAxis(45f + i * 7f, Vector3.up) * lightFlat).normalized;
                    float length = d * 0.5f, height = d * 0.1f, thickness = Mathf.Max(0.02f, d * 0.004f);
                    var wall = new Wall(i, d, center, along, length, height, thickness, Vector3.zero, Quaternion.identity);
                    wall.ShadowEdge(lightForward, out Vector3 a, out Vector3 b);
                    Vector3 target = (a + b) * 0.5f;
                    // 視点: 影の縁の中心から、光の進む向き(壁と反対の側)へ壁の距離の 0.6 倍、高さ 0.35 倍。壁を奥に、影を手前に見る(影が壁に隠れない)。
                    Vector3 back = lightFlat * (d * 0.6f) + Vector3.up * (d * 0.35f);
                    Vector3 cameraPosition = target + back;
                    Quaternion cameraRotation = Quaternion.LookRotation((target - cameraPosition).normalized, Vector3.up);
                    walls.Add(new Wall(i, d, center, along, length, height, thickness, cameraPosition, cameraRotation));
                }
                return walls;
            }
        }
    }

    public static partial class LightingVerificationSceneBuilder
    {
        public static readonly string VirtualShadowScene = LightingVerificationPaths.Root + "/VirtualShadows.unity";

        /// <summary>仮想シャドウマップの検証 Scene を作る(Play 中・未保存の Scene があると作らない)。</summary>
        public static string BuildVirtualShadows()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before building VirtualShadows.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
                throw new InvalidOperationException("Refusing to replace a dirty active Scene: " + activeScene.path);
            EnsureFolder(LightingVerificationPaths.Root);
            Material omni = AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/OmniDiffuse.mat");
            if (omni == null)
                throw new InvalidOperationException("Lighting verification materials are missing. Run Build Lighting Verification first.");

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = CreateScene(VirtualShadowScene, "Virtual Shadow Verification",
                    out GameObject finiteRoot, out _, out Camera camera, out Camera standardCamera);
                standardCamera.gameObject.SetActive(false);
                camera.farClipPlane = 200000f;
                camera.nearClipPlane = 0.05f;
                camera.fieldOfView = 50f;
                IReadOnlyList<VirtualShadowVerificationLayout.Wall> walls = VirtualShadowVerificationLayout.Walls;
                camera.transform.localPosition = walls[0].CameraPosition;
                camera.transform.localRotation = walls[0].CameraRotation;
                finiteRoot.AddComponent<Omni.OmniVirtualShadowsSceneSwitch>();

                Light light = CreateDirectionalLight(finiteRoot.transform, 2.0f, LightmapBakeType.Realtime);
                light.name = "Virtual Shadow Sun";
                light.transform.localRotation = VirtualShadowVerificationLayout.LightRotation;
                light.shadows = LightShadows.Hard;
                light.shadowStrength = 1f;
                RenderSettings.sun = light;

                GameObject ground = CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube, "Ground 100 km",
                    new Vector3(0f, -0.5f, 0f),
                    new Vector3(VirtualShadowVerificationLayout.GroundHalfMeters * 2f, 1f, VirtualShadowVerificationLayout.GroundHalfMeters * 2f), omni);
                ground.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                ground.GetComponent<Renderer>().receiveShadows = true;
                ground.AddComponent<RadialSceneBatchRendererExclusion>();
                foreach (var wall in walls)
                {
                    GameObject caster = CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                        $"Wall {wall.Distance:0} m",
                        wall.Center + Vector3.up * (wall.Height * 0.5f),
                        new Vector3(wall.Thickness, wall.Height, wall.Length), omni);
                    caster.transform.localRotation = Quaternion.LookRotation(wall.Along, Vector3.up);
                    caster.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.On;
                    caster.AddComponent<RadialSceneBatchRendererExclusion>();
                }
                SaveScene(scene, VirtualShadowScene);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built " + VirtualShadowScene;
        }
    }
}
