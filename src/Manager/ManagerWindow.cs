using System.ComponentModel;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SnowMira;

internal sealed partial class ManagerWindow : Form
{
    private const string HostName = "snowmira.local";
    private const string StartPage = "https://" + HostName + "/index.html";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _dataDirectory;
    private readonly ProfileStore _profiles;
    private readonly DesktopRuntime _runtime;
    private readonly ManagerActions _actions;
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _trayMenu = new() { ShowImageMargin = false };
    private bool _busy;
    private bool _exitRequested;

    public ManagerWindow(string localDataDirectory)
    {
        _dataDirectory = Path.Combine(localDataDirectory, Program.AppName);
        var icons = new ProfileIcons(_dataDirectory);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        var shortcuts = new DesktopShortcuts(desktop, Application.ExecutablePath, icons);
        _profiles = new ProfileStore(_dataDirectory, shortcuts);
        _runtime = new DesktopRuntime(this, icons, () => _actions!.Preferences.WindowLabelsEnabled);
        _actions = new ManagerActions(_dataDirectory, _profiles, icons, shortcuts, _runtime, this, () => _backdrop.Attached, ApplyAppearance);
        _runtime.Changed += status => Reply(new { type = "running", running = status });

        Text = Program.AppName;
        Size = new Size(1120, 720);
        MinimumSize = new Size(730, 550);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = BackdropFallback;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        _trayMenu.Items.Add("打开 SnowMira", null, (_, _) => RestoreManager());
        _trayMenu.Items.Add("退出 SnowMira", null, (_, _) => ExitManager());
        _tray = new NotifyIcon { Text = Program.AppName, Icon = Icon, ContextMenuStrip = _trayMenu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreManager(); };
        _view.DefaultBackgroundColor = Color.Transparent;
        Controls.Add(_view);
        Shown += async (_, _) => await InitializeViewAsync();
    }

    private async Task InitializeViewAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(_dataDirectory, "WebView2"));
            if (IsDisposed) return;
            await _view.EnsureCoreWebView2Async(environment);
            if (IsDisposed) return;
            var core = _view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Profile.IsPasswordAutosaveEnabled = false;
            core.Settings.IsNonClientRegionSupportEnabled = true;
            core.AddWebResourceRequestedFilter($"https://{HostName}/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += HandleWebResourceRequested;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != StartPage;
            core.FrameNavigationStarting += (_, args) => args.Cancel = true;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.WebMessageReceived += ReceiveMessage;
            core.Navigate(StartPage);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            NoticeWindow.Display("请安装 Microsoft Edge WebView2 Runtime 后重新打开此程序。", this);
            ExitManager();
        }
        catch (Exception)
        {
            if (IsDisposed) return;
            NoticeWindow.Display("无法初始化管理界面。请检查 WebView2 Runtime 和程序目录。", this);
            ExitManager();
        }
    }

    private void HandleWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        const string originPrefix = "https://" + HostName + "/";
        if (!args.Request.Uri.StartsWith(originPrefix, StringComparison.OrdinalIgnoreCase)) return;

        var relative = Uri.UnescapeDataString(args.Request.Uri[originPrefix.Length..].Split('?', '#')[0]);
        string? fullPath = null;
        if (relative.StartsWith("backgrounds/", StringComparison.OrdinalIgnoreCase))
        {
            var fileName = Path.GetFileName(relative["backgrounds/".Length..]);
            if (!string.IsNullOrEmpty(fileName))
                fullPath = Path.Combine(_dataDirectory, "backgrounds", fileName);
        }
        else
        {
            var wwwroot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
            var candidate = Path.GetFullPath(Path.Combine(wwwroot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (candidate.StartsWith(wwwroot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                fullPath = candidate;
        }

        if (fullPath is null || !File.Exists(fullPath))
        {
            args.Response = _view.CoreWebView2.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
            return;
        }

        var contentType = Path.GetExtension(fullPath).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "application/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
        var stream = new MemoryStream(File.ReadAllBytes(fullPath));
        args.Response = _view.CoreWebView2.Environment.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {contentType}");
    }

    private async void ReceiveMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != StartPage) return;

        string? requestId = null;
        var acquired = false;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            var request = json.RootElement;
            var action = request.ValueKind == JsonValueKind.Object
                && request.TryGetProperty("action", out var act) && act.ValueKind == JsonValueKind.String
                ? act.GetString() : null;
            if (HandleWindowAction(action, request)) return;
            requestId = request.ValueKind == JsonValueKind.Object
                && request.TryGetProperty("requestId", out var idProp) && idProp.ValueKind == JsonValueKind.String
                ? idProp.GetString() : null;
            if (requestId is null) return;
            if (_busy) throw new UserError("上一项操作正在处理，请稍后重试。");
            _busy = acquired = true;
            var result = await _actions.DispatchAsync(action, request);
            Reply(new { requestId, ok = true, result });
        }
        catch (Exception exception) when (requestId is not null)
        {
            var error = exception switch
            {
                UserError userError => userError.Message,
                UnauthorizedAccessException => "Windows 拒绝访问目标目录或文件，请检查权限。",
                IOException => "无法读取或保存本地文件，请检查目录权限和文件占用情况。",
                Win32Exception => "Windows 无法完成该操作，请检查客户端安装和目录权限。",
                JsonException => "读取本地数据失败，请检查环境列表文件是否有效。",
                _ => "操作失败，请刷新界面后重试。"
            };
            Reply(new { requestId, ok = false, error });
        }
        catch (JsonException) { }
        finally
        {
            if (acquired) _busy = false;
        }
    }

    private void Reply(object payload)
    {
        if (!IsDisposed && _view.CoreWebView2 is { } core)
            core.PostWebMessageAsJson(JsonSerializer.Serialize(payload, JsonOptions));
    }

    internal void RequestActivation(Guid id)
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(() => ActivateProfile(id)); }
        catch (InvalidOperationException) { }
    }

    private async void ActivateProfile(Guid id)
    {
        if (_exitRequested || IsDisposed) return;
        if (id == Guid.Empty) { RestoreManager(); return; }
        try
        {
            var catalog = _profiles.Read();
            var profile = catalog.Profiles.Find(item => item.Id == id)
                ?? throw new UserError("此快捷方式对应的环境已从管理列表移除。");
            await _runtime.RefreshAsync(catalog.Profiles.ToArray());
            if (_exitRequested || IsDisposed) return;
            await _actions.StartProfileAsync(profile);
        }
        catch (Exception error)
        {
            if (_exitRequested || IsDisposed) return;
            RestoreManager();
            NoticeWindow.Display(error is UserError ? error.Message : "无法启动此环境，请检查安装和环境配置。", this);
        }
    }

    private void RestoreManager()
    {
        if (IsDisposed) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref msg, keyData);
        ExitManager();
        return true;
    }

    private void ExitManager()
    {
        _exitRequested = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel && !_exitRequested && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _runtime.Dispose();
        _backdrop.Dispose();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _trayMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
