namespace Omni.Editor.Manager.NativeDraw.Grass
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using UnityEditor;
    using UnityEngine.SceneManagement;

    /// <summary>同じ Editor セッションのロード済み Scene 集合を再読込み後に照合する。</summary>
    internal static class GrassSceneScopeSnapshot
    {
        private const string SessionKey = "Omni.Grass.SceneScope.Session.v1";

        internal static string Capture()
        {
            string session = SessionState.GetString(SessionKey, "");
            if (!Guid.TryParseExact(session, "N", out _))
            {
                session = Guid.NewGuid().ToString("N");
                SessionState.SetString(SessionKey, session);
            }
            return Encode(session);
        }

        internal static void RequireUnchanged(string snapshot)
        {
            string session = SessionState.GetString(SessionKey, "");
            if (!Guid.TryParseExact(session, "N", out _) || string.IsNullOrEmpty(snapshot) ||
                !string.Equals(snapshot, Encode(session), StringComparison.Ordinal))
                throw new InvalidOperationException("Loaded Scene scope changed or the Editor session restarted; Grass operation cannot resume automatically.");
        }

        private static string Encode(string session)
        {
            var scenes = new List<string>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                string path = scene.path ?? "";
                string guid = path.Length == 0 ? "" : AssetDatabase.AssetPathToGUID(path);
                if (path.Length != 0 && string.IsNullOrEmpty(guid))
                    throw new InvalidOperationException("Loaded Scene identity is unavailable.");
                scenes.Add(scene.handle.GetRawData().ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(path)) + ":" + guid);
            }
            return "grass-scenes-v1\n" + session + "\n" + string.Join("\n", scenes);
        }
    }
}
