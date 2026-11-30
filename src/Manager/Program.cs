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
        var protocolUri = Array.Find(args, a => a.StartsWith("snowmra://", StringComparison.OrdinalIgnoreCase));
        using var instance = new Mutex(true, $"Local\\{AppName}", out var firstInstance);
        if (!firstInstance)
        {
            try { ManagerActivation.Forward(protocolUri); }
            catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
            {
                NoticeWindow.Display("无法联系已打开的管理器，请从托盘退出管理器后重试。");
            }
            return;
        }

        ManagerWindow manager;
        try { manager = new ManagerWindow(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), protocolUri); }
        catch (UserError error) { NoticeWindow.Display(error.Message); return; }
        using (manager) Run(manager);
    }

    private static void Run(ManagerWindow manager)
    {
        using var stop = new CancellationTokenSource();
        _ = manager.Handle;
        var listener = ManagerActivation.ListenAsync(manager, stop.Token);
        try { Application.Run(manager); }
        finally { stop.Cancel(); listener.GetAwaiter().GetResult(); }
    }
}
