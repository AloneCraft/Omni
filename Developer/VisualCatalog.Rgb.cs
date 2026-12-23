using System.Text.Json.Nodes;
using System.Text.Json;
using SkiaSharp;

namespace Omni.Developer;

internal sealed partial class VisualCatalog
{
    const int Width=640, Height=360, Count=Width*Height;

    // チャンネルの最大絶対差が 1 以上の画素を 8 近傍でつなぐ。旧承認や数値限界は参照しない。
    static JsonObject RawRgb(byte[] a, byte[] b, out byte[] mask, out byte[] peak, out List<int[]> regions)
    {
        Check(a.Length==Count*3 && b.Length==a.Length,"RGB size");
        int maximum=0, different=0, first=0;
        long sum=0,squared=0;
        long[] signed=new long[3];
        mask=new byte[a.Length];
        peak=new byte[a.Length];
        var levels=new byte[Count];
        for(int k=0;k<a.Length;k++)
        {
            int delta=b[k]-a[k], abs=Math.Abs(delta);
            signed[k%3]+=delta;
            sum+=abs;
            squared+=delta*delta;
            if(abs>maximum){maximum=abs;first=k/3;}
            levels[k/3]=Math.Max(levels[k/3],(byte)abs);
        }
        for(int i=0;i<Count;i++)
        {
            if(levels[i]==0)continue;
            different++;
            mask[3*i]=mask[3*i+1]=mask[3*i+2]=255;
            if(levels[i]==maximum)peak[3*i]=255;
        }
        regions=[];
        var queue=new int[Count];
        for(int i=0;i<Count;i++)
        {
            if(levels[i]==0)continue;
            int x0=Width,y0=Height,x1=0,y1=0,n=1;
            queue[0]=i;
            levels[i]=0;
            for(int j=0;j<n;j++)
            {
                int x=queue[j]%Width,y=queue[j]/Width;
                x0=Math.Min(x,x0);x1=Math.Max(x,x1);y0=Math.Min(y,y0);y1=Math.Max(y,y1);
                for(int v=Math.Max(0,y-1);v<=Math.Min(Height-1,y+1);v++)
                for(int u=Math.Max(0,x-1);u<=Math.Min(Width-1,x+1);u++)
                {
                    int next=v*Width+u;
                    if(levels[next]==0)continue;
                    queue[n++]=next;
                    levels[next]=0;
                }
            }
            regions.Add([n,x0,y0,x1,y1]);
        }
        return new JsonObject {
            ["different"]=different,["equal"]=Count-different,["fraction"]=(double)different/Count,
            ["peak"]=maximum,["point"]=maximum==0?null:first,["mae"]=(double)sum/a.Length,
            ["rmse"]=Math.Sqrt((double)squared/a.Length),["signedSum"]=JsonSerializer.SerializeToNode(signed),
            ["regions"]=regions.Count
        };
    }

    static byte[] LosslessFrame(byte[] rgb,int width,int height)
    {
        using var bitmap=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque);
        var pixels=bitmap.GetPixelSpan();
        for(int i=0;i<width*height;i++){
            rgb.AsSpan(3*i,3).CopyTo(pixels.Slice(4*i,3));
            pixels[4*i+3]=255;
        }
        using var encoded=bitmap.Encode(SKEncodedImageFormat.Webp,100) ?? throw new InvalidDataException("WebP");
        byte[] file=encoded.ToArray();
        Check(file.AsSpan(12,4).SequenceEqual("VP8L"u8),"lossless WebP");
        return file[12..];
    }

    static byte[] Animation(params byte[][] frames) => Animation(Width,Height,frames);

    internal static byte[] Animation(int width,int height,byte[][] frames)
    {
        Check(frames.Length==4,"four frames");
        Check(frames.All(f => f.Length == checked(width*height*3)), "frame dimensions");
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        void U24(int x){ w.Write((ushort)x);w.Write((byte)(x>>16)); }
        void Size(){U24(width-1);U24(height-1);}
        w.Write("RIFF"u8);w.Write(0);w.Write("WEBPVP8X"u8);w.Write(10);w.Write(2);Size();
        w.Write("ANIM"u8);w.Write(6);w.Write(0);w.Write((ushort)0);
        foreach(byte[] frame in frames){
            var data=LosslessFrame(frame,width,height);
            w.Write("ANMF"u8);w.Write(16+data.Length);U24(0);U24(0);Size();U24(1000);w.Write((byte)2);w.Write(data);
        }
        stream.Position=4;
        w.Write(checked((int)stream.Length-8));
        var bytes=stream.ToArray();
        VerifyAnimation(bytes,frames,width,height);
        return bytes;
    }

    static void VerifyAnimation(byte[] bytes,byte[][] frames,int width=Width,int height=Height)
    {
        using var input=new SKMemoryStream(bytes);
        using var codec=SKCodec.Create(input);
        Check(codec.FrameCount==4,"WebP frame count");
        Check(codec.Info.Width==width && codec.Info.Height==height,"WebP dimensions");
        using var decoded=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        for(int j=0;j<4;j++){
            Check(codec.GetPixels(decoded.Info,decoded.GetPixels(),new SKCodecOptions(j))==SKCodecResult.Success,"WebP decode");
            var data=decoded.GetPixelSpan();
            for(int i=0;i<width*height;i++)
                if(data[i*4+3]!=255 || !data.Slice(i*4,3).SequenceEqual(frames[j].AsSpan(i*3,3)))
                    throw new InvalidDataException($"WebP RGB {j} {i}");
        }
    }

    static int[] ChangeCounts(byte[] a,byte[] prior,byte[] current)
    {
        var counts=new int[6];
        for(int i=0;i<a.Length;i+=3)
        {
            int x=0,y=0;
            for(int j=i;j<i+3;j++){
                x=Math.Max(x,Math.Abs(prior[j]-a[j]));
                y=Math.Max(y,Math.Abs(current[j]-a[j]));
            }
            counts[x==0?(y==0?5:1):y==0?0:y<x?2:y>x?3:4]++;
        }
        return counts;
    }

    const string RawFolder=Root+"/Objects/Rgb";
    static void SaveAnimation(string key,params byte[][] frames)
    {
        string path=RawFolder+"/"+key+".webp";

        if(File.Exists(path)){
            VerifyAnimation(File.ReadAllBytes(path),frames);
            return;
        }
        var data=Animation(frames);
        using var file=new FileStream(path,FileMode.CreateNew);
        file.Write(data);
    }

    void CollectRaw()
    {
        Directory.CreateDirectory(RawFolder);
        foreach(var group in rows.GroupBy(row=>S(row,"pair")))
        {
            var row=group.First();
            var a=Pixels(S(row,"a"));var b=Pixels(S(row,"b"));
            var stats=RawRgb(a,b,out var mask,out var peak,out var areas);
            string key=group.Key;
            Put("Objects/Rgb/"+key,areas);
            SaveAnimation(key,a,b,mask,peak);
            foreach(var item in group){
                item["rgb"]=stats.DeepClone();
                string before=item["input"]?["beforeRun"]?.ToString()??"";
                // 旧 Toon 記録のうち、比較元が明記され標準画像も同一の 2 件だけを接続する。
                if(before.Length==0 && S(item,"run") is "pr1216toon6p-unitychan" or "pr1216toon6p-unitychan_firefly"
                    && S(item,"note").Contains("比較元 pr1216toon6a"))
                {
                    var id=S(item,"run").Replace("toon6p-","toon6a-");
                    if(rows.Any(r=>S(r,"run")==id))before=id;
                }
                if(before.Length==0)continue;
                var original=rows.Single(r=>S(r,"run")==before);
                Check(S(original,"a")==S(item,"a") && S(original,"n")==S(item,"n"),"比較元の標準画像または対象が異なります");
                var prior=Pixels(S(original,"b"));
                string triple=Key(S(item,"a")+S(original,"b")+S(item,"b"));
                SaveAnimation(triple,a,prior,b,mask);
                item["beforeRun"]=before;
                item["transition"]=triple;
                item["changeCounts"]=JsonSerializer.SerializeToNode(ChangeCounts(a,prior,b));
            }
        }
    }

    static void RawTest()
    {
        byte[] a=new byte[3*Count], b=new byte[a.Length];
        a[0]=1;b[3*(Width+1)+1]=255;b[3*(Width-1)+2]=2;b[3*Width]=4;
        var stats=RawRgb(a,b,out var mask,out var peak,out var areas);
        Check(areas.Count==2 && areas[0][0]==3 && areas[1][0]==1 && S(stats,"different")=="4" &&
              S(stats,"peak")=="255" && peak[3*(Width+1)]==255 && mask[2]==255 &&
              stats["signedSum"]![0]!.GetValue<long>()==3,"8近傍・符号・行境界");
        Check(ChangeCounts(a,b,a).SequenceEqual(new[]{4,0,0,0,0,Count-4}),"解消画素数");
        Animation(a,b,mask,peak);
        var zero=RawRgb(a,a,out _,out var none,out var empty);
        Check(empty.Count==0 && zero["point"]==null && none.All(x=>x==0),"RGB identical");
        Animation(a,a,none,none);
    }
}
