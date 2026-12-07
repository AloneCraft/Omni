using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>隔離した最小Playerの実Solar passとCore深度契約を、所有RTで受け入れる。</summary>
public sealed class RadialDepthAcceptance : MonoBehaviour
{
    public Shader solar, equal, picker, contract, plane;
    public Mesh mimas;
    [Serializable] public sealed class Observation
    {
        public string name;
        public bool passed;
        public int covered, differences;
    }
    [Serializable] public sealed class Report
    {
        public string api, device, unity, depthFormat;
        public bool passed;
        public List<Observation> observations = new();
    }
    private readonly Report report = new();
    private string output;

    private async void Start()
    {
        // Camera packetとGPUの初期化を完了した自然フレームで実行する。
        await Awaitable.NextFrameAsync();
        output = Path.Combine(Application.persistentDataPath, "RadialDepthAcceptance", Guid.NewGuid().ToString("N"));
        foreach (string argument in Environment.GetCommandLineArgs())
        {
            if (argument.StartsWith("--depth-output=")) output = argument.Substring(15);
        }
        try
        {
            if (Directory.Exists(output) || File.Exists(output))
                throw new IOException("Depth fixture output must be new: " + output);
            Directory.CreateDirectory(output);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            QuitIfPlayer(1);
            return;
        }
        report.api = SystemInfo.graphicsDeviceType.ToString();
        report.device = SystemInfo.graphicsDeviceName;
        report.unity = Application.unityVersion;
        try
        {
            await Run();
            report.passed = report.observations.Count > 0 && report.observations.TrueForAll(x => x.passed);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            report.observations.Add(new Observation { name = exception.ToString(), passed = false });
        }
        string json = JsonUtility.ToJson(report);
        try
        {
            using (var stream = File.Open(Path.Combine(output, "result.json"), FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
                writer.Write(json);
            Debug.Log("RADIAL_DEPTH_RESULT " + json);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            report.passed = false;
        }
        QuitIfPlayer(report.passed ? 0 : 1);
    }

    private static void QuitIfPlayer(int exitCode)
    {
        if (!Application.isEditor && Application.platform != RuntimePlatform.WebGLPlayer)
            Application.Quit(exitCode);
    }

    private async Awaitable Run()
    {
        Vector3[] realFace = RealFace();
        var off = await Render("mimas-off", realFace, solar, false);
        var visible = await Render("mimas-on", realFace, solar, true);
        int coverage = Count(visible);
        Add("real-mimas-forward", coverage > 1000 && Count(off) < coverage, coverage);
        foreach (string pass in new[] { "DepthOnly", "DepthNormals" })
        {
            var primed = await Render("mimas-" + pass, realFace, equal, true, pass);
            int differences = Difference(visible, primed);
            Add(pass + "-Forward-Equal", differences == 0, coverage, differences);
        }
        var picked = await Render("mimas-picking", realFace, picker, true);
        int missing = 0;
        for (int i = 0; i < visible.Length; i++)
        {
            if (Bright(visible[i]) && !Bright(picked[i])) missing++;
        }
        Add("visible-picking-coverage", missing == 0 && Count(picked) > 1000, Count(picked), missing);
        var planePixels=await Render("plane-visible",realFace,plane,true);
        int planeDifference=0;
        for(int i=0;i<planePixels.Length;i++) if(Bright(planePixels[i])!=Bright(picked[i])) planeDifference++;
        Add("plane-visible-generic-picking",Count(planePixels)>1000 && planeDifference==0,Count(planePixels),planeDifference);
        foreach (float distance in new[] { .001f, 100f })
        {
            var triangle = new[] { new Vector3(-1,-1,distance), new Vector3(0,1,distance), new Vector3(1,-1,distance) };
            var outside = await Render("outside-" + distance, triangle, picker, true, far: 4);
            Add("true-range-" + distance, Count(outside) == 0, Count(outside));
            var planeOutside=await Render("plane-outside-"+distance,triangle,plane,true,far:4);
            var planeOrdinary=await Render("plane-ordinary-outside-"+distance,triangle,plane,false,far:4);
            Add("plane-flat-true-and-ordinary-range-"+distance,Count(planeOutside)==0 && Count(planeOrdinary)==0,Count(planeOutside),Count(planeOrdinary));
        }
        var screen = new[] { new Vector3(-1,-1,0), new Vector3(-1,3,0), new Vector3(3,-1,0) };
        for (int mode = 0; mode <= 7; mode++)
        {
            var pixels = await Render("invalid-" + mode, screen, contract, true, probe: mode);
            int count = Count(pixels);
            Add("homogeneous-projected-validity-" + mode, mode == 0 ? count > 1000 : count == 0, count);
        }
        // 同じ入力で適用除外の各モードはopt-inによって結果を変えない。
        foreach (string exclusion in new[] { "ortho", "rigid", "observer", "identity", "native", "diagnostic" })
        {
            var inside=new[]{new Vector3(-.5f,-.5f,1),new Vector3(0,.5f,1),new Vector3(.5f,-.5f,1)};
            var a = await Render("excluded-" + exclusion + "-off", inside, picker, false, exclusion: exclusion);
            var b = await Render("excluded-" + exclusion + "-on", inside, picker, true, exclusion: exclusion);
            int diff = Difference(a, b);
            Add("excluded-" + exclusion, diff == 0 && Count(a)>100, Count(a), diff);
            var planeExcluded=await Render("plane-excluded-"+exclusion,inside,plane,true,exclusion:exclusion);
            int planeDiff=0;
            for(int i=0;i<a.Length;i++)if(Bright(a[i])!=Bright(planeExcluded[i]))planeDiff++;
            Add("plane-excluded-"+exclusion,planeDiff==0 && Count(planeExcluded)>100,Count(planeExcluded),planeDiff);
        }
    }

    private void Add(string name, bool passed, int covered, int differences = 0)
    {
        report.observations.Add(new Observation { name = name, passed = passed, covered = covered, differences = differences });
    }
    private static bool Bright(Color32 pixel) => pixel.r + pixel.g + pixel.b > 100;
    private static int Count(Color32[] pixels) => Array.FindAll(pixels, Bright).Length;
    private static int Difference(Color32[] a, Color32[] b)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (Math.Abs(a[i].r - b[i].r) > 8 || Math.Abs(a[i].g - b[i].g) > 8 || Math.Abs(a[i].b - b[i].b) > 8) count++;
        }
        return count;
    }

    private Vector3[] RealFace()
    {
        Vector3[] vertices = mimas.vertices;
        int[] indices = mimas.triangles;
        double[] eye = { -33537.04177758054,147567.47746868336,124558.41857810004 };
        double[] right = { .19574490850487503,.6581368794212075,-.7270074136575824 };
        double[] up = { .006172773371286078,.7405073299793387,.6720199490249953 };
        double[] forward = { .9806353808822166,-.13603213092960803,.14088800442875413 };
        var p = new Vector3[3];
        for (int i = 0; i < 3; i++)
        {
            Vector3 v = vertices[indices[5343 * 3 + i]];
            double x = v.x * 415600 - eye[0], y = v.y * 381200 - eye[1], z = v.z * 393400 - eye[2];
            p[i] = new Vector3((float)(x*right[0]+y*right[1]+z*right[2]), (float)(x*up[0]+y*up[1]+z*up[2]), (float)(x*forward[0]+y*forward[1]+z*forward[2]));
        }
        return p;
    }

    private async Awaitable<Color32[]> Render(string name, Vector3[] positions, Shader shader, bool optIn, string prepass = null, float far = 1000, int probe = 0, string exclusion = null)
    {
        const int width = 160, height = 90;
        var material = new Material(shader);
        var depthMaterial = prepass == null ? null : new Material(solar);
        var mesh = new Mesh { vertices = positions, triangles = new[] {0,1,2}, normals = new[] {Vector3.back,Vector3.back,Vector3.back}, uv = new[] {Vector2.zero,Vector2.zero,Vector2.zero} };
        var target = new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        target.depthStencilFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat;
        var readback = new Texture2D(width,height,TextureFormat.RGBA32,false,true);
        var command = new CommandBuffer();
        RenderTexture previous = RenderTexture.active;
        try
        {
            target.Create();
            report.depthFormat=target.depthStencilFormat.ToString();
            if(target.depthStencilFormat!=UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat)
                throw new InvalidOperationException("32-bit depth was not retained: "+report.depthFormat);
            Matrix4x4 projection = Matrix4x4.Perspective(50,width/(float)height,.3f,far);
            if(exclusion=="ortho") projection=Matrix4x4.Ortho(-2,2,-2,2,.3f,far);
            Matrix4x4 gpu = GL.GetGPUProjectionMatrix(projection,true), view = Matrix4x4.Scale(new Vector3(1,1,-1));
            command.SetRenderTarget(target);
            command.SetViewport(new Rect(0,0,width,height));
            command.SetViewProjectionMatrices(view,projection);
            command.SetGlobalMatrix("unity_MatrixV",view);
            command.SetGlobalMatrix("glstate_matrix_projection",gpu);
            command.SetGlobalMatrix("unity_MatrixVP",gpu*view);
            command.SetGlobalVector("unity_OrthoParams",exclusion == "ortho" ? new Vector4(1,1,0,1) : Vector4.zero);
            command.SetGlobalInt("_OmniRadialDiagnosticEnabled",exclusion == "diagnostic" ? 1 : 0);
            command.SetGlobalInt("_OmniRadialDiagnosticMask",0);
            command.ClearRenderTarget(true,true,Color.black,1);
            var block = new MaterialPropertyBlock();
            block.SetVector("_SelectionID",Vector4.one);
            block.SetFloat("_OmniRadialConservativeDepth",optIn ? 1 : 0);
            block.SetFloat("_ProbeMode",probe);
            Matrix4x4 probeProjection=gpu;
            if(probe==5) probeProjection.SetRow(3,Vector4.zero);
            if(probe==6) probeProjection.m33=float.PositiveInfinity;
            if(probe==7) probeProjection.m22=float.NaN;
            block.SetMatrix("_ProbeProjection",probeProjection);
            block.SetMatrix("_OmniPickerProjection",gpu);
            block.SetMatrix("_OmniPickerViewProjection",gpu*view);
            block.SetFloat("_RadialGlobal_UseRadialTransform",exclusion == "native" ? 0 : 1);
            block.SetFloat("_RadialGlobal_Mode",exclusion == "identity" ? -1 : 0);
            block.SetFloat("_RadialGlobal_RadialScale",1);
            block.SetFloat("_RadialGlobal_Log2ViewScale",Mathf.Log(10,2));
            block.SetVector("_RadialGlobal_RadialTransformRelative",Vector4.zero);
            block.SetVector("_RadialGlobal_RadialTransformExponents",Vector4.zero);
            block.SetVector("_RadialGlobal_RadialTransformBasisRow0",new Vector4(1,0,0,0));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow1",new Vector4(0,1,0,0));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow2",new Vector4(0,0,1,0));
            block.SetFloat("_RadialGlobal_UseRigidAnchor",exclusion == "rigid" ? 1 : 0);
            block.SetVector("_RadialGlobal_EyeRelative",exclusion == "observer" ? new Vector4(.1f,0,0,0) : Vector4.zero);
            block.SetFloat("_RadialGlobal_EyeRelativeExponent",0);
            block.SetVector("_RadialGlobal_ViewRow0",new Vector4(1,0,0,0));
            block.SetVector("_RadialGlobal_ViewRow1",new Vector4(0,1,0,0));
            block.SetVector("_RadialGlobal_ViewRow2",new Vector4(0,0,-1,0));
            material.SetColor("_BaseColor",Color.white);
            material.SetColor("_EmissionColor",Color.white);
            material.SetVector("_SolarBody",new Vector4(0,1,0,0));
            if(material.HasProperty("_FlatColor")){material.SetFloat("_FlatColor",1);material.SetColor("_FlatTint",Color.white);}
            material.SetInt("_OmniPickerCull",0);
            material.SetInt("_OmniPickerZTest",(int)CompareFunction.LessEqual);
            if (depthMaterial != null)
            {
                command.DrawMesh(mesh,Matrix4x4.identity,depthMaterial,0,depthMaterial.FindPass(prepass),block);
                command.ClearRenderTarget(false,true,Color.black);
            }
            int pass = shader == picker || shader == contract ? 0 : material.FindPass("ForwardLit");
            if(pass<0) throw new InvalidOperationException("Required Forward pass missing.");
            command.DrawMesh(mesh,Matrix4x4.identity,material,0,pass,block);
            Graphics.ExecuteCommandBuffer(command);
            // WebGPUも同じGPU readbackを使い、同期ReadPixelsでPlayerを止めない。
            var request=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
            float deadline=Time.realtimeSinceStartup+30;
            while(!request.done)
            {
                if(Time.realtimeSinceStartup>deadline) throw new TimeoutException("GPU readback did not complete.");
                await Awaitable.NextFrameAsync();
            }
            if(request.hasError) throw new InvalidOperationException("GPU readback failed.");
            readback.SetPixels32(request.GetData<Color32>().ToArray());
            readback.Apply();
            byte[] png = readback.EncodeToPNG();
            using (var stream = File.Open(Path.Combine(output, name + ".png"), FileMode.CreateNew, FileAccess.Write))
                stream.Write(png, 0, png.Length);
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                Debug.Log("RADIAL_DEPTH_IMAGE " + name + " " + Convert.ToBase64String(png));
            }
            return readback.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            command.Dispose();
            target.Release();
            DestroyImmediate(target);
            DestroyImmediate(readback);
            DestroyImmediate(mesh);
            DestroyImmediate(material);
            if (depthMaterial != null) DestroyImmediate(depthMaterial);
        }
    }
}
