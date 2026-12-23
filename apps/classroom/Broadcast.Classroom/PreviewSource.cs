using Broadcast.Core;
using static Broadcast.Core.RelayText;

namespace Broadcast.Classroom;

internal static class PreviewSource
{
    public static readonly string[] Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.mp4", "*.mov", "*.m4v", "*.wmv", "*.avi"];
    private static readonly string[] VideoExtensions = [".mp4", ".mov", ".m4v", ".wmv", ".avi"];

    public static bool Supports(string path) => Patterns.Contains("*" + Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    public static bool IsVideo(string? path) => VideoExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string Label(PreviewChoice? choice) => choice switch
    {
        { Mode: PreviewMode.Live } => L("实时主屏幕截图"),
        { Mode: PreviewMode.File, Path: var path } => IsVideo(path) ? L("本地视频帧") : L("本地图片"),
        { Mode: PreviewMode.Folder } => L("本地媒体文件夹"),
        _ => "—",
    };

    public static string Activity(PreviewStatus? preview, bool online) => preview switch
    {
        { Request: null } or null => L("没有预览请求"),
        { Choice: null } => L("等待选择"),
        { Choice.Mode: PreviewMode.Decline } => L("已拒绝本次请求。"),
        { Choice.Mode: PreviewMode.Ignore } => L("已忽略本次请求。"),
        _ when !online => L("离线，预览已暂停"),
        { Error: { } error } => error,
        { LastUploadedAt: null } => L("等待首次上传"),
        _ => L("正在共享预览"),
    };
}
