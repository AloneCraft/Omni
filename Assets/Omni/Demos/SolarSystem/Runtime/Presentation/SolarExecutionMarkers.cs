using Unity.Profiling;
namespace Omni.SolarSystem{
    public static class SolarExecutionMarkers{
        public static readonly string[] Names={"Omni.Solar.Director.Evaluate","Omni.Solar.Director.CameraUpdate","Omni.Solar.Director.Exploration","Omni.Solar.Director.WriteCamera","Omni.Solar.Director.Light","Omni.Solar.Motion.Advance","Omni.Solar.Motion.View","Omni.Solar.Motion.Sample","Omni.Solar.Motion.Ground","Omni.Solar.Motion.DataStatus","Omni.Solar.Motion.Color"};
        public static readonly ProfilerMarker Evaluate=new ProfilerMarker(Names[0]),CameraUpdate=new ProfilerMarker(Names[1]),Exploration=new ProfilerMarker(Names[2]),WriteCamera=new ProfilerMarker(Names[3]),Light=new ProfilerMarker(Names[4]),Advance=new ProfilerMarker(Names[5]),View=new ProfilerMarker(Names[6]),Sample=new ProfilerMarker(Names[7]),Ground=new ProfilerMarker(Names[8]);
        public static readonly ProfilerMarker DataStatus=new ProfilerMarker(Names[9]),Color=new ProfilerMarker(Names[10]);
    }
}
