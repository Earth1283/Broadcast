using static Broadcast.Core.RelayText;
using Avalonia;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;

namespace Broadcast.Classroom;

internal static class Program
{
    private static Mutex? _instance;
    internal static readonly string InstanceName = "BroadcastClassroom-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)))[..16];
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string message, string title, uint flags);

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--worker")) return RunWorker(args);
        _instance = new Mutex(true, InstanceName, out var first);
        var relayName = InstanceName + "-Relay";
        if (!first)
        {
            var replace = args.Contains("--replace");
            var alreadyRelay = Mutex.TryOpenExisting(relayName, out var running);
            running?.Dispose();
            if (!alreadyRelay && !replace && Broadcast.Core.RelayProfile.Load().SwitchPrompt && !args.Contains("--background") && OperatingSystem.IsWindows())
            {
                UseLanguage(LoadLanguage());
                var choice = MessageBoxW(IntPtr.Zero,
                    L("要切换到 Campus Relay 吗？\n\n请先右键点击右下角的原广播图标，选择“退出广播”，输入广播管理员密码。\n\n退出后点击“确定”继续。没有密码时请联系学校管理员。"),
                    L("Campus Relay — 先退出原客户端"), 0x41);
                if (choice != 1) return 0;
                replace = true;
            }
            if (!replace || args.Contains("--replace"))
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out);
                    pipe.Connect(1000);
                    pipe.WriteByte(replace ? (byte)2 : (byte)1);
                }
                catch (Exception e) when (e is TimeoutException or IOException) { LocalState.Log(e); }
            }
            if (!replace) return 0;
            try
            {
                if (!_instance.WaitOne(args.Contains("--replace") ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(5)))
                {
                    if (OperatingSystem.IsWindows()) MessageBoxW(IntPtr.Zero, L("原客户端还在运行。请从托盘退出后，再打开 CampusRelay.exe。"), "Campus Relay", 0x40);
                    return 1;
                }
            }
            catch (AbandonedMutexException) { /* The exiting supervisor released ownership. */ }
        }
        using var relay = new Mutex(false, relayName);
        try { return Supervise(args); }
        finally { _instance.ReleaseMutex(); _instance.Dispose(); }
    }

    // The app runs in a child process that is restarted after any abnormal exit; leaving through the tray exits with 0 and ends the loop.
    private static int Supervise(string[] args)
    {
        while (true)
        {
            var started = Stopwatch.GetTimestamp();
            var info = new ProcessStartInfo(Environment.ProcessPath!);
            foreach (var arg in args.Append("--worker")) info.ArgumentList.Add(arg);
            using var worker = Process.Start(info)!;
            worker.WaitForExit();
            if (worker.ExitCode == 0) return 0;
            LocalState.Log(new InvalidOperationException(L("教室程序异常退出（代码 {0}），正在重启", worker.ExitCode)));
            // A crash right at startup waits longer, so a persistent fault does not spin.
            Thread.Sleep(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(10) ? 30_000 : 2_000);
        }
    }

    private static int RunWorker(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LocalState.Log(e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject.ToString()));
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
