using System.Text.Json;

namespace Broadcast.Core;

public enum DesktopWidget { Notes, DayCounts, Timer, Timetable }

public sealed record WidgetPosition(int X, int Y)
{
    private static string PathFor(string folder, DesktopWidget widget) => Path.Combine(folder, $"widget-position-{widget}.json");

    public static WidgetPosition? Load(string folder, DesktopWidget widget)
    {
        try { return JsonSerializer.Deserialize<WidgetPosition>(File.ReadAllText(PathFor(folder, widget))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(string folder, DesktopWidget widget, WidgetPosition? position)
    {
        var path = PathFor(folder, widget);
        if (position is null) { File.Delete(path); return; }
        Directory.CreateDirectory(folder);
        var temporary = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(position));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
