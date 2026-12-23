using System.Text.Json;

namespace Broadcast.Core;

// Only presentation preferences travel between the two UI processes. No device or session data.
public sealed record RelayProfile
{
    public JsonElement? Schedule { get; init; }
    public string WidgetCorner { get; init; } = "free";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowScheduleWidget =>
        Schedule is not { ValueKind: JsonValueKind.Object } options
        || options.TryGetProperty("WidgetEnabled", out var enabled) && enabled.ValueKind != JsonValueKind.False;
    public string NotesCorner { get; init; } = "TR";
    public string DaysCorner { get; init; } = "TR";
    public int Margin { get; init; } = 24;
    public int Gap { get; init; } = 12;
    public int Opacity { get; init; } = 100;
    public int NoteSize { get; init; }
    public bool NewestFirst { get; init; }
    public bool ShowNotes { get; init; } = true;
    public bool ShowRosters { get; init; } = true;
    public bool ShowBirthdays { get; init; } = true;
    public bool ShowBoards { get; init; } = true;
    public bool ShowDays { get; init; } = true;
    public bool ShowTimer { get; init; } = true;
    public bool CornerTimers { get; init; }
    public bool TimerOnTop { get; init; } = true;
    public bool NotesOnTop { get; init; }
    public bool DaysOnTop { get; init; }
    public int BoardSize { get; init; } = 80;
    public bool ReviewEnabled { get; init; } = true;
    public bool CancelInReview { get; init; } = true;
    public int FullscreenReview { get; init; } = 15;
    public int BannerReview { get; init; } = 15;
    public bool ReviewTop { get; init; }
    public bool Emoji { get; init; } = true;
    public bool Bold { get; init; }
    public bool LightAlerts { get; init; }
    public bool EmotionColors { get; init; } = true;
    public int TextScale { get; init; } = 85;
    public int BannerHeight { get; init; } = 100;
    public int BannerOpacity { get; init; } = 100;
    public bool CenterBanner { get; init; }
    public int BannerSize { get; init; } = 44;
    public string BannerPosition { get; init; } = "sender";
    public int Volume { get; init; } = 100;
    public int RepeatLimit { get; init; } = 3;
    public DateTimeOffset? QuietUntil { get; init; }
    public bool SwitchPrompt { get; init; } = true;

    public int ReviewSeconds(Delivery item) => ReviewSeconds(item.Style == "banner");
    public int ReviewSeconds(bool banner) =>
        ReviewEnabled ? Math.Clamp(banner ? BannerReview : FullscreenReview, 0, 20) : 0;
    public int Repeats(int requested, DateTimeOffset now) =>
        Volume <= 0 || QuietUntil > now ? 0 : Math.Min(requested, Math.Clamp(RepeatLimit, 0, 3));

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BroadcastClassroom");
    private const string Filename = "relay-profile.json";
    public static RelayProfile Load(string? folder = null)
    {
        folder ??= Folder;
        var path = Path.Combine(folder, Filename);
        var defaults = new RelayProfile
        {
            ReviewEnabled = !File.Exists(Path.Combine(folder, "review.disabled")),
            SwitchPrompt = !File.Exists(Path.Combine(folder, "switch-prompt.disabled")),
        };
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<RelayProfile>(File.ReadAllText(path)) ?? defaults;
            var legacy = Path.Combine(folder, "widget.json");
            if (File.Exists(legacy)) return defaults with { Schedule = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(legacy)) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return defaults;
    }

    public void Save(string? folder = null)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Filename);
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
