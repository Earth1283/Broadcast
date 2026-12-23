using static Broadcast.Core.RelayText;
using System.Security.Cryptography;
using System.Text.Json;
using Broadcast.Core;
using Microsoft.Win32;

namespace Broadcast.Classroom;

internal static class LocalState
{
    private static readonly object LogLock = new();
    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BroadcastClassroom");
    private static string CredentialPath => Path.Combine(Folder, "device.credential");
    public static ConfigLocation Config { get; } = new(AppContext.BaseDirectory, Folder);

    public static string? SuggestedConfig()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (StartupConfig() is { } startup) return startup;
        var root = ConfigLocation.Beside(@"D:\");
        return File.Exists(root) ? root : null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? StartupConfig()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (key?.GetValue("BroadcastClassroom") is not string entry) return null;
        var exe = entry.TrimStart().Split('"').ElementAtOrDefault(1);
        if (exe is null || !Path.IsPathFullyQualified(exe) || !Path.GetFileName(exe).Equals("Broadcast.Classroom.exe", StringComparison.OrdinalIgnoreCase)
            || new Uri(exe).IsUnc || Path.GetDirectoryName(exe) is not { } folder) return null;
        var path = ConfigLocation.Beside(folder);
        return File.Exists(path) ? path : null;
    }

    public static DeviceCredential? LoadDevice()
    {
        if (!File.Exists(CredentialPath) || !OperatingSystem.IsWindows()) return null;
        return JsonSerializer.Deserialize<DeviceCredential>(ProtectedData.Unprotect(File.ReadAllBytes(CredentialPath), null, DataProtectionScope.CurrentUser), Json.Options);
    }

    public static void SaveDevice(DeviceCredential device)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(L("设备绑定仅在 Windows 上保存"));
        Directory.CreateDirectory(Folder);
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(device, Json.Options), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(CredentialPath + ".tmp", bytes);
        File.Move(CredentialPath + ".tmp", CredentialPath, true);
    }

    public static void ForgetDevice() { File.Delete(CredentialPath); }
    public static void EnableAutoStart()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        key.SetValue("BroadcastClassroom", "\"" + Environment.ProcessPath + "\" --background");
    }

    public static void Log(Exception error)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "client.log");
        lock (LogLock)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".previous", true);
            File.AppendAllText(path, DateTimeOffset.Now.ToString("O") + " " + error + Environment.NewLine);
        }
    }
}
