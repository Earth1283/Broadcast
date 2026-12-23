using static Broadcast.Core.RelayText;
using System.Text.Json;

namespace Broadcast.Core;

public sealed class PreviewPreferences(string folder, Guid deviceId)
{
    private sealed record Settings(bool AutoLive = false, PreviewRequest? Request = null,
        PreviewMode? Choice = null, PreviewChoice? Default = null);

    private readonly string _path = Path.Combine(folder, $"preview-{deviceId:N}.json");
    private readonly object _gate = new();

    public PreviewChoice? DefaultChoice { get { lock (_gate) return FromSettings(Load()); } }

    public static string Label(PreviewMode? mode) => mode switch
    {
        PreviewMode.Live => L("自动共享实时屏幕"),
        PreviewMode.File => L("自动共享指定图片或视频"),
        PreviewMode.Folder => L("自动共享指定文件夹"),
        PreviewMode.Decline => L("自动拒绝"),
        PreviewMode.Ignore => L("自动忽略"),
        _ => L("每次询问"),
    };

    public PreviewChoice? ChoiceFor(PreviewRequest request)
    {
        lock (_gate)
        {
            var settings = Load();
            if (settings.Request == request && settings.Choice is PreviewMode.Decline or PreviewMode.Ignore)
                return new(settings.Choice.Value);
            var choice = FromSettings(settings);
            return IsAvailable(choice) ? choice : null;
        }
    }

    public void SetDefault(PreviewChoice? choice, PreviewRequest? stoppedRequest = null)
    {
        if (!IsAvailable(choice)) throw new IOException(L("所选媒体不可用。请重新选择。"));
        lock (_gate)
        {
            var settings = Load() with { AutoLive = false, Default = choice };
            if (stoppedRequest is not null)
                settings = settings with { Request = stoppedRequest, Choice = PreviewMode.Ignore };
            Save(settings);
        }
    }

    public void Remember(PreviewRequest request, PreviewChoice choice)
    {
        lock (_gate)
        {
            // Keep manual refusals and prevent a manual choice from falling through to
            // a different sharing source after restart.
            var settings = Load();
            var mode = choice.Mode switch
            {
                PreviewMode.Live when FromSettings(settings)?.Mode is not (PreviewMode.File or PreviewMode.Folder) => (PreviewMode?)null,
                PreviewMode.Decline => PreviewMode.Decline,
                _ => PreviewMode.Ignore,
            };
            Save(settings with { Request = mode.HasValue ? request : null, Choice = mode });
        }
    }

    private static PreviewChoice? FromSettings(Settings settings) =>
        settings.Default ?? (settings.AutoLive ? new(PreviewMode.Live) : null);

    private static bool IsAvailable(PreviewChoice? choice) => choice switch
    {
        null or { Mode: PreviewMode.Live or PreviewMode.Decline or PreviewMode.Ignore, Path: null } => true,
        { Mode: PreviewMode.File, Path: { } file } => Path.IsPathFullyQualified(file) && File.Exists(file),
        { Mode: PreviewMode.Folder, Path: { } folder } => Path.IsPathFullyQualified(folder) && Directory.Exists(folder),
        _ => false,
    };

    private Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private void Save(Settings settings)
    {
        Directory.CreateDirectory(folder);
        var temporary = _path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, _path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
