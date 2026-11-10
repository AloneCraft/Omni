using System;
using System.Runtime.InteropServices;
namespace Omni.SolarSystem.Editor{
    internal static class SolarProcessMemory{
#if UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)]private struct Counters{
            public uint Size,PageFaults;public UIntPtr PeakWorking,Working,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile,Private;
        }
        [DllImport("psapi.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetProcessMemoryInfo(IntPtr process,out Counters counters,uint size);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetProcessTimes(IntPtr process,out long creation,out long exit,out long kernel,out long user);
        [StructLayout(LayoutKind.Sequential)]private struct PhysicalMemory{public uint Size,Load;public ulong TotalPhysical,AvailablePhysical,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,AvailableExtended;}
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GlobalMemoryStatusEx(ref PhysicalMemory memory);
#endif
        public static bool TryRead(out long privateBytes,out long workingBytes){
            privateBytes=workingBytes=0;
#if UNITY_EDITOR_WIN
            if(!GetProcessMemoryInfo(new IntPtr(-1),out var counters,(uint)Marshal.SizeOf<Counters>()))return false;
            privateBytes=(long)counters.Private.ToUInt64();workingBytes=(long)counters.Working.ToUInt64();return privateBytes>0&&workingBytes>0;
#else
            return false;
#endif
        }
        public static bool TryReadCpu(out double seconds){
            seconds=0;
#if UNITY_EDITOR_WIN
            if(!GetProcessTimes(new IntPtr(-1),out _,out _,out long kernel,out long user))return false;
            seconds=(kernel+user)*1e-7;return true;
#else
            return false;
#endif
        }
        public static bool TryReadSystemLoad(out uint percent){
            percent=0;
#if UNITY_EDITOR_WIN
            var memory=new PhysicalMemory{Size=(uint)Marshal.SizeOf<PhysicalMemory>()};
            if(!GlobalMemoryStatusEx(ref memory))return false;
            percent=memory.Load;return true;
#else
            return false;
#endif
        }
    }
}
