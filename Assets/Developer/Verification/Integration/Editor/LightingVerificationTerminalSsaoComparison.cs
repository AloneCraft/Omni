using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {

        private static Camera CreateTerminalSsaoCamera(
            Camera source,
            bool radial,
            out GameObject owner, Scene? destinationScene = null)
        {
            owner = new GameObject(
                radial ? "TerminalSsaoRadialCamera" :
                    "TerminalSsaoStandardCamera")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            SceneManager.MoveGameObjectToScene(owner, destinationScene ?? source.gameObject.scene);
            owner.transform.SetPositionAndRotation(
                source.transform.position, source.transform.rotation);
            owner.transform.localScale = source.transform.lossyScale;
            Camera camera = owner.AddComponent<Camera>();
            EditorUtility.CopySerialized(source, camera);
            camera.enabled = false;
            camera.targetTexture = null;

            UniversalAdditionalCameraData sourceAdditional =
                source.GetComponent<UniversalAdditionalCameraData>();
            if (sourceAdditional != null)
            {
                UniversalAdditionalCameraData destinationAdditional =
                    owner.AddComponent<UniversalAdditionalCameraData>();
                EditorUtility.CopySerialized(
                    sourceAdditional, destinationAdditional);
            }
            if (radial)
            {
                Omni.RadialCamera sourceRadial =
                    source.GetComponent<Omni.RadialCamera>();
                Omni.RadialCamera destinationRadial =
                    owner.AddComponent<Omni.RadialCamera>();
                EditorUtility.CopySerialized(sourceRadial, destinationRadial);
            }
            return camera;
        }

        private static int ResolveTerminalSsaoRendererIndex(
            Camera camera,
            UniversalRenderPipelineAsset pipeline)
        {
            UniversalAdditionalCameraData additional =
                camera.GetComponent<UniversalAdditionalCameraData>();
            SerializedProperty rendererIndex = additional != null
                ? new SerializedObject(additional).FindProperty("m_RendererIndex")
                : null;
            if (rendererIndex != null && rendererIndex.intValue >= 0)
                return rendererIndex.intValue;
            SerializedProperty defaultIndex =
                new SerializedObject(pipeline)
                    .FindProperty("m_DefaultRendererIndex");
            if (defaultIndex == null)
                throw new InvalidOperationException(
                    "URP default renderer index contract changed.");
            return defaultIndex.intValue;
        }


        private static string HierarchyPath(Transform transform)
        {
            var segments = new Stack<string>();
            for (Transform current = transform; current != null;
                 current = current.parent)
                segments.Push(current.name);
            return string.Join("/", segments);
        }

    }
}
