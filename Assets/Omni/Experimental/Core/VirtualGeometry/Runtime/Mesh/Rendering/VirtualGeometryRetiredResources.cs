using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry
{
    /// <summary>固定氷の退避資源を、全camera提出後の所有readback完了まで保持する。</summary>
    internal static class VirtualGeometryRetiredResources
    {
        private sealed class Receipt { internal Action[] Releases; internal GraphicsBuffer Buffer; internal AsyncGPUReadbackRequest Request; }
        private static readonly List<Action> pending = new List<Action>();
        private static readonly List<Receipt> receipts = new List<Receipt>();
        private static bool registered;
        internal static void Retire(Action release)
        {
            if (release == null) { return; }
            // 描画デバイスが無ければ、この資源を参照する GPU コマンドも完了通知も存在しない。
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                release();
                return;
            }
            if (!registered)
            {
                registered = true;
                RenderPipelineManager.endContextRendering += End;
                Application.quitting += Drain;
                #if UNITY_EDITOR
                UnityEditor.EditorApplication.update += Poll;
                UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Drain;
                #endif
            }
            pending.Add(release);
        }
        private static void End(ScriptableRenderContext context, List<UnityEngine.Camera> cameras)
        {
            Poll(); Submit();
        }
        private static void Submit()
        {
            if(pending.Count==0){return;}
            var receipt=new Receipt { Releases=pending.ToArray(),Buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4) };
            pending.Clear();receipt.Buffer.SetData(new uint[1]);
            // GeometryPoolと同じqueue順序。cameraが記録中の間に直接解放しない。
            receipt.Request=AsyncGPUReadback.Request(receipt.Buffer);receipts.Add(receipt);
        }
        private static void Poll()
        {
            for (int i = receipts.Count - 1; i >= 0; i--)
            {
                var receipt=receipts[i];
                if(!receipt.Request.done||receipt.Request.hasError){continue;}
                receipts.RemoveAt(i);receipt.Buffer.Dispose();foreach(var release in receipt.Releases){release();}
            }
        }
        internal static void Drain()
        {
            // Reload/終了はrender callbackの外。放棄されたgraphを再提出せず、それまでのqueueを覆う。
            Submit();
            foreach(var receipt in receipts){if(!receipt.Request.done){var request=receipt.Request;request.WaitForCompletion();}}
            Poll();
            if(receipts.Count!=0){Debug.LogError("Saturn VG resource retirement failed: GPU completion receipt unavailable; resources were not declared released.");}
        }
    }
}
