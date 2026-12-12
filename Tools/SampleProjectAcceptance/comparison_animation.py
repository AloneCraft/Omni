"""Render saved comparison evidence as a single, looping animation."""
import math
import os
from pathlib import Path
import tempfile


def component_error(reference, observed):
    from PIL import ImageChops

    if reference.size != observed.size or reference.mode != observed.mode:
        raise ValueError("Comparison images must have matching dimensions and channel layouts")
    channels = iter(ImageChops.difference(reference, observed).split())
    maximum = next(channels)
    for channel in channels:
        maximum = ImageChops.lighter(maximum, channel)
    return maximum


def rgb_stages(peak, threshold):
    # 3コマ目は採点の閾値。最大差がその閾値未満でも、超過0画素を表示する。
    return (1, max(1, round(peak / 8)), threshold + 1, max(1, peak))


def write_animation(output, reference, variants, *, baseline_label="標準", title=None,
                    threshold_only=False):
    """Each variant is (label, image, error, RGB threshold, outcome, metric lines)."""
    from PIL import Image, ImageDraw, ImageFont

    if output.suffix.lower() != ".webp":
        raise ValueError("Comparison animation must end in .webp")
    width, height = reference.size
    fonts = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts"
    regular = ImageFont.truetype(str(fonts / "meiryo.ttc"), 16)
    bold = ImageFont.truetype(str(fonts / "meiryob.ttc"), 20)
    canvas_width = max(640, width)
    canvas_height = height + 92 + 24 * max(len(variant[-1]) for variant in variants)
    background = reference.convert("RGB").point(lambda value: value // 2)
    levels = 64
    ramp = [(127 + round(128 * level / (levels - 1)), 127,
             255 - round(128 * level / (levels - 1))) for level in range(levels)]
    frames, durations = [], []

    def make_frame(pixels, heading, lines):
        canvas = Image.new("RGB", (canvas_width, canvas_height), (29, 34, 41))
        canvas.paste(pixels.convert("RGB"), (0, 0))
        draw = ImageDraw.Draw(canvas)
        draw.text((12, height + 7), heading, font=bold, fill="white")
        if title:
            draw.text((12, height + 36), title, font=regular, fill="#e6edf5")
        for index, line in enumerate(lines):
            draw.text((12, height + 62 + 24 * index), line, font=regular, fill="#e6edf5")
        return canvas

    frames.append(make_frame(reference, baseline_label, []))
    durations.append(1500)
    total = width * height
    for label, image, error, threshold, outcome, metrics in variants:
        status = {"Passed": "合格", "Failed": "不合格", "Unavailable": "判定不能"}.get(outcome)
        variant_title = f"{label}  /  {status}" if status else label
        frames.append(make_frame(image, variant_title, metrics))
        durations.append(1500)
        histogram = error.histogram()
        peak = error.getextrema()[1]
        scale = [round((levels - 1) * min(max(0, delta - 1), peak - 1) / (peak - 1))
                 if peak > 1 else levels - 1 for delta in range(256)]
        colors = Image.merge("RGB", [error.point([ramp[level][channel] for level in scale])
                                     for channel in range(3)])
        cutoffs = (threshold + 1,) if threshold_only else rgb_stages(peak, threshold)
        for stage, cutoff in enumerate(cutoffs, 1):
            count = sum(histogram[cutoff:])
            difference_title = "差分" if threshold_only else f"差分 {stage}/{len(cutoffs)}"
            heading = f"{difference_title}  /  {variant_title}"
            lines = [f"最大チャンネル差 ≥ {cutoff}/255   {count:,}画素 ({count / total:.5%})", *metrics]
            frame = make_frame(background, heading, lines)
            mask = error.point(lambda delta: 255 if delta >= cutoff else 0)
            if 0 < count <= 8:
                draw = ImageDraw.Draw(frame)
                for index, marked in enumerate(mask.tobytes()):
                    if marked:
                        x, y = index % width, index // width
                        bounds = (x - 11, y - 11, x + 11, y + 11)
                        draw.ellipse(bounds, outline=(16, 20, 25), width=5)
                        draw.ellipse(bounds, outline=(255, 237, 135), width=2)
            frame.paste(colors, (0, 0), mask)
            frames.append(frame)
            durations.append(2200)
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=output.parent, suffix=".next", delete=False) as pending:
        staging = Path(pending.name)
    try:
        frames[0].save(staging, format="WEBP", save_all=True, append_images=frames[1:], loop=0,
                       duration=durations, lossless=True, method=2)
        with Image.open(staging) as encoded:
            if encoded.format != "WEBP" or encoded.n_frames != len(frames):
                raise ValueError("Comparison animation has an unexpected format or frame count")
        staging.replace(output)
    finally:
        staging.unlink(missing_ok=True)


def metric_lines(error, threshold, scored_fraction, *, channels=None, perceptual=None, channel_label="RGB"):
    histogram = error.histogram()
    total = error.width * error.height
    lines = [f"{channel_label}最大差 {error.getextrema()[1]}/255   差あり {(total - histogram[0]) / total:.4%}"
             f"   差 > {threshold}  {sum(histogram[threshold + 1:]) / total:.4%}"]
    summary = []
    if scored_fraction is not None:
        summary.append(f"採点対象の閾値超過率 {scored_fraction:.4%}")
    if channels is not None:
        bins = [sum(counts) for counts in zip(*(channel.histogram() for channel in channels))]
        denominator = total * len(channels)
        mae = sum(value * count for value, count in enumerate(bins)) / denominator
        rmse = math.sqrt(sum(value ** 2 * count for value, count in enumerate(bins)) / denominator)
        summary.append(f"MAE {mae:.4f}   RMSE {rmse:.4f}")
    if summary:
        lines.append("   ".join(summary))
    if perceptual:
        values = perceptual["values"]
        lines.extend((f"ΔE00 採点値   平均 {values['mean']:.4f}   最大 {values['maximum']:.4f}",
                      "ΔE00 以上の採点画素率   " + "   ".join(
                          f"≥{band} {values[f'fractionAtLeast{band}']:.4%}" for band in (1, 2, 5))))
    return lines


def comparison_filename(stem, outcome):
    suffix = {"Failed": "-不合格", "Unavailable": "-判定不能"}.get(outcome, "")
    return f"{stem}{suffix}.webp"


def write_synchronized_playback(output, timeline, standard, radial, *, pitch, pairs):
    """Replay matched simulation samples, alternating the standard and radial clips."""
    from PIL import Image, ImageDraw, ImageFont

    if not timeline or pairs < 1 or pitch < 1 or any(b - a != pitch for a, b in zip(timeline, timeline[1:])):
        raise ValueError("Playback requires evenly spaced simulation frames and a positive repetition count")
    width, height = standard[timeline[0]][:2]
    fonts = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts"
    font = ImageFont.truetype(str(fonts / "meiryob.ttc"), 20)
    frames = []
    for label, recording in (("標準", standard), ("対数", radial)):
        for frame in timeline:
            decoded = recording[frame]
            if decoded[:2] != (width, height):
                raise ValueError(f"Playback frame {frame} has a different extent")
            canvas = Image.new("RGB", (width, height + 48), (29, 34, 41))
            canvas.paste(Image.frombytes("RGB", (width, height), decoded[2]), (0, 0))
            ImageDraw.Draw(canvas).text((12, height + 9),
                f"{label}  /  {frame / 60:.3f}秒  /  60 Hzのフレーム {frame}", font=font, fill="white")
            frames.append(canvas)
    clip_durations = [round((i + 1) * pitch * 1000 / 60) - round(i * pitch * 1000 / 60)
                      for i in range(len(timeline))]
    replay = frames * pairs
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=output.parent, suffix=".next", delete=False) as pending:
        staging = Path(pending.name)
    try:
        replay[0].save(staging, format="WEBP", save_all=True, append_images=replay[1:], loop=0,
                       duration=clip_durations * (2 * pairs), lossless=True, method=2)
        with Image.open(staging) as verified:
            if verified.format != "WEBP" or verified.n_frames != len(replay):
                raise ValueError("The recorded playback is missing frames")
        staging.replace(output)
    finally:
        staging.unlink(missing_ok=True)


def write_rgb_pair(output, standard, observed, threshold, outcome, scored_fraction,
                   *, perceptual=None, baseline_label="標準", observed_label="対数", title=None, threshold_only=False):
    from PIL import Image, ImageChops

    reference, actual = (Image.frombytes("RGB", decoded[:2], decoded[2])
                         for decoded in (standard, observed))
    error = component_error(reference, actual)
    metrics = metric_lines(error, threshold, scored_fraction,
                           channels=ImageChops.difference(reference, actual).split(), perceptual=perceptual)
    write_animation(output, reference, [(observed_label, actual, error, threshold, outcome, metrics)],
                    baseline_label=baseline_label, title=title, threshold_only=threshold_only)
    return error
