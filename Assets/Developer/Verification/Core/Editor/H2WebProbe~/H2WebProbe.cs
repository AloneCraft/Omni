using System;
using System.Collections;
using Omni;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

public sealed class H2WebProbe : MonoBehaviour
{
    public Shader shader;
    private const int Width = 8;
    private const float Near = 1, Far = 1048576;
    private int passed, failed, unavailable;

    private bool requiredFormats, roundTrip;
    public bool Succeeded => requiredFormats && roundTrip && failed == 0 && passed + unavailable == 6;
    public IEnumerator Start()
    {
        Debug.Log($"H2_WEB_DEVICE api={SystemInfo.graphicsDeviceType} gpu={SystemInfo.graphicsDeviceName} reversed={SystemInfo.usesReversedZBuffer}");
        if (!Debug.isDebugBuild || (!Application.isEditor && SystemInfo.graphicsDeviceType != GraphicsDeviceType.WebGPU) ||
            !SystemInfo.usesReversedZBuffer || !SystemInfo.supportsAsyncGPUReadback || !shader || !shader.isSupported)
        {
            Debug.LogError($"H2_WEB_UNAVAILABLE development={Debug.isDebugBuild} async={SystemInfo.supportsAsyncGPUReadback} shader={shader && shader.isSupported}");
            yield break;
        }

        OmniCameraDepthSampling.ExperimentalH2 = true;
        if (!OmniCameraDepthSampling.UseH2 || !OmniCameraDepthSampling.SupportsH2Device)
        {
            Debug.LogError($"H2_WEB_UNAVAILABLE cb={SystemInfo.supportsSetConstantBuffer} max={SystemInfo.maxConstantBufferSize}");
            OmniCameraDepthSampling.ExperimentalH2 = false;
            yield break;
        }
        var material = new Material(shader);
        try
        {
            yield return Run(material, GraphicsFormat.D32_SFloat, 0.05f);
            yield return Run(material, GraphicsFormat.D24_UNorm_S8_UInt, 1f);
            yield return Run(material, GraphicsFormat.D16_UNorm, 32f);
            requiredFormats = passed == 3;
            if (roundTrip) yield return PhaseD16(material);
            yield return Run(material, GraphicsFormat.D16_UNorm_S8_UInt, 32f);
            yield return Run(material, GraphicsFormat.D24_UNorm, 1f);
            yield return Run(material, GraphicsFormat.D32_SFloat_S8_UInt, .05f);
            if (TryGetComponent<H2WebLargeWorld>(out var world))
            {
                yield return world.Measure();
                if (!world.passed) failed++;
            }
        }
        finally
        {
            if (Application.isPlaying) Destroy(material); else DestroyImmediate(material);
            OmniCameraDepthSampling.ReleaseH2();
            OmniCameraDepthSampling.ExperimentalH2 = false;
        }
        Debug.Log($"H2_WEB_COMPLETE passed={passed} failed={failed} unavailable={unavailable} required={requiredFormats} exhaustiveD16={roundTrip}");
    }

    // Measure the encoding and hardware comparison alone, without geometry or camera transforms.
    private IEnumerator PhaseD16(Material material)
    {
        const float near = .1f;
        float far = (float)Math.Pow(2, 95);
        double density = 65534 / Math.Log(far / (double)near);
        float step = (float)(50000 * (Math.Exp(1 / density) - 1));
        var format = GraphicsFormat.D16_UNorm;
        var target = RenderTexture.GetTemporary(new RenderTextureDescriptor(256, 257, GraphicsFormat.R8G8B8A8_UNorm, format));
        try
        {
            if (target.depthStencilFormat != format || !OmniCameraDepthSampling.TryH2Range(near, far, 0, format, out var range))
            {
                failed++;
                Debug.LogError("H2_WEB_PHASE_D16 unavailable");
                yield break;
            }
            using var cmd = new CommandBuffer { name = "D16 phase and gap sweep" };
            OmniCameraDepthSampling.BindH2(cmd, near, far, range);
            var block = new MaterialPropertyBlock();
            block.SetVector("_ProbeRange", range);
            block.SetFloat("_ProbeStep", step);
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(true, true, Color.black);
            for (int order = 0; order < 2; order++)
            {
                block.SetFloat("_ProbeOrder", order);
                cmd.DrawProcedural(Matrix4x4.identity, material, 3, MeshTopology.Triangles, 3, 1, block);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            var read = AsyncGPUReadback.Request(target);
            double deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (!read.done && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!read.done || read.hasError)
            {
                failed++;
                Debug.LogError("H2_WEB_PHASE_D16 read failed");
                yield break;
            }
            var data = read.GetData<Color32>();
            int invalid = 0, inversions = 0, mismatch = 0, worst = 0, e25 = -1, e05 = -1, e01 = -1;
            for (int row = 0; row <= 256; row++)
            {
                int ties = 0, expected = 0;
                float gap = row * (step / 128);
                for (int x = 0; x < 128; x++)
                {
                    var a = data[row * 256 + x];
                    var b = data[row * 256 + x + 128];
                    if (a.r + a.b != 255 || b.r + b.b != 255 || a.a != 255 || b.a != 255 ||
                        a.g != 0 || b.g != 0 || a.r % 255 != 0 || b.r % 255 != 0) invalid++;
                    bool tie = a.b == 255 && b.r == 255;
                    if (tie) ties++;
                    if (b.b == 255) inversions++;
                    double d = 50000.0 + ((x + .5) / 128 - .5) * step;
                    bool same = Math.Round(Math.Log(d / near) * density) == Math.Round(Math.Log((d + gap) / near) * density);
                    if (same) expected++;
                    if (same != tie) mismatch++;
                }
                worst = Math.Max(worst, Math.Abs(ties - expected));
                if (ties <= 64 && e25 < 0) e25 = row;
                if (ties <= 12 && e05 < 0) e05 = row;
                if (ties <= 2 && e01 < 0) e01 = row;
                if (row % 32 == 0 || row == e25 || row == e05 || row == e01)
                    Debug.Log($"H2_WEB_GAP row={row} gap={gap:R} ties={ties} expected={expected} error={ties / 256.0}");
            }
            bool ok = data.Length == 256 * 257 && invalid == 0 && inversions == 0 && worst <= 1 && e25 > 0 && e05 > e25 && e01 > e05;
            if (!ok) failed++;
            Debug.Log($"H2_WEB_PHASE_D16 step={step:R} E25={e25} E05={e05} E01={e01} invalid={invalid} inversions={inversions} mismatch={mismatch} worst={worst} passed={ok}");
        }
        finally { RenderTexture.ReleaseTemporary(target); }
    }

    private IEnumerator ExhaustiveD16(Material material, Vector4 range)
    {
        var desc = new RenderTextureDescriptor(256, 256, GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.D16_UNorm);
        var target = RenderTexture.GetTemporary(desc);
        desc.depthStencilFormat = GraphicsFormat.None;
        var codes = RenderTexture.GetTemporary(desc);
        try
        {
            if (target.depthStencilFormat != GraphicsFormat.D16_UNorm)
            {
                Debug.LogError($"H2_WEB_EXHAUSTIVE_D16 actual={target.depthStencilFormat}");
                yield break;
            }
            using var cmd = new CommandBuffer { name = "H2 D16 code round trip" };
            var block = new MaterialPropertyBlock();
            block.SetVector("_ProbeRange", range);
            cmd.SetRenderTarget(target);
            // Unity converts the far clear plane to raw zero on reversed-Z devices.
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.DrawProcedural(Matrix4x4.identity, material, 2, MeshTopology.Triangles, 3, 1, block);
            cmd.SetRenderTarget(codes);
            cmd.SetGlobalTexture(Shader.PropertyToID("_ProbeDepth"), target, RenderTextureSubElement.Depth);
            cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1, block);
            Graphics.ExecuteCommandBuffer(cmd);
            var ids = AsyncGPUReadback.Request(target);
            var read = AsyncGPUReadback.Request(codes);
            double deadline = Time.realtimeSinceStartupAsDouble + 30;
            while ((!read.done || !ids.done) && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!read.done || read.hasError || !ids.done || ids.hasError)
            {
                Debug.LogError("H2_WEB_EXHAUSTIVE_D16 read failed");
                yield break;
            }
            // IL2CPP can narrow a packed Color32 to byte across a branch. Read full words.
            if (!BitConverter.IsLittleEndian) { Debug.LogError("Unsupported readback byte order"); yield break; }
            var values = read.GetData<int>();
            var positions = ids.GetData<Color32>();
            int wrong = 0, background = 0, wrongPosition = 0, mismatchedId = 0, duplicates = 0, firstMismatch = -1;
            var seen = new bool[65536];
            for (int i = 0; i < values.Length; i++)
            {
                var v = values[i];
                int code = v;
                if (code == -1) background++;
                var id = positions[i];
                int slot = id.a == 0 ? 65535 : id.r | id.g << 8;
                if (slot != i) wrongPosition++;
                if (seen[slot]) duplicates++;
                seen[slot] = true;
                if (code != (slot == 65535 ? -1 : slot)) mismatchedId++;
                if (code != (i == 65535 ? -1 : i)) { wrong++; if (firstMismatch < 0) firstMismatch = i; }
                if (i < 3 || i == 255 || i == 256 || i == 257 || i == 32768 || i >= 65533 || i == firstMismatch)
                    Debug.Log($"H2_WEB_PIXEL i={i} position={slot} value={code} hex={v:X8}");
            }
            Debug.Log($"H2_WEB_D16_IDS wrongPosition={wrongPosition} mismatchedId={mismatchedId} duplicates={duplicates}");
            roundTrip = values.Length == 65536 && wrong == 0 && background == 1 && wrongPosition == 0 && duplicates == 0 && mismatchedId == 0;
            Debug.Log($"H2_WEB_EXHAUSTIVE_D16 pixels={values.Length} wrong={wrong} background={background} passed={roundTrip}");
        }
        finally
        {
            RenderTexture.ReleaseTemporary(codes);
            RenderTexture.ReleaseTemporary(target);
        }
    }

    private IEnumerator Run(Material material, GraphicsFormat format, float gap)
    {
        // Query color-format sampling separately. Only the depth-aspect draw below proves that it is readable.
        Debug.Log($"H2_WEB_CAPS format={format} sample={SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample)}");
        if (!SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render))
        {
            unavailable++;
            Debug.Log($"H2_WEB_UNAVAILABLE format={format} render={SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render)} sample={SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample)}");
            yield break;
        }
        var desc = new RenderTextureDescriptor(Width, 4, GraphicsFormat.R8G8B8A8_UNorm, format);
        var target = RenderTexture.GetTemporary(desc);
        desc.depthStencilFormat = GraphicsFormat.None;
        var codes = RenderTexture.GetTemporary(desc);
        try
        {
            if (target.depthStencilFormat != format ||
                !OmniCameraDepthSampling.TryH2Range(Near, Far, 0, format, out var range))
            {
                unavailable++;
                Debug.Log($"H2_WEB_UNAVAILABLE requested={format} actual={target.depthStencilFormat}");
                yield break;
            }
            using var cmd = new CommandBuffer { name = "H2 WebGPU depth" };
            int bytes = OmniCameraDepthSampling.BindH2(cmd, Near, Far, range);
            var block = new MaterialPropertyBlock();
            block.SetVector("_ProbeRange", range);
            block.SetFloat("_ProbeGap", gap);
            bool stencil = format is GraphicsFormat.D16_UNorm_S8_UInt or GraphicsFormat.D24_UNorm_S8_UInt or GraphicsFormat.D32_SFloat_S8_UInt;
            int wrong = 0;
            long maxError = 0;
            for (int side = 0; side < (stencil ? 2 : 1); side++)
            {
                if (side != 0) bytes += OmniCameraDepthSampling.BindH2(cmd, Near, Far, range);
                cmd.SetRenderTarget(target);
                cmd.ClearRenderTarget(RTClearFlags.All, Color.black, 1f, 0);
                if (stencil)
                {
                    block.SetFloat("_ProbeSide", side);
                    cmd.DrawProcedural(Matrix4x4.identity, material, 4, MeshTopology.Triangles, 3, 1, block);
                }
                for (int order = 0; order < 2; order++)
                {
                    block.SetFloat("_ProbeOrder", order);
                    cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, block);
                }
                cmd.SetRenderTarget(codes);
                cmd.SetGlobalTexture(Shader.PropertyToID("_ProbeDepth"), target, RenderTextureSubElement.Depth);
                cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1, block);
                if (stencil)
                {
                    // Rebind the original attachment after sampling depth. Only green is modified.
                    cmd.SetRenderTarget(target);
                    cmd.DrawProcedural(Matrix4x4.identity, material, 5, MeshTopology.Triangles, 3, 1, block);
                }
                Graphics.ExecuteCommandBuffer(cmd);
                var colorRead = AsyncGPUReadback.Request(target);
                var depthRead = AsyncGPUReadback.Request(codes);
                double deadline = Time.realtimeSinceStartupAsDouble + 30;
                while ((!colorRead.done || !depthRead.done) && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                if (!colorRead.done || !depthRead.done || colorRead.hasError || depthRead.hasError)
                {
                    failed++;
                    Debug.LogError($"H2_WEB_READ_FAILED format={format}");
                    yield break;
                }

                var colors = colorRead.GetData<Color32>();
                var values = depthRead.GetData<int>();
                int maskErrors = 0, marked = 0;

                int intervals = format switch
                {
                    GraphicsFormat.D16_UNorm or GraphicsFormat.D16_UNorm_S8_UInt => 65534,
                    GraphicsFormat.D24_UNorm or GraphicsFormat.D24_UNorm_S8_UInt => 16777214,
                    _ => 1056964608
                };
                double density = intervals / 20.0;
                for (int i = 0; i < Width * 4; i++)
                {
                    bool front = i % Width < 6;
                    var c = colors[i];
                    bool selected = stencil && ((i % Width < 4) == (side == 0));
                    if (c.g == 255) marked++;
                    if (c.g != (selected ? 255 : 0)) maskErrors++;
                    if (c.r != (front ? 255 : 0) || c.b != (front ? 0 : 255) || c.a != 255) wrong++;
                    int actual = values[i];
                    long expected = (long)Math.Round(Math.Log(50000.0 + (front ? 0 : gap), 2) * density);
                    maxError = Math.Max(maxError, Math.Abs(expected - actual));
                }
                if (stencil)
                    Debug.Log($"H2_WEB_STENCIL format={format} side={side} marked={marked} wrong={maskErrors}");
                wrong += maskErrors;
                cmd.Clear();
            }
            bool ok = wrong == 0 && maxError <= 1;
            if (ok) passed++; else failed++;
            Debug.Log($"H2_WEB_RESULT format={format} gap={gap} pixels={Width * 4} wrong={wrong} maxCodeError={maxError} tableBytes={bytes} passed={ok}");
            if (format == GraphicsFormat.D16_UNorm) yield return ExhaustiveD16(material, range);
        }
        finally
        {
            RenderTexture.ReleaseTemporary(codes);
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
