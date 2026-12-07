using System;
using System.Collections.Generic;

namespace Omni.Verification.Reference
{
    /// <summary>1画素の点とアンチエイリアス線を、CPU のカメラで投影して画素へ変換します。</summary>
    internal static class OmniReferenceScreenGeometry
    {
        internal readonly struct Primitive
        {
            internal readonly D3 Start, End, Color;
            internal readonly bool IsPoint;

            internal Primitive(D3 start, D3 end, D3 color, bool isPoint)
            {
                Start = start;
                End = end;
                Color = color;
                IsPoint = isPoint;
            }
        }

        internal readonly struct Pixel
        {
            internal readonly D3 Color;
            internal readonly double Depth, Coverage;

            internal Pixel(D3 color, double depth, double coverage)
            {
                Color = color;
                Depth = depth;
                Coverage = coverage;
            }
        }

        internal static Dictionary<int, Pixel> Rasterize(OmniReferenceScene scene, D3 projectionScale, int width, int height)
        {
            var pixels = new Dictionary<int, Pixel>();
            var camera = scene.Camera;
            foreach (Primitive primitive in scene.ScreenPrimitives)
            {
                D3 start = camera.Rotation.Conjugate.Rotate(primitive.Start - camera.Position);
                D3 end = camera.Rotation.Conjugate.Rotate(primitive.End - camera.Position);
                if (start.Z < camera.Near && end.Z < camera.Near) continue;
                if (start.Z < camera.Near) start += (end - start) * ((camera.Near - start.Z) / (end.Z - start.Z));
                if (end.Z < camera.Near) end += (start - end) * ((camera.Near - end.Z) / (start.Z - end.Z));
                start = Project(start, projectionScale, width, height);
                end = Project(end, projectionScale, width, height);
                if (primitive.IsPoint)
                {
                    // 点を囲う1画素の正方形の左上側が、画素中心と重なる場合の所属先です。
                    if (start.X > 0 && start.X <= width && start.Y >= 0 && start.Y < height)
                        Write((int)Math.Ceiling(start.X) - 1, (int)Math.Floor(start.Y), start.Z, 1, primitive.Color);
                    continue;
                }
                RasterizeLine(start, end, primitive.Color);
            }
            return pixels;

            void Write(int x, int y, double depth, double coverage, D3 color)
            {
                if (coverage <= 0 || (uint)x >= (uint)width || (uint)y >= (uint)height) return;
                int index = y * width + x;
                if (!pixels.TryGetValue(index, out Pixel previous) || depth < previous.Depth)
                    pixels[index] = new Pixel(color, depth, coverage);
            }

            void RasterizeLine(D3 start, D3 end, D3 color)
            {
                D3 delta = end - start;
                bool vertical = Math.Abs(delta.Y) >= Math.Abs(delta.X);
                int major = vertical ? 1 : 0;
                int minor = 1 - major;
                if (delta[major] == 0) return;
                int size = vertical ? height : width;
                int crossSize = vertical ? width : height;
                int low = (int)Math.Clamp(Math.Ceiling(Math.Min(start[major], end[major]) - 0.5), 0, size);
                int high = (int)Math.Clamp(Math.Ceiling(Math.Max(start[major], end[major]) - 0.5), 0, size);
                for (int coordinate = low; coordinate < high; coordinate++)
                {
                    double t = (coordinate + 0.5 - start[major]) / delta[major];
                    double center = start[minor] + delta[minor] * t;
                    if (center < -1 || center > crossSize + 1) continue;
                    double depth = 1 / ((1 - t) / start.Z + t / end.Z);
                    int first = (int)Math.Floor(center - 0.5);
                    for (int cross = first; cross <= first + 1; cross++)
                    {
                        // 1画素幅の線と画素の重なりで、線の色を線形空間で合成します。
                        double coverage = 1 - Math.Abs(cross + 0.5 - center);
                        Write(vertical ? cross : coordinate, vertical ? coordinate : cross, depth, coverage, color);
                    }
                }
            }
        }

        private static D3 Project(D3 value, D3 scale, int width, int height) =>
            new((1 + value.X * scale.X / value.Z) * (width * 0.5),
                (1 + value.Y * scale.Y / value.Z) * (height * 0.5), value.Z);
    }
}
