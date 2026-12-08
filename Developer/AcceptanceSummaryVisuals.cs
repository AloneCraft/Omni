using System.Text.Json.Nodes;
using SkiaSharp;
using static Omni.Developer.AcceptanceSummary;

namespace Omni.Developer;

internal static class AcceptanceSummaryVisuals
{
    private static readonly string[] Steps = ["baseline", "installed", "convert", "restore", "reenter"];
    private const int ColumnWidth = 320, RowHeight = 220, PageRows = 6;

    internal static JsonObject Unavailable(string reason) => new() { ["outcome"] = "Unavailable", ["reason"] = reason };

    internal static JsonObject Compare(string first, string second)
    {
        if (!File.Exists(first) || !File.Exists(second)) return Unavailable("Missing image");
        using var a = Decode(first);
        using var b = Decode(second);
        if (a.Width != b.Width || a.Height != b.Height) return Unavailable("Resolution mismatch");
        SKColor[] left = a.Pixels, right = b.Pixels;
        double mean = 0, sumSquares = 0;
        long rgbDifference = 0, changed = 0;
        for (int i = 0; i < left.Length; i++)
        {
            SKColor x = left[i], y = right[i];
            double intensity = (x.Red + x.Green + x.Blue) / 3d;
            double delta = intensity - mean;
            mean += delta / (i + 1);
            sumSquares += delta * (intensity - mean);
            int difference = Math.Abs(x.Red - y.Red) + Math.Abs(x.Green - y.Green) + Math.Abs(x.Blue - y.Blue);
            rgbDifference += difference;
            if (difference > 16 * 3) changed++;
        }
        double spatial = Math.Sqrt(sumSquares / left.Length);
        if (spatial < 2)
        {
            var blank = Unavailable("Reference is spatially blank");
            blank["referenceSpatialSD"] = spatial;
            return blank;
        }
        return new JsonObject
        {
            ["outcome"] = "RequiresVisualReview", ["meanAbsoluteDifference"] = rgbDifference / (3d * left.Length),
            ["changedFractionOver16"] = changed / (double)left.Length, ["referenceSpatialSD"] = spatial,
            ["reason"] = "Camera.Render comparison; subject visibility and scene determinism require separate review"
        };
    }

    internal static void ContactSheets(string sample)
    {
        var rows = new Dictionary<(string Scene, int Camera), Dictionary<string, (string Path, string Caption)>>();
        foreach (string step in Steps)
        {
            foreach (JsonObject scene in Items(Read(sample, step + ".json")?["scenes"]).OfType<JsonObject>())
            {
                if (Text(scene["path"]) is not string scenePath) continue;
                JsonArray captures = Items(scene["captures"]), notes = Items(scene["captureNotes"]);
                for (int index = 0; index < captures.Count; index++)
                {
                    string camera = index < notes.Count && Text(notes[index]) is string note
                        ? note.Split(';', 2)[0].Replace("Camera.Render: ", "", StringComparison.Ordinal) : $"camera {index}";
                    if (!rows.TryGetValue((scenePath, index), out var cells)) rows.Add((scenePath, index), cells = new(StringComparer.Ordinal));
                    cells[step] = (Text(captures[index]) ?? "", camera);
                }
            }
        }
        int page = 0;
        foreach (var entries in rows.Chunk(PageRows))
        {
            using var sheet = new SKBitmap(ColumnWidth * Steps.Length, RowHeight * entries.Length);
            using var canvas = new SKCanvas(sheet);
            using var font = new SKFont(SKTypeface.Default, 12);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.Clear(new SKColor(34, 34, 34));
            for (int row = 0; row < entries.Length; row++)
            {
                var (key, cells) = entries[row];
                for (int col = 0; col < Steps.Length; col++)
                {
                    string step = Steps[col];
                    bool present = cells.TryGetValue(step, out var image);
                    float x = col * ColumnWidth, y = row * RowHeight;
                    string caption = $"{step}: {Path.GetFileNameWithoutExtension(key.Scene)} / {(present ? image.Caption : $"camera {key.Camera}")}";
                    canvas.DrawText(caption, x + 4, y + 15, SKTextAlign.Left, font, paint);
                    if (!present || !File.Exists(image.Path)) continue;
                    using var bitmap = Decode(image.Path);
                    SKColor[] pixels = bitmap.Pixels;
                    if (pixels.Any(pixel => pixel.Alpha != byte.MaxValue))
                    {
                        for (int i = 0; i < pixels.Length; i++) pixels[i] = pixels[i].WithAlpha(byte.MaxValue);
                        bitmap.Pixels = pixels;
                    }
                    float scale = Math.Min(1, Math.Min(ColumnWidth / (float)bitmap.Width, 180f / bitmap.Height));
                    canvas.DrawBitmap(bitmap, new SKRect(x, y + 24, x + Math.Max(1, MathF.Round(bitmap.Width * scale)),
                        y + 24 + Math.Max(1, MathF.Round(bitmap.Height * scale))));
                }
            }
            canvas.Flush();
            using var png = sheet.Encode(SKEncodedImageFormat.Png, 100);
            using var output = File.Create(Path.Combine(sample, $"contact-{page++:00}.png"));
            png.SaveTo(output);
        }
    }

    private static SKBitmap Decode(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException("Cannot decode image: " + path);
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) == SKCodecResult.Success) return bitmap;
        bitmap.Dispose();
        throw new InvalidDataException("Cannot decode complete image: " + path);
    }
}
