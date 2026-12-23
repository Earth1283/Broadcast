using static Broadcast.Core.RelayText;
using Broadcast.Core;
using SkiaSharp;
using Windows.Media.Editing;
using StorageFile = Windows.Storage.StorageFile;

namespace Broadcast.Classroom;

internal static class PreviewMedia
{
    public static async Task<byte[]> CaptureAsync(PreviewChoice choice, int sample, CancellationToken ct)
    {
        if (choice.Mode == PreviewMode.Live) return ScreenCapture.Jpeg();
        var path = choice.Path ?? throw new IOException(L("未选择预览文件"));
        if (choice.Mode == PreviewMode.Folder)
        {
            var files = Directory.EnumerateFiles(path, "*", new EnumerationOptions
            {
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            }).Where(PreviewSource.Supports).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) throw new IOException(L("该文件夹没有支持的图片或视频"));
            path = files[sample % files.Length];
            sample /= files.Length;
        }

        using var source = PreviewSource.IsVideo(path)
            ? await VideoFrameAsync(path, sample, ct)
            : Decode(path);
        ct.ThrowIfCancellationRequested();
        var scale = Math.Min(1, Math.Min(768d / source.Width, 432d / source.Height));
        var width = Math.Max(1, (int)(source.Width * scale));
        var height = Math.Max(1, (int)(source.Height * scale));
        using var frame = new SKBitmap(Math.Max(160, width), Math.Max(48, height));
        using (var canvas = new SKCanvas(frame))
        {
            canvas.Clear(SKColors.Black);
            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.Medium };
            canvas.DrawBitmap(source, SKRect.Create((frame.Width - width) / 2f, (frame.Height - height) / 2f, width, height), paint);
            using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
            paint.Typeface = face;
            paint.TextSize = 15;
            const string label = "MEDIA PREVIEW";
            paint.Color = new SKColor(0, 0, 0, 215);
            canvas.DrawRect(0, frame.Height - 25, paint.MeasureText(label) + 12, 25, paint);
            paint.Color = SKColors.White;
            canvas.DrawText(label, 6, frame.Height - 7, paint);
        }
        return ScreenCapture.Encode(frame);
    }

    private static SKBitmap Decode(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream) ?? throw new IOException(L("无法识别图片格式"));
        if ((long)codec.Info.Width * codec.Info.Height > 64_000_000)
            throw new IOException(L("图片尺寸过大"));
        return SKBitmap.Decode(codec) ?? throw new IOException(L("无法读取图片"));
    }

    private static async Task<SKBitmap> VideoFrameAsync(string path, int sample, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct);
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask(ct);
        var duration = clip.OriginalDuration;
        if (duration <= TimeSpan.Zero) throw new IOException(L("视频时长无效"));
        var composition = new MediaComposition();
        composition.Clips.Add(clip);
        var offset = TimeSpan.FromTicks((TimeSpan.FromSeconds(7).Ticks * (long)sample) % duration.Ticks);
        using var thumbnail = await composition.GetThumbnailAsync(offset, 768, 432, VideoFramePrecision.NearestFrame).AsTask(ct);
        using var stream = thumbnail.AsStreamForRead();
        return SKBitmap.Decode(stream) ?? throw new IOException(L("无法读取视频帧"));
    }
}
