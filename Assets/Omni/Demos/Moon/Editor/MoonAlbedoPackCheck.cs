using System;
using System.IO;
using System.Text;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;

namespace Omni.Moon.Editor{
    /// <summary>
    /// 診断: 焼いた色の pack の Cell のタイル(階層 0〜1)の平均色を、元の画像を同じ方向で引いた平均色と比べる(タイルが別の場所の色になっていないか)。
    /// 入口: -executeMethod Omni.Moon.Editor.MoonAlbedoPackCheck.RunCommandLine。結果は TestResults/Streaming/moon-albedo-pack-check.txt。
    /// </summary>
    public static class MoonAlbedoPackCheck{
        public static void RunCommandLine(){
            var report=new StringBuilder();
            try{
                MoonAlbedoPackBuilder.EquirectangularSampler lroc=MoonAlbedoPackBuilder.LoadLroc();
                for(int face=0;face<MoonDefinition.FaceCount;face++){
                    string path=Path.Combine(MoonPackBuilder.DefaultOutput,MoonDefinition.AlbedoPackName(face));
                    var pack=new PackFile(File.ReadAllBytes(path));
                    for(int level=0;level<=1;level++){
                        for(uint cy=0;cy<(1u<<level);cy++){
                            for(uint cx=0;cx<(1u<<level);cx++){
                                if(!pack.TryFind(level,cx,cy,out PackEntry entry)){report.AppendLine("face "+face+" L"+level+" "+cx+","+cy+": MISSING");continue;}
                                ImageTile tile=ImageTileCodec.Decode(pack.Content(in entry));
                                byte[] rgba=tile.ToRgba32();
                                int full=tile.Width,border=MoonDefinition.AlbedoBorder,size=full-2*border;
                                double tr=0,tg=0,tb=0,er=0,eg=0,eb=0;double worst=0;int n=0;
                                for(int j=0;j<size;j+=4){
                                    for(int i=0;i<size;i+=4){
                                        int index=((j+border)*full+(i+border))*4;
                                        CubeGridMap.DirectionFromCell(face,level,cx,cy,(i+0.5)/size,(j+0.5)/size,out double x,out double y,out double z);
                                        lroc.Sample(x,y,z,out byte r,out byte g,out byte b);
                                        tr+=rgba[index];tg+=rgba[index+1];tb+=rgba[index+2];er+=r;eg+=g;eb+=b;n++;
                                        worst=Math.Max(worst,Math.Abs(rgba[index]-r));
                                    }
                                }
                                report.AppendLine("face "+face+" L"+level+" "+cx+","+cy+": tileMean="+(tr/n).ToString("0.0")+","+(tg/n).ToString("0.0")+","+(tb/n).ToString("0.0")+
                                    "  expectedMean="+(er/n).ToString("0.0")+","+(eg/n).ToString("0.0")+","+(eb/n).ToString("0.0")+"  worstRedDiff="+worst.ToString("0"));
                            }
                        }
                    }
                }
            }catch(Exception error){report.AppendLine(error.ToString());EditorApplication.Exit(1);return;}
            File.WriteAllText("TestResults/Streaming/moon-albedo-pack-check.txt",report.ToString());
            EditorApplication.Exit(0);
        }
    }
}
