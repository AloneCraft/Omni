using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Omni.Development.WindowCapture;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 利用者向けの文書(Documentation/)に載せる、Editor の窓の実画面を撮るための開発用の命令です。
/// </summary>
/// <remarks>
/// <para>
/// 文書には Editor の実際の画面を載せる決まりです(模型の絵を実画面として載せない)。Scene View と Game View 以外の窓
/// (Omni Manager の各タブ、Inspector、Package Manager、Project Settings)を、決まった大きさで開いて撮れるように作りました
/// (2026-11-28)。製品の挙動は変えません。窓を開く・選ぶ・撮るだけです。
/// </para>
/// <para>
/// 命令(<c>Tools/Invoke-OmniOpenEditorCommand.ps1 -Command</c> で送る):
/// <list type="bullet">
/// <item><c>docs-omni-manager:&lt;タブの番号 0..3&gt;:&lt;幅&gt;x&lt;高さ&gt;</c> Omni Manager を開き、タブを選ぶ(0 Materials、1 Shaders、2 Bake、3 Scene BRG)。</item>
/// <item><c>docs-omni-manager-records:&lt;幅&gt;x&lt;高さ&gt;</c> Omni Manager の「元に戻すための記録」の一覧を開く(読むだけ)。</item>
/// <item><c>docs-inspector:&lt;幅&gt;x&lt;高さ&gt;</c> Inspector を開く。</item>
/// <item><c>docs-open:&lt;窓の型の完全名&gt;:&lt;幅&gt;x&lt;高さ&gt;</c> Editor の窓を型の名前で開く(例 <c>UnityEditor.SceneHierarchyWindow</c>)。</item>
/// <item><c>docs-menu:&lt;メニューのパス&gt;</c> Editor のメニューを実行する。</item>
/// <item><c>docs-package-manager:&lt;パッケージ名&gt;:&lt;幅&gt;x&lt;高さ&gt;</c> Package Manager を開き、パッケージを選ぶ。</item>
/// <item><c>docs-project-settings:&lt;設定のパス&gt;:&lt;幅&gt;x&lt;高さ&gt;</c> Project Settings を開く(例 <c>Project/Graphics</c>)。</item>
/// <item><c>docs-select:&lt;パス&gt;</c> 資産(<c>Assets/</c>・<c>Packages/</c> で始まる)か、Scene の GameObject(Hierarchy のパス)を選ぶ。</item>
/// <item><c>docs-capture:&lt;窓の型の名前&gt;:&lt;PNG の絶対パス&gt;</c> 窓を描き直させ、数フレーム待ってから撮る。</item>
/// <item><c>docs-expand:&lt;型の名前,…&gt;</c> 選んでいる GameObject の Component のうち、指定した物だけを Inspector で開く。</item>
/// <item><c>docs-close:&lt;窓の型の名前&gt;</c> 窓を閉じる。</item>
/// </list>
/// </para>
/// <para>
/// 窓がほかの窓にドッキングされていると、大きさは変えられません(その場合は今の大きさのまま撮る)。
/// 撮れないとき(窓が無い、内部の関数が無い)は失敗を返し、空の絵を返しません。
/// </para>
/// </remarks>
internal static class OmniDocsScreenCapture
{
    internal const string Prefix = "docs-";
    private const int RepaintWaitFrames = 12;

    /// <summary>命令を実行し、終わったら <paramref name="respond"/> へ結果を渡します。撮影は数フレーム後に終わります。</summary>
    internal static void Begin(string command, Action<bool, string> respond)
    {
        try
        {
            string body = command.Substring(Prefix.Length);
            int colon = body.IndexOf(':');
            string verb = colon < 0 ? body : body.Substring(0, colon);
            string argument = colon < 0 ? string.Empty : body.Substring(colon + 1);
            switch (verb)
            {
                case "omni-manager":
                    respond(true, OpenOmniManager(argument));
                    return;
                case "omni-manager-records":
                    respond(true, OpenOmniManagerRecords(argument));
                    return;
                case "inspector":
                    respond(true, OpenByTypeName("UnityEditor.InspectorWindow", argument));
                    return;
                case "open":
                {
                    int sizeColon = argument.LastIndexOf(':');
                    respond(true, OpenByTypeName(argument.Substring(0, sizeColon), argument.Substring(sizeColon + 1)));
                    return;
                }
                case "menu":
                    respond(EditorApplication.ExecuteMenuItem(argument), "Menu: " + argument);
                    return;
                case "package-manager":
                    respond(true, OpenPackageManager(argument));
                    return;
                case "project-settings":
                    respond(true, OpenProjectSettings(argument));
                    return;
                case "select":
                    respond(true, Select(argument));
                    return;
                case "expand":
                    respond(true, ExpandOnly(argument));
                    return;
                case "tutorial-place":
                    respond(true, TutorialPlace(int.Parse(argument, CultureInfo.InvariantCulture)));
                    return;
                case "close":
                    respond(true, Close(argument));
                    return;
                case "capture":
                    BeginCapture(argument, respond);
                    return;
                default:
                    respond(false, "Unknown docs command: " + verb);
                    return;
            }
        }
        catch (Exception exception)
        {
            respond(false, exception.ToString());
        }
    }

    private static string OpenOmniManager(string argument)
    {
        string[] parts = argument.Split(':');
        int tab = int.Parse(parts[0], CultureInfo.InvariantCulture);
        OmniManagerWindow.Open();
        OmniManagerWindow window = EditorWindow.GetWindow<OmniManagerWindow>();
        FieldInfo selected = typeof(OmniManagerWindow).GetField("m_SelectedTabIndex", BindingFlags.Instance | BindingFlags.NonPublic);
        if (selected == null)
        {
            throw new InvalidOperationException("OmniManagerWindow.m_SelectedTabIndex was not found.");
        }

        selected.SetValue(window, tab);
        Resize(window, parts.Length > 1 ? parts[1] : string.Empty);
        window.Repaint();
        return "Omni Manager tab=" + tab + " " + Describe(window);
    }

    /// <summary>Omni Manager の「元に戻すための記録」の一覧を開きます。一覧は読むだけで、資産を書き換えません。</summary>
    private static string OpenOmniManagerRecords(string size)
    {
        OmniManagerWindow.Open();
        OmniManagerWindow window = EditorWindow.GetWindow<OmniManagerWindow>();
        MethodInfo open = typeof(OmniManagerWindow).GetMethod("OpenSwitchRecords", BindingFlags.Instance | BindingFlags.NonPublic);
        if (open == null)
        {
            throw new InvalidOperationException("OmniManagerWindow.OpenSwitchRecords was not found.");
        }

        open.Invoke(window, null);
        Resize(window, size);
        window.Repaint();
        return "Omni Manager records " + Describe(window);
    }

    private static string OpenByTypeName(string typeName, string size)
    {
        Type type = typeof(EditorWindow).Assembly.GetType(typeName, throwOnError: true);
        EditorWindow window = EditorWindow.GetWindow(type);
        Resize(window, size);
        window.Repaint();
        return Describe(window);
    }

    private static string OpenPackageManager(string argument)
    {
        int colon = argument.LastIndexOf(':');
        string package = colon < 0 ? argument : argument.Substring(0, colon);
        string size = colon < 0 ? string.Empty : argument.Substring(colon + 1);
        UnityEditor.PackageManager.UI.Window.Open(package);
        EditorWindow window = FindWindow("PackageManagerWindow");
        if (window == null)
        {
            throw new InvalidOperationException("The Package Manager window did not open.");
        }

        Resize(window, size);
        window.Repaint();
        return Describe(window);
    }

    private static string OpenProjectSettings(string argument)
    {
        int colon = argument.LastIndexOf(':');
        string path = colon < 0 ? argument : argument.Substring(0, colon);
        string size = colon < 0 ? string.Empty : argument.Substring(colon + 1);
        EditorWindow window = SettingsService.OpenProjectSettings(path);
        Resize(window, size);
        window.Repaint();
        return Describe(window);
    }

    private static string Select(string path)
    {
        UnityEngine.Object target = path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)
            ? AssetDatabase.LoadMainAssetAtPath(path)
            : GameObject.Find(path);
        if (target == null)
        {
            throw new InvalidOperationException("Nothing was found at: " + path);
        }

        Selection.activeObject = target;
        // Hierarchy・Project の木を開いて、選んだ物が見えるようにする。
        EditorGUIUtility.PingObject(target);
        return "Selected " + target.name + " (" + target.GetType().Name + ")";
    }

    /// <summary>
    /// 選んでいる GameObject の Component のうち、型の名前が合うものだけを Inspector で開き、ほかを畳みます。
    /// 引数は型の名前をコンマで区切ったもの(例 <c>Transform,RadialCamera</c>)。
    /// </summary>
    private static string ExpandOnly(string typeNames)
    {
        GameObject target = Selection.activeGameObject;
        if (target == null)
        {
            throw new InvalidOperationException("No GameObject is selected.");
        }

        var names = new System.Collections.Generic.HashSet<string>(typeNames.Split(','), StringComparer.Ordinal);
        int expanded = 0;
        foreach (Component component in target.GetComponents<Component>())
        {
            if (component == null)
            {
                continue;
            }

            bool open = names.Contains(component.GetType().Name) || names.Contains(component.GetType().FullName);
            UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(component, open);
            expanded += open ? 1 : 0;
        }

        ActiveEditorTracker.sharedTracker.ForceRebuild();
        return "Expanded " + expanded + " component(s) on " + target.name;
    }

    private const string TutorialObjectName = "My Star";
    private const string TutorialMaterialPath =
        "Assets/Omni/Development/Distribution/PackageSamples/QuickStart/Materials/Star_sized_1_light_year.mat";

    /// <summary>
    /// クイックスタート「物体を置く」の手順を、段階ごとに Scene へ再現します(撮影の後、Scene の変更は捨てる前提)。
    /// 1 球を作る、2 Logical Transform を付ける、3 位置(1 光年)、4 Scale、5 Material。
    /// </summary>
    private static string TutorialPlace(int stage)
    {
        GameObject star = GameObject.Find(TutorialObjectName);
        if (stage == 1)
        {
            if (star == null)
            {
                star = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                star.name = TutorialObjectName;
                Undo.RegisterCreatedObjectUndo(star, "Create " + TutorialObjectName);
            }

            Selection.activeGameObject = star;
            EditorGUIUtility.PingObject(star);
            return "Created " + TutorialObjectName;
        }

        if (star == null)
        {
            throw new InvalidOperationException(TutorialObjectName + " does not exist. Run stage 1 first.");
        }

        Selection.activeGameObject = star;
        Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(star);
        switch (stage)
        {
            case 2:
                return "Added Logical Transform";
            case 3:
                if (!Omni.Logical.Scalar.TryParse("9460730472580800", out Omni.Logical.Scalar lightYear))
                {
                    throw new InvalidOperationException("Scalar.TryParse failed.");
                }

                Undo.RecordObject(logical, "Set position");
                logical.LocalPosition = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, lightYear);
                logical.SyncUnityTransform();
                return "Position Z = 1 light year";
            case 4:
                if (!Omni.Logical.Scalar.TryParse("1892146094516160", out Omni.Logical.Scalar diameter))
                {
                    throw new InvalidOperationException("Scalar.TryParse failed.");
                }

                Undo.RecordObject(logical, "Set scale");
                logical.LocalScale = new Omni.Logical.Vector3(diameter, diameter, diameter);
                logical.SyncUnityTransform();
                return "Scale = 1892146094516160";
            case 5:
                Material material = AssetDatabase.LoadAssetAtPath<Material>(TutorialMaterialPath);
                if (material == null)
                {
                    throw new InvalidOperationException("Material not found: " + TutorialMaterialPath);
                }

                MeshRenderer renderer = star.GetComponent<MeshRenderer>();
                Undo.RecordObject(renderer, "Set material");
                renderer.sharedMaterial = material;
                return "Material = " + material.name;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage));
        }
    }

    private static string Close(string typeName)
    {
        EditorWindow window = FindWindow(typeName);
        if (window == null)
        {
            return "No window: " + typeName;
        }

        window.Close();
        return "Closed " + typeName;
    }

    private static void BeginCapture(string argument, Action<bool, string> respond)
    {
        int colon = argument.IndexOf(':');
        string typeName = argument.Substring(0, colon);
        string path = Path.GetFullPath(argument.Substring(colon + 1).Trim());
        EditorWindow window = FindWindow(typeName);
        if (window == null)
        {
            respond(false, "No window to capture: " + typeName);
            return;
        }

        int frames = 0;
        void Tick()
        {
            if (window == null)
            {
                EditorApplication.update -= Tick;
                respond(false, "The window was closed before the capture: " + typeName);
                return;
            }

            window.Repaint();
            if (++frames < RepaintWaitFrames)
            {
                return;
            }

            EditorApplication.update -= Tick;
            try
            {
                respond(true, OmniWindowCapture.SaveWindow(window, path));
            }
            catch (Exception exception)
            {
                respond(false, exception.ToString());
            }
        }

        EditorApplication.update += Tick;
    }

    /// <summary>
    /// 型の名前が合う窓を返します。同じ型の窓が複数あるとき(隠れたタブの Inspector など)は、
    /// 表示中の窓を選びます。表示中の窓が無ければ、見つかった窓を返します(撮影は表示中でなければ止まる)。
    /// </summary>
    private static EditorWindow FindWindow(string typeName)
    {
        EditorWindow fallback = null;
        foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
        {
            if (window != null && (window.GetType().Name == typeName || window.GetType().FullName == typeName))
            {
                if (OmniWindowCapture.IsShown(window))
                {
                    return window;
                }

                fallback ??= window;
            }
        }

        return fallback;
    }

    private static void Resize(EditorWindow window, string size)
    {
        if (string.IsNullOrEmpty(size))
        {
            return;
        }

        string[] parts = size.Split('x');
        float width = float.Parse(parts[0], CultureInfo.InvariantCulture);
        float height = float.Parse(parts[1], CultureInfo.InvariantCulture);
        Rect position = window.position;
        window.position = new Rect(Mathf.Max(40f, position.x), Mathf.Max(60f, position.y), width, height);
    }

    private static string Describe(EditorWindow window)
    {
        Rect position = window.position;
        bool docked = (bool?)typeof(EditorWindow).GetProperty("docked", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window) ?? false;
        return window.GetType().Name + " size=" + position.width + "x" + position.height + " docked=" + docked;
    }
}
