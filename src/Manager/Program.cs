namespace SnowMira;

internal static class Program
{
    internal const string AppName = "SnowMira";

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    private static void Main(string[] args)
    {
        SetCurrentProcessExplicitAppUserModelID("SnowLuma.SnowMira");
        ApplicationConfiguration.Initialize();
        Guid id = Guid.Empty;
        if (args.Length != 0 && (args is not [DesktopShortcuts.LaunchOption, var value]
            || !Guid.TryParseExact(value, "D", out id) || id == Guid.Empty))
        {
            NoticeWindow.Display("无法识别环境快捷方式的启动参数。");
            return;
        }
        using var instance = new Mutex(true, $"Local\\{AppName}", out var firstInstance);
        if (!firstInstance)
        {
            try { ManagerActivation.Forward(id); }
            catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
            {
                NoticeWindow.Display("无法联系已打开的管理器，请从托盘退出管理器后重试。");
            }
            return;
        }

        WarnInheritedCodexEnvironment();

        ManagerWindow manager;
        try { manager = new ManagerWindow(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); }
        catch (UserError error) { NoticeWindow.Display(error.Message); return; }
        using (manager) Run(manager, id);
    }

    private static void WarnInheritedCodexEnvironment()
    {
        var conflicts = Environment.GetEnvironmentVariables().Keys
            .Cast<string>()
            .Where(name => name.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (conflicts.Length > 0)
            NoticeWindow.Display($"检测到系统环境变量中存在 {string.Join("、", conflicts)}，可能会影响多环境隔离运行。");
    }

    private static void Run(ManagerWindow manager, Guid id)
    {
        using var stop = new CancellationTokenSource();
        _ = manager.Handle;
        var listener = ManagerActivation.ListenAsync(manager, stop.Token);
        if (id != Guid.Empty) manager.Shown += (_, _) => { manager.Hide(); manager.RequestActivation(id); };
        try { Application.Run(manager); }
        finally { stop.Cancel(); listener.GetAwaiter().GetResult(); }
    }
}
