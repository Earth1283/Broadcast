using static Broadcast.Core.RelayText;
using System.Text.Json;
using Broadcast.Core;

namespace Broadcast.Classroom;

// Remember the user's selection separately from the main client's credentials.
// Never silently fall back to another server when the selected file moves or changes.
internal sealed class ConfigLocation(string appFolder, string userFolder)
{
    private sealed record Selection(string Path, string Server);
    private readonly string _selection = Path.Combine(userFolder, "schedule-client-config.json");
    public string? CurrentPath { get; private set; }

    // The selected executable is a location hint only. Never launch it.
    public static string ResolveSource(string path, bool folder)
    {
        if (!Path.IsPathFullyQualified(path) || (OperatingSystem.IsWindows() && new Uri(path).IsUnc))
            throw new InvalidDataException(L("请选择本机文件。"));
        if (folder) return Beside(path);
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return path;
        if (!Path.GetFileName(path).Equals("Broadcast.Classroom.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L("请选择原程序 Broadcast.Classroom.exe，或直接选择安装文件夹。"));
        return Beside(Path.GetDirectoryName(path)!);
    }

    public static string Beside(string folder)
    {
        var local = Path.Combine(folder, "appsettings.local.json");
        return File.Exists(local) ? local : Path.Combine(folder, "appsettings.json");
    }

    public static string Server(ServiceConfig config)
    {
        if (!Uri.TryCreate(config.SupabaseUrl, UriKind.Absolute, out var url) ||
            url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0 ||
            !(url.Scheme == "https" || (url.Scheme == "http" && url.IsLoopback)))
            throw new InvalidDataException(L("请检查 Supabase 服务地址。"));
        return url.AbsoluteUri.TrimEnd('/');
    }

    public static ServiceConfig Read(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L("请选择本机的 JSON 配置文件。"));
        if (OperatingSystem.IsWindows() && new Uri(path).IsUnc)
            throw new InvalidDataException(L("请选择本机的 JSON 文件。"));
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException(L("配置文件过大。"));
        using var reader = new StreamReader(file);
        var config = JsonSerializer.Deserialize<ServiceConfig>(reader.ReadToEnd(), Json.Options);
        if (config is null || !config.IsConfigured || string.IsNullOrWhiteSpace(config.AdminEmail))
            throw new InvalidDataException(L("配置不完整。请检查 Supabase、管理员邮箱和腾讯云语音设置。"));
        Server(config);
        return config;
    }

    public ServiceConfig Load()
    {
        if (!File.Exists(_selection))
        {
            CurrentPath = Beside(appFolder);
            return File.Exists(CurrentPath) ? Read(CurrentPath) : new();
        }
        var saved = JsonSerializer.Deserialize<Selection>(File.ReadAllText(_selection))
            ?? throw new InvalidDataException(L("请重新选择配置文件。"));
        CurrentPath = saved.Path;
        var config = Read(saved.Path);
        if (Server(config) != saved.Server) throw new InvalidDataException(L("服务地址已更改，请检查原配置文件。"));
        return config;
    }

    public void Save(string path, ServiceConfig config, ServiceConfig current)
    {
        var server = Server(config);
        if (Read(path) != config) throw new InvalidDataException(L("配置文件已更改，请重新选择并确认。"));
        var previous = current.IsConfigured ? Server(current) : null;
        if (File.Exists(_selection))
            previous = JsonSerializer.Deserialize<Selection>(File.ReadAllText(_selection))?.Server ?? previous;
        if (previous is not null && previous != server)
            throw new InvalidDataException(L("服务地址与原配置不符，无法复用设备登录信息。"));
        Directory.CreateDirectory(userFolder);
        File.WriteAllText(_selection + ".tmp", JsonSerializer.Serialize(new Selection(path, server)));
        File.Move(_selection + ".tmp", _selection, true);
        CurrentPath = path;
    }
}
