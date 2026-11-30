using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace SnowMira;

internal sealed record Preferences(
    bool WindowLabelsEnabled = true,
    bool TransparentBackground = true,
    int BackgroundTransparency = 37,
    string? CodexExecutable = null,
    string? EnvironmentDirectory = null,
    bool AutoStartPrompted = false,
    string? CustomBackground = null,
    bool AutoManageShortcuts = true,
    bool AutoApplySystemProxy = true);

internal sealed class ManagerActions(
    string dataDirectory,
    ProfileStore profiles,
    ProfileIcons icons,
    DesktopShortcuts shortcuts,
    DesktopRuntime runtime,
    Form owner,
    Func<bool> backdropAttached,
    Action applyAppearance,
    IProgress<int> updateProgress)
{
    private readonly AppUpdates _updates = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private string PreferencesPath => Path.Combine(dataDirectory, "preferences.json");

    public Preferences Preferences { get; private set; } = ReadPreferences(Path.Combine(dataDirectory, "preferences.json"));
    public string DefaultEnvironmentDirectory => Preferences.EnvironmentDirectory ?? profiles.DefaultParent;
    public int EffectiveTransparency => Preferences.TransparentBackground ? Preferences.BackgroundTransparency : 0;

    public Task<Guid> OpenShortcutAsync(string path) => Task.Run(() =>
    {
        var id = DesktopShortcuts.ReadProfileId(path);
        if (!profiles.Read().Profiles.Any(profile => profile.Id == id))
            throw new UserError("此环境尚未导入。");
        return id;
    });

    public async Task<object?> DispatchAsync(string? action, JsonElement request)
    {
        switch (action)
        {
            case "state":
                Preferences = await Task.Run(() => ReadPreferences(PreferencesPath));
                return await StateAsync();
            case "check-update":
                return await _updates.CheckAsync();
            case "download-update":
                var download = await _updates.DownloadAsync(Path.Combine(dataDirectory, "Updates"), updateProgress);
                Process.Start(new ProcessStartInfo(download) { UseShellExecute = true })?.Dispose();
                return download;
            case "pick-codex-path":
                return PickCodexExecutable();
            case "reset-codex-path":
                await Task.Run(() => profiles.UpdateLaunchSettings(settings => settings with { CodexExecutable = null }));
                SavePreferences(Preferences with { CodexExecutable = null });
                return true;
            case "set-appearance":
                return SetAppearance(Read<AppearanceRequest>(request));
            case "pick-background":
                return PickBackground();
            case "reset-background":
                return ResetBackground();
            case "set-window-labels":
                var enabled = Read<EnabledRequest>(request).Enabled ?? throw new UserError("无法读取环境标识开关状态。");
                return await SetWindowLabelsAsync(enabled);
            case "set-auto-apply-system-proxy":
                var autoProxy = Read<EnabledRequest>(request).Enabled ?? throw new UserError("无法读取自动应用系统代理开关状态。");
                SavePreferences(Preferences with { AutoApplySystemProxy = autoProxy });
                return autoProxy;
            case "set-auto-manage-shortcuts":
                var autoShortcuts = Read<EnabledRequest>(request).Enabled ?? throw new UserError("无法读取快捷方式开关状态。");
                profiles.SetAllShortcutsEnabled(autoShortcuts);
                SavePreferences(Preferences with { AutoManageShortcuts = autoShortcuts });
                return autoShortcuts;
            case "set-auto-start":
                return SetAutoStart(Read<AutoStartRequest>(request));
            case "pick-directory":
                return ChooseFolder("选择目录", false, Read<PathRequest>(request).Path);
            case "set-environment-directory":
                var rawPath = Read<PathRequest>(request).Path;
                var directory = rawPath is null ? null : ProfileStore.NormalizeDirectory(rawPath);
                SavePreferences(Preferences with
                {
                    EnvironmentDirectory = string.Equals(directory, profiles.DefaultParent, StringComparison.OrdinalIgnoreCase)
                        ? null : directory
                });
                return new { preferences = Preferences, defaultParent = DefaultEnvironmentDirectory };
            case "import":
                var root = ChooseFolder("选择包含 codex-home 的环境根目录", true);
                return root is null ? null : new { profiles.Import(root, Preferences.AutoManageShortcuts, Preferences.WindowLabelsEnabled, Preferences.CodexExecutable).Id };
            case "organize":
                var layout = Read<OrganizeRequest>(request).Layout ?? throw new UserError("无法读取目录操作。");
                profiles.ApplyDirectoryChange(layout);
                return null;
            case "create":
                var create = Read<CreateRequest>(request);
                var created = profiles.Create(create.Name ?? "", create.Root ?? "", create.Mode ?? "",
                    create.Model, create.Endpoint, create.GroupId, create.ApiKey, Preferences.AutoManageShortcuts,
                    Preferences.WindowLabelsEnabled, Preferences.CodexExecutable, Preferences.AutoApplySystemProxy);
                if (!string.IsNullOrWhiteSpace(create.IconData))
                {
                    var (iconBytes, isIco) = DecodeIconData(create.IconData);
                    icons.SetCustomBytes(created, iconBytes, isIco);
                    if (created.ShortcutEnabled)
                        shortcuts.UpdateIcon(profiles.Find(created.Id));
                }
                return new { created.Id, shortcutEnabled = created.ShortcutEnabled };
            case "delete-profiles":
                var deleteReq = Read<DeleteProfilesRequest>(request);
                return await DeleteProfilesAsync(deleteReq.Ids ?? []);
            case "check-clipboard-conn":
                return ReadClipboardNewApiConn();
            case "fetch-site-title":
                return await FetchSiteTitleAsync(Read<PathRequest>(request).Path);
            case "fetch-site-icon":
                return await FetchSiteIconAsync(Read<PathRequest>(request).Path);
            case "pick-icon-image":
                return await PickIconImageAsync();
            case "store-icon-preview":
                var previewData = Read<SaveFileRequest>(request).Value ?? throw new UserError("无法读取图标数据。");
                var (previewBytes, previewIsIco) = DecodeIconData(previewData);
                return StorePreview(previewBytes, previewIsIco ? "image/x-icon" : "image/png");
        }

        var id = ReadProfileId(request);
        switch (action)
        {
            case "rename":
                profiles.Rename(id, Read<RenameRequest>(request).Name ?? "");
                _ = runtime.RefreshAsync(profiles.Read().Profiles.ToArray());
                return "已更新环境名称。";
            case "unlink":
                profiles.Unlink(id);
                return "已从管理列表移除。";
        }

        var profile = await Task.Run(() => profiles.Find(id));
        return action switch
        {
            "open" => OpenFolder(profile, Read<OpenRequest>(request).Folder),
            "set-icon" => SetCustomIcon(profile),
            "reset-icon" => ResetIcon(profile),
            "edit-environment" => EditEnvironment(profile, Read<EditEnvironmentRequest>(request)),
            "read-toml" => ReadFile(profile.ConfigPath),
            "read-env" => ReadFile(profile.DotEnvPath),
            "read-proxy" => ReadProxy(profile.DotEnvPath),
            "save-proxy" => SaveProxy(profile, Read<SaveFileRequest>(request)),
            "save-env" => SaveDotEnv(profile, Read<SaveFileRequest>(request)),
            "save-toml" => SaveToml(profile, Read<SaveFileRequest>(request)),
            "set-key" => SetKey(profile, Read<SetKeyRequest>(request)),
            "set-shortcut" => profiles.SetShortcutEnabled(id, Read<EnabledRequest>(request).Enabled ?? throw new UserError("无法读取快捷方式开关状态。")),
            "set-oauth-intercept" => SetOAuthIntercept(profile, Read<EnabledRequest>(request).Enabled ?? throw new UserError("无法读取 OAuth 拦截开关状态。")),
            "set-browser-command" => SetBrowserCommand(profile, Read<SaveFileRequest>(request).Value),
            "read-storage" => await Task.Run(() => ProfileInspector.ReadStorage(profile)),
            "read-sessions" => await Task.Run(() => ProfileInspector.ReadSessions(profile)),
            "read-session-detail" => await Task.Run(() =>
            {
                var req = Read<SessionDetailRequest>(request);
                return ProfileInspector.ReadSessionDetail(profile, req.SessionId ?? "", req.Archived);
            }),
            "read-billing" => await Task.Run(() => ProfileInspector.ReadBilling(profile)),
            "read-tools" => await Task.Run(() => ProfileTransfer.ReadTools(profile)),
            "read-tool" => ReadTool(profile, Read<ToolContentRequest>(request)),
            "save-tool" => SaveTool(profile, Read<ToolContentRequest>(request)),
            "transfer-sessions" => await Task.Run(() => TransferSessions(profile, Read<TransferSessionsRequest>(request))),
            "transfer-tool" => await Task.Run(() => TransferTool(profile, Read<TransferToolRequest>(request))),
            "export-auth-json" => ExportAuthJson(profile, Read<FormatRequest>(request).Format ?? ""),
            "import-auth-json" => ImportAuthJson(profile, Read<SaveFileRequest>(request).Value ?? ""),
            "set-installation-id" => SetInstallationId(profile, Read<SaveFileRequest>(request).Value),
            "repair-shortcut" => RepairShortcut(id),
            "locate-shortcut" => LocateShortcut(profile),
            "start" => await runtime.StartAsync(profile),
            "close" => await runtime.CloseAsync(profile),
            _ => throw new UserError("当前操作不可用。")
        };
    }

    private async Task<object> StateAsync()
    {
        var (registered, groups, ungroupedIndex, ungroupedName, descriptions, executable, clientError) = await Task.Run(() =>
        {
            var catalog = profiles.Read();
            var shortcutErrors = profiles.RestoreMissingShortcuts(catalog);
            var list = catalog.Profiles.ToArray();
            string? autoPath = null;
            string? autoError = null;
            try { autoPath = CodexDesktop.FindExecutable(); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException
                or UnauthorizedAccessException or System.Xml.XmlException)
            { autoError = "暂时无法查询本机 Codex 安装状态。"; }
            string? path = null;
            string? error = null;
            try { path = Preferences.CodexExecutable is { } configured ? CodexDesktop.ValidateExecutable(configured) : autoPath; }
            catch (UserError e) { error = e.Message; }
            return (list, catalog.Groups, catalog.UngroupedIndex, catalog.UngroupedName,
                list.Select(profile => Describe(profile, shortcutErrors.GetValueOrDefault(profile.Id), autoPath, autoError)).ToArray(),
                path, error ?? (Preferences.CodexExecutable is null ? autoError : null));
        });
        var running = await runtime.RefreshAsync(registered);
        return new
        {
            client = new { executable, error = clientError },
            app = new { version = AppUpdates.CurrentVersion, installed = AppUpdates.Installed },
            running,
            preferences = Preferences,
            autoStartEnabled = AutoStart.IsEnabled(),
            backdropAvailable = backdropAttached(),
            defaultParent = DefaultEnvironmentDirectory,
            groups,
            ungroupedIndex,
            ungroupedName,
            profiles = descriptions
        };
    }

    private bool PickCodexExecutable()
    {
        using var picker = new OpenFileDialog
        {
            Title = "选择 Codex 桌面客户端",
            Filter = "Codex 桌面客户端 (ChatGPT.exe)|ChatGPT.exe",
            InitialDirectory = Path.GetDirectoryName(Preferences.CodexExecutable),
            RestoreDirectory = true
        };
        if (picker.ShowDialog(owner) != DialogResult.OK) return false;
        var executable = CodexDesktop.ValidateExecutable(picker.FileName);
        profiles.UpdateLaunchSettings(settings => settings with { CodexExecutable = executable });
        SavePreferences(Preferences with { CodexExecutable = executable });
        return true;
    }

    private async Task<bool> SetWindowLabelsAsync(bool enabled)
    {
        await Task.Run(() => profiles.UpdateLaunchSettings(settings => settings with { WindowLabelsEnabled = enabled }));
        SavePreferences(Preferences with { WindowLabelsEnabled = enabled });
        await runtime.RefreshAsync();
        return enabled;
    }

    private Preferences SetAppearance(AppearanceRequest request)
    {
        try
        {
            if (request.TransparentBackground is not { } transparent ||
                request.BackgroundTransparency is not { } transparency || transparency is < 0 or > 100)
                throw new UserError("无法读取背景设置。");
            SavePreferences(Preferences with { TransparentBackground = transparent, BackgroundTransparency = transparency });
            return Preferences;
        }
        finally { applyAppearance(); }
    }

    private Preferences? PickBackground()
    {
        using var picker = new OpenFileDialog
        {
            Title = "选择全局背景图片",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp",
            RestoreDirectory = true
        };
        if (picker.ShowDialog(owner) != DialogResult.OK) return null;
        var extension = Path.GetExtension(picker.FileName).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
            throw new UserError("不支持的图片格式。");
        var dir = Path.Combine(dataDirectory, "backgrounds");
        Directory.CreateDirectory(dir);
        var fileName = $"custom-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{extension}";
        var destination = Path.Combine(dir, fileName);
        File.Copy(picker.FileName, destination, overwrite: true);
        CleanupOldBackgrounds(dir, fileName);
        SavePreferences(Preferences with { CustomBackground = fileName });
        applyAppearance();
        return Preferences;
    }

    private Preferences ResetBackground()
    {
        CleanupOldBackgrounds(Path.Combine(dataDirectory, "backgrounds"), keepFileName: null);
        SavePreferences(Preferences with { CustomBackground = null });
        applyAppearance();
        return Preferences;
    }

    private static void CleanupOldBackgrounds(string directory, string? keepFileName)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "custom-*"))
        {
            if (keepFileName is not null && string.Equals(Path.GetFileName(file), keepFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private string? SetCustomIcon(Profile profile)
    {
        using var picker = new OpenFileDialog
        {
            Title = "选择环境图标",
            Filter = "图标和 PNG 图片 (*.ico;*.png)|*.ico;*.png",
            RestoreDirectory = true
        };
        if (picker.ShowDialog(owner) != DialogResult.OK) return null;
        icons.SetCustom(profile, picker.FileName);
        shortcuts.UpdateIcon(profiles.Find(profile.Id));
        return "已更新环境图标。";
    }

    private string ResetIcon(Profile profile)
    {
        icons.Reset(profile);
        shortcuts.UpdateIcon(profiles.Find(profile.Id));
        return "已恢复环境名首字图标。";
    }

    private string EditEnvironment(Profile profile, EditEnvironmentRequest request)
    {
        profiles.UpdateEnvironment(profile.Id, request.Name ?? "", request.GroupId, request.Mode ?? "",
            request.Model, request.Endpoint, request.ApiKey);
        _ = runtime.RefreshAsync(profiles.Read().Profiles.ToArray());
        return "已保存环境设置。";
    }

    private static object ReadFile(string path) => new { value = LocalFiles.ReadText(path) };

    private static object ReadProxy(string dotEnvPath) => new { value = DotEnv.ReadProxy(LocalFiles.ReadText(dotEnvPath)) };

    private static string SaveProxy(Profile profile, SaveFileRequest request)
    {
        profile.RequireRoot();
        var original = LocalFiles.ReadText(profile.DotEnvPath);
        var updated = DotEnv.SetProxy(original, request.Value ?? throw new UserError("无法读取代理地址。"));
        if (updated != original) LocalFiles.WriteText(profile.DotEnvPath, updated);
        return "代理设置已保存，下次启动此环境时生效。";
    }

    private static string SaveToml(Profile profile, SaveFileRequest request)
    {
        profile.RequireRoot();
        var content = request.Value ?? throw new UserError("无法读取 config.toml 内容。");
        ProfileConfig.Parse(content);
        LocalFiles.WriteText(profile.ConfigPath, content);
        return "已保存 config.toml。";
    }

    private static string SaveDotEnv(Profile profile, SaveFileRequest request)
    {
        if (!Directory.Exists(profile.Home))
            throw new UserError("找不到此环境的配置目录。");
        var content = request.Value ?? throw new UserError("无法读取 .env 内容。");
        LocalFiles.WriteText(profile.DotEnvPath, content);
        return ".env 已保存，下次启动此环境时生效。";
    }

    private static bool SetOAuthIntercept(Profile profile, bool enabled)
    {
        EnvironmentSettings.Update(profile, settings => settings with { OAuthInterceptEnabled = enabled });
        return enabled;
    }

    private static string? SetBrowserCommand(Profile profile, string? template)
    {
        var normalized = string.IsNullOrWhiteSpace(template) ? null : template.Trim();
        if (normalized is { Length: > 2048 })
            throw new UserError("浏览器启动命令行模板过长。");
        EnvironmentSettings.Update(profile, settings => settings with { BrowserCommandTemplate = normalized });
        return normalized;
    }

    private string TransferSessions(Profile source, TransferSessionsRequest req)
    {
        var target = profiles.Find(req.TargetId);
        int count = ProfileTransfer.TransferSessions(source, target, req.SessionIds ?? [], req.Move);
        return $"已{(req.Move ? "转移" : "复制")} {count} 个会话到「{target.Name}」。";
    }

    private static object ReadTool(Profile profile, ToolContentRequest req) =>
        new { value = ProfileTransfer.ReadToolContent(profile, req.Kind ?? "", req.ItemId ?? "") };

    private static string SaveTool(Profile profile, ToolContentRequest req)
    {
        ProfileTransfer.SaveToolContent(profile, req.Kind ?? "", req.ItemId ?? "", req.Value ?? "");
        return $"已保存「{req.ItemId}」。";
    }

    private string TransferTool(Profile source, TransferToolRequest req)
    {
        var target = profiles.Find(req.TargetId);
        ProfileTransfer.TransferTool(source, target, req.Kind ?? "", req.ItemId ?? "", req.Move);
        return $"已{(req.Move ? "转移" : "复制")}「{req.ItemId}」到「{target.Name}」。";
    }

    private static string ExportAuthJson(Profile profile, string format)
    {
        var json = ProfileAuth.Export(profile, format);
        Clipboard.SetText(json);
        return $"已复制 {format.ToUpperInvariant()} 格式配置到剪贴板。";
    }

    private static string ImportAuthJson(Profile profile, string json)
    {
        ProfileAuth.Import(profile, json);
        return "已导入凭证并更新接入配置。";
    }

    private static string SetInstallationId(Profile profile, string? value)
    {
        profile.RequireRoot();
        Directory.CreateDirectory(profile.Home);
        string id;
        if (string.IsNullOrWhiteSpace(value))
            id = Guid.NewGuid().ToString("D");
        else if (Guid.TryParse(value.Trim(), out var guid))
            id = guid.ToString("D");
        else
            throw new UserError("请输入有效的 UUID 格式 Install ID。");
        LocalFiles.WriteText(Path.Combine(profile.Home, "installation_id"), id);
        return id;
    }

    public (Guid? Id, string Message) HandleProtocolUri(string rawUri)
    {
        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out var uri) || !uri.Scheme.Equals("snowmra", StringComparison.OrdinalIgnoreCase))
            throw new UserError("无效的 snowmra:// 链接。");

        var query = ParseQuery(uri.Query);
        if (uri.Host.Equals("open", StringComparison.OrdinalIgnoreCase))
        {
            if (query.TryGetValue("id", out var idStr) && Guid.TryParse(idStr, out var targetId))
                return (profiles.Find(targetId).Id, "已定位到环境。");
            throw new UserError("snowmra://open 缺少有效的 id 参数。");
        }

        string? decodedJson = DecodeJsonParam(FirstQuery(query, "json", "auth"));
        var endpoint = FirstQuery(query, "endpoint", "baseUrl", "base_url");
        var apiKey = FirstQuery(query, "apiKey", "api_key", "key");
        var model = FirstQuery(query, "model");
        var proxy = FirstQuery(query, "proxy");
        var mode = FirstQuery(query, "mode") ?? (!string.IsNullOrWhiteSpace(apiKey) || !string.IsNullOrWhiteSpace(endpoint) ? "api-key" : "oauth");
        var name = FirstQuery(query, "name") ?? (Uri.TryCreate(endpoint, UriKind.Absolute, out var ep) ? ep.Host : "新环境");

        var root = AllocateEnvironmentDirectory(name);
        var created = profiles.Create(
            name,
            root,
            mode,
            model,
            endpoint,
            groupId: null,
            apiKey: mode == "api-key" ? (string.IsNullOrWhiteSpace(apiKey) ? "sk-pending" : apiKey) : null,
            createShortcut: Preferences.AutoManageShortcuts,
            labels: Preferences.WindowLabelsEnabled,
            executable: Preferences.CodexExecutable,
            applySystemProxy: string.IsNullOrWhiteSpace(proxy) && Preferences.AutoApplySystemProxy);

        if (!string.IsNullOrWhiteSpace(proxy))
            LocalFiles.WriteText(created.DotEnvPath, DotEnv.SetProxy(LocalFiles.ReadText(created.DotEnvPath), proxy));

        if (!string.IsNullOrWhiteSpace(decodedJson))
            ProfileAuth.Import(created, decodedJson);

        return (created.Id, $"已通过 snowmra:// 创建隔离环境「{created.Name}」。");
    }

    private string AllocateEnvironmentDirectory(string name)
    {
        var safe = Profile.FileNamePart(name.Trim());
        if (string.IsNullOrWhiteSpace(safe)) safe = "env";
        var baseDir = Path.Combine(DefaultEnvironmentDirectory, safe);
        if (!Directory.Exists(baseDir)) return baseDir;
        for (int i = 2; i < 1000; i++)
        {
            var candidate = $"{baseDir}-{i}";
            if (!Directory.Exists(candidate)) return candidate;
        }
        return $"{baseDir}-{Guid.NewGuid().ToString("N")[..6]}";
    }

    private static string? FirstQuery(Dictionary<string, string> query, params string[] keys)
    {
        foreach (var key in keys)
            if (query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        return null;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            var key = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part);
            var val = eq >= 0 ? Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' ')) : "";
            if (!string.IsNullOrEmpty(key)) result[key] = val;
        }
        return result;
    }

    private static string? DecodeJsonParam(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.StartsWith('{')) return trimmed;
        try
        {
            var padded = trimmed.Replace('-', '+').Replace('_', '/');
            padded += (padded.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private string RepairShortcut(Guid id)
    {
        profiles.SetShortcutEnabled(id, true);
        return "已修复桌面快捷方式。";
    }

    private string? LocateShortcut(Profile profile)
    {
        var path = shortcuts.Find(profile);
        if (path is null)
            throw new UserError("找不到该环境的桌面快捷方式，请先修复或开启快捷方式。");
        DesktopLocator.Locate(path, profile.Name, owner);
        return null;
    }

    private string SetKey(Profile profile, SetKeyRequest request)
    {
        ProfileConfig.SaveApiKey(profile, request.Key ?? "");
        return runtime.Status.Pids.ContainsKey(profile.Id)
            ? "API 密钥已保存。重启此环境的 Codex 后生效。"
            : "API 密钥已保存。";
    }

    private object Describe(Profile profile, string? shortcutError, string? autoExecutable, string? autoError)
    {
        ProfileConfig? config = null;
        string? error = profile.LoadError;
        string? keyState = null;
        var exists = Directory.Exists(profile.Root);
        if (exists && error is null)
        {
            try
            {
                config = ProfileConfig.Read(profile);
                if (config.Mode == "api-key") keyState = config.HasApiKey ? "saved" : "missing";
            }
            catch (UserError exception) { error = exception.Message; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error = "当前配置或凭据文件无法读取。";
            }
        }
        else if (!exists)
        {
            error = "找不到环境目录。";
        }

        var executable = autoExecutable;
        var clientError = autoError;
        if (profile.Settings?.CodexExecutable is { } configured)
        {
            try { executable = CodexDesktop.ValidateExecutable(configured); clientError = null; }
            catch (UserError e) { executable = null; clientError = e.Message; }
        }

        return new
        {
            profile.Id,
            profile.Name,
            profile.Root,
            profile.GroupId,
            customIcon = icons.HasCustom(profile),
            profile.ShortcutEnabled,
            shortcutError,
            client = new { executable, error = clientError },
            paths = new { home = profile.Home, desktop = profile.UserData, workspace = profile.Workspace },
            exists,
            config?.Model,
            config?.Mode,
            endpoint = config?.DisplayUrl,
            proxy = exists && error is null ? TryReadProxySafe(profile.DotEnvPath) : null,
            installationId = exists ? TryReadInstallationId(profile.Home) : null,
            oauthInterceptEnabled = profile.Settings?.OAuthInterceptEnabled ?? true,
            browserCommandTemplate = profile.Settings?.BrowserCommandTemplate,
            keyState,
            error
        };
    }

    private static string? TryReadInstallationId(string home)
    {
        var path = Path.Combine(home, "installation_id");
        if (!File.Exists(path)) return null;
        try
        {
            var raw = LocalFiles.ReadText(path).Trim();
            return Guid.TryParseExact(raw, "D", out var guid) ? guid.ToString("D") : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UserError)
        {
            return null;
        }
    }

    private static string? TryReadProxySafe(string dotEnvPath)
    {
        try
        {
            var value = DotEnv.ReadProxy(LocalFiles.ReadText(dotEnvPath));
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UserError)
        {
            return null;
        }
    }

    private string? ChooseFolder(string title, bool import, string? initial = null)
    {
        var start = initial ?? (import ? null : DefaultEnvironmentDirectory);
        if (start is not null)
        {
            try
            {
                start = Path.IsPathFullyQualified(start) ? Path.GetFullPath(start) : null;
                while (start is not null && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
            }
            catch (ArgumentException) { start = null; }
        }
        using var picker = new FolderBrowserDialog
        {
            Description = title,
            UseDescriptionForTitle = true,
            InitialDirectory = start ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ShowNewFolderButton = !import
        };
        return picker.ShowDialog(owner) == DialogResult.OK ? picker.SelectedPath : null;
    }

    private static object? OpenFolder(Profile profile, string? folder)
    {
        var path = folder switch
        {
            "root" => profile.Root,
            "home" => profile.Home,
            "desktop" => profile.UserData,
            "workspace" => profile.Workspace,
            _ => throw new UserError("找不到指定目录。")
        };
        if (!Directory.Exists(path))
            throw new UserError("这个目录尚不存在。首次启动后会创建环境目录。");
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        return null;
    }

    private static Preferences ReadPreferences(string path)
    {
        try
        {
            var saved = LocalFiles.ReadJson<Preferences>(path, JsonOptions) ?? new();
            return saved with { BackgroundTransparency = Math.Clamp(saved.BackgroundTransparency, 0, 100) };
        }
        catch (JsonException)
        {
            throw new UserError($"设置文件格式无效。请修正后重新打开。\n{path}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new UserError($"无法读取设置文件。请检查文件权限或占用情况后重新打开。\n{path}");
        }
    }

    private void SavePreferences(Preferences next)
    {
        if (next == Preferences) return;
        LocalFiles.WriteText(PreferencesPath, JsonSerializer.Serialize(next, JsonOptions));
        Preferences = next;
    }

    private static T Read<T>(JsonElement request) =>
        request.Deserialize<T>(JsonOptions) ?? throw new UserError("无法读取请求参数。");

    private static Guid ReadProfileId(JsonElement request)
    {
        if (request.TryGetProperty("id", out var value) && value.ValueKind == JsonValueKind.String
            && value.TryGetGuid(out var id) && id != Guid.Empty)
            return id;
        throw new UserError("请先选择需要管理的环境。");
    }

    private object SetAutoStart(AutoStartRequest request)
    {
        if (request.Enabled is { } enabled)
            AutoStart.SetEnabled(enabled);
        if (!Preferences.AutoStartPrompted && (request.Prompted == true || request.Enabled is not null))
            SavePreferences(Preferences with { AutoStartPrompted = true });
        return new { autoStartEnabled = AutoStart.IsEnabled(), preferences = Preferences };
    }

    private static object? ReadClipboardNewApiConn()
    {
        if (!Clipboard.ContainsText()) return null;
        var raw = Clipboard.GetText().Trim();
        if (!raw.StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("_type", out var t) || t.GetString() != "newapi_channel_conn") return null;
            var key = root.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString()?.Trim() : null;
            var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(url)) return null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
            return new { raw, key, url = uri.AbsoluteUri.TrimEnd('/'), host = uri.Host };
        }
        catch (JsonException) { return null; }
    }

    private static async Task<(byte[] Bytes, string? MediaType)?> TryFetchBytesAsync(Uri url, int maxBytes = 8 * 1024 * 1024)
    {
        foreach (var useProxy in new[] { true, false })
        {
            try
            {
                using var handler = new HttpClientHandler { UseProxy = useProxy };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 SnowMira");
                using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) continue;
                var len = resp.Content.Headers.ContentLength;
                if (len is > 0 && len.Value > maxBytes) continue;
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length == 0 || bytes.Length > maxBytes) continue;
                return (bytes, resp.Content.Headers.ContentType?.MediaType);
            }
            catch { }
        }
        return null;
    }

    private static async Task<object> FetchSiteTitleAsync(string? rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return new { title = "" };

        var page = await TryFetchBytesAsync(new Uri(uri, "/"), 2 * 1024 * 1024);
        if (page is not null)
        {
            var title = ExtractHtmlTitle(System.Text.Encoding.UTF8.GetString(page.Value.Bytes));
            if (!string.IsNullOrWhiteSpace(title)) return new { title };
        }
        return new { title = uri.Host };
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> _previews = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _previewOrder = new();

    public bool TryGetPreview(string token, out byte[] bytes, out string contentType)
    {
        if (_previews.TryGetValue(token, out var entry))
        {
            bytes = entry.Bytes;
            contentType = entry.ContentType;
            return true;
        }
        bytes = [];
        contentType = "";
        return false;
    }

    private string StorePreview(byte[] bytes, string contentType)
    {
        var token = Guid.NewGuid().ToString("N");
        _previews[token] = (bytes, contentType);
        _previewOrder.Enqueue(token);
        while (_previewOrder.Count > 12 && _previewOrder.TryDequeue(out var old))
            _previews.TryRemove(old, out _);
        return $"https://snowmira.local/__preview/{token}";
    }

    private async Task<object?> PickIconImageAsync()
    {
        using var picker = new OpenFileDialog
        {
            Title = "选择环境图标图片",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.ico;*.svg;*.tif;*.tiff;*.avif;*.heic)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.ico;*.svg;*.tif;*.tiff;*.avif;*.heic|所有文件 (*.*)|*.*",
            RestoreDirectory = true
        };
        if (picker.ShowDialog(owner) != DialogResult.OK) return null;
        var bytes = await File.ReadAllBytesAsync(picker.FileName);
        var (previewBytes, contentType, width, height, isIco) = await ProfileIcons.PreparePreviewAsync(bytes, Path.GetExtension(picker.FileName));
        return new { dataUrl = StorePreview(previewBytes, contentType), width, height, isIco };
    }

    private async Task<object> FetchSiteIconAsync(string? rawUrl)
    {
        if (!Uri.TryCreate(rawUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new UserError("请先输入有效的 http 或 https API 地址。");

        var siteUri = new Uri(uri, "/");
        var candidates = new List<Uri>();
        var page = await TryFetchBytesAsync(siteUri, 2 * 1024 * 1024);
        if (page is not null)
        {
            var html = System.Text.Encoding.UTF8.GetString(page.Value.Bytes);
            foreach (var href in ExtractIconHrefs(html))
            {
                if (Uri.TryCreate(siteUri, href, out var resolved) && resolved.Scheme is "http" or "https")
                    candidates.Add(resolved);
            }
        }
        candidates.Add(new Uri(siteUri, "/favicon.ico"));

        foreach (var candidate in candidates.Distinct())
        {
            var res = await TryFetchBytesAsync(candidate);
            if (res is null) continue;
            var (bytes, mediaType) = res.Value;
            if (mediaType is not null && mediaType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var (previewBytes, contentType, width, height, isIco) = await ProfileIcons.PreparePreviewAsync(bytes, Path.GetExtension(candidate.AbsolutePath));
                return new { dataUrl = StorePreview(previewBytes, contentType), width, height, isIco };
            }
            catch (UserError) { }
        }
        throw new UserError("未能从该网站获取到可用图标。");
    }

    private static IEnumerable<string> ExtractIconHrefs(string html)
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(
            html,
            @"<link\b[^>]*\brel\s*=\s*[""']([^""']*\bicon\b[^""']*)[""'][^>]*>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var ordered = matches
            .Select(m => (tag: m.Value, rel: m.Groups[1].Value))
            .OrderByDescending(x => x.rel.Contains("apple-touch-icon", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.tag.Contains(".png", StringComparison.OrdinalIgnoreCase));
        foreach (var (tag, _) in ordered)
        {
            var hrefMatch = System.Text.RegularExpressions.Regex.Match(
                tag,
                @"\bhref\s*=\s*[""']([^""']+)[""']",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (hrefMatch.Success)
                yield return WebUtility.HtmlDecode(hrefMatch.Groups[1].Value.Trim());
        }
    }

    private static string GuessImageMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".svg" => "image/svg+xml",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/png"
    };

    private static string? ExtractHtmlTitle(string html)
    {
        int start = html.IndexOf("<title", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        int gt = html.IndexOf('>', start);
        if (gt < 0) return null;
        int end = html.IndexOf("</title>", gt + 1, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return null;
        var text = WebUtility.HtmlDecode(html[(gt + 1)..end]).Trim();
        return text.Length > 60 ? text[..60] : text;
    }

    private async Task<string> DeleteProfilesAsync(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0) throw new UserError("请选择要删除的环境。");
        var catalog = profiles.Read();
        foreach (var id in ids.Distinct())
        {
            var p = catalog.Profiles.Find(x => x.Id == id);
            if (p is not null)
                await runtime.CloseAsync(p);
        }
        var deleted = await Task.Run(() => profiles.DeleteWithData(ids));
        return deleted.Count == 1
            ? $"已彻底删除「{deleted[0].Name}」及其数据。"
            : $"已彻底删除 {deleted.Count} 个环境及其数据。";
    }

    private (byte[] Bytes, bool IsIco) DecodeIconData(string raw)
    {
        const string previewPrefix = "https://snowmira.local/__preview/";
        if (raw.StartsWith(previewPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var token = raw[previewPrefix.Length..];
            if (TryGetPreview(token, out var bytes, out var contentType))
                return (bytes, contentType.Contains("icon", StringComparison.OrdinalIgnoreCase));
            throw new UserError("图标预览已过期，请重新选择图片。");
        }

        var isIco = raw.StartsWith("data:image/x-icon", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith("data:image/vnd.microsoft.icon", StringComparison.OrdinalIgnoreCase);
        var comma = raw.IndexOf(',');
        var base64 = comma >= 0 ? raw[(comma + 1)..] : raw;
        try
        {
            return (Convert.FromBase64String(base64), isIco);
        }
        catch (FormatException)
        {
            throw new UserError("无法解析图标数据，请重新选择图片。");
        }
    }

    private sealed record AppearanceRequest(bool? TransparentBackground, int? BackgroundTransparency);
    private sealed record EnabledRequest(bool? Enabled);
    private sealed record AutoStartRequest(bool? Enabled, bool? Prompted);
    private sealed record PathRequest(string? Path);
    private sealed record OrganizeRequest(DirectoryLayout? Layout);
    private sealed record CreateRequest(string? Name, string? Root, string? Mode, string? Model, string? Endpoint, Guid? GroupId, string? ApiKey, string? IconData = null);
    private sealed record DeleteProfilesRequest(Guid[]? Ids);
    private sealed record RenameRequest(Guid Id, string? Name);
    private sealed record OpenRequest(Guid Id, string? Folder);
    private sealed record EditEnvironmentRequest(Guid Id, string? Name, Guid? GroupId, string? Mode, string? Model, string? Endpoint, string? ApiKey);
    private sealed record SessionDetailRequest(Guid Id, string? SessionId, bool Archived);
    private sealed record TransferSessionsRequest(Guid Id, Guid TargetId, string[]? SessionIds, bool Move);
    private sealed record TransferToolRequest(Guid Id, Guid TargetId, string? Kind, string? ItemId, bool Move);
    private sealed record ToolContentRequest(Guid Id, string? Kind, string? ItemId, string? Value);
    private sealed record SaveFileRequest(Guid Id, string? Value);
    private sealed record FormatRequest(Guid Id, string? Format);
    private sealed record SetKeyRequest(Guid Id, string? Key);
}
