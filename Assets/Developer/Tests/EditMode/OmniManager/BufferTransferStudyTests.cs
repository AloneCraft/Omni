using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// カメラ相対位置を GPU へ送る方法ごとに、主スレッドの時間と、届いた値を比べます。
    /// 時間は処理の発行までで、GPU が受け取る時間は含みません。
    /// </summary>
    [Explicit("転送方法の比較専用です。")]
    public sealed class BufferTransferStudyTests
    {
        private const int Rounds = 64, Warmup = 16;
        private static readonly string[] Methods =
        {
            "SetData", "SetDataNewArray", "CommandBuffer", "LockThenCopy", "LockDirectJob", "SetDataAfterJob"
        };

        [BurstCompile]
        private struct Fill : IJobParallelFor
        {
            [WriteOnly] public NativeArray<float4> Output;
            public float Value;
            public void Execute(int index) => Output[index] = new float4(index, Value, index ^ 0x55, 1);
        }

        [Test]
        public void Compare([Values(10000, 100000, 300000)] int count)
        {
            const int stride = 16;
            string path = Path.Combine("TestResults", "D32Lab", "TransferMethods.csv");
            var times = Methods.ToDictionary(m => m, _ => new List<double>());
            var source = new NativeArray<float4>(count, Allocator.Persistent);
            using var ordinary = new GraphicsBuffer(GraphicsBuffer.Target.Raw, count * 4, 4);
            using var mapped = new GraphicsBuffer(GraphicsBuffer.Target.Raw, GraphicsBuffer.UsageFlags.LockBufferForWrite, count * 4, 4);
            using var commands = new CommandBuffer();
            try
            {
                for (int round = -Warmup; round < Rounds; round++)
                    for (int order = 0; order < Methods.Length; order++)
                    {
                        // 順番による差を消すため、回ごとに並びを逆にします。
                        string method = Methods[(round & 1) == 0 ? order : Methods.Length - 1 - order];
                        float value = round * 10 + order;
                        bool includeJob = method is "LockDirectJob" or "SetDataAfterJob";
                        if (!includeJob) new Fill { Output = source, Value = value }.Schedule(count, 1024).Complete();
                        long start = Stopwatch.GetTimestamp();
                        switch (method)
                        {
                            case "SetData":
                                ordinary.SetData(source);
                                break;
                            case "SetDataNewArray":
                                using (var copy = new NativeArray<float4>(source, Allocator.TempJob)) ordinary.SetData(copy);
                                break;
                            case "CommandBuffer":
                                commands.Clear();
                                commands.SetBufferData(ordinary, source);
                                Graphics.ExecuteCommandBuffer(commands);
                                break;
                            case "LockThenCopy":
                                mapped.LockBufferForWrite<float4>(0, count).CopyFrom(source);
                                mapped.UnlockBufferAfterWrite<float4>(count);
                                break;
                            case "LockDirectJob":
                                new Fill { Output = mapped.LockBufferForWrite<float4>(0, count), Value = value }.Schedule(count, 1024).Complete();
                                mapped.UnlockBufferAfterWrite<float4>(count);
                                break;
                            case "SetDataAfterJob":
                                new Fill { Output = source, Value = value }.Schedule(count, 1024).Complete();
                                ordinary.SetData(source);
                                break;
                        }
                        double ms = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                        if (round >= 0) times[method].Add(ms);
                        if (round == Rounds - 1) Verify(method.StartsWith("Lock", StringComparison.Ordinal) ? mapped : ordinary, count, value, method);
                    }
            }
            finally { source.Dispose(); }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (!File.Exists(path)) File.WriteAllText(path, "count,bytes,method,samples,medianMs,p95Ms,maxMs\n");
            foreach (var pair in times)
            {
                var sorted = pair.Value.OrderBy(v => v).ToArray();
                string line = FormattableString.Invariant(
                    $"{count},{count * stride},{pair.Key},{sorted.Length},{sorted[sorted.Length / 2]:F4},{sorted[(int)(sorted.Length * .95)]:F4},{sorted[^1]:F4}");
                File.AppendAllText(path, line + "\n");
                TestContext.WriteLine(line);
            }
        }

        private static void Verify(GraphicsBuffer buffer, int count, float value, string method)
        {
            var request = AsyncGPUReadback.Request(buffer);
            request.WaitForCompletion();
            Assert.That(request.hasError, Is.False, method);
            var data = request.GetData<float4>();
            for (int i = 0; i < count; i += 997)
                Assert.That(math.all(data[i] == new float4(i, value, i ^ 0x55, 1)), Is.True, $"{method} {i}: {data[i]}");
        }
    }
}
