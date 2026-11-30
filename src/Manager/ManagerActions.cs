using System.Diagnostics;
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
                return new { created.Id, shortcutEnabled = created.ShortcutEnabled };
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
            "edit-connection" => EditConnection(profile, Read<EditConnectionRequest>(request)),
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
            "repair-shortcut" => RepairShortcut(id),
            "locate-shortcut" => LocateShortcut(profile),
            "start" => await runtime.StartAsync(profile),
            "close" => await runtime.CloseAsync(profile),
            _ => throw new UserError("当前操作不可用。")
        };
    }

    private async Task<object> StateAsync()
    {
        var (registered, groups, ungroupedIndex, descriptions, executable, clientError) = await Task.Run(() =>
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
            return (list, catalog.Groups, catalog.UngroupedIndex,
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

    private static string EditConnection(Profile profile, EditConnectionRequest request)
    {
        ProfileStore.UpdateConnection(profile, request.Mode ?? "", request.Model, request.Endpoint);
        return "已保存接入方式和模型。";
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
            oauthInterceptEnabled = profile.Settings?.OAuthInterceptEnabled ?? true,
            browserCommandTemplate = profile.Settings?.BrowserCommandTemplate,
            keyState,
            error
        };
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

    private sealed record AppearanceRequest(bool? TransparentBackground, int? BackgroundTransparency);
    private sealed record EnabledRequest(bool? Enabled);
    private sealed record AutoStartRequest(bool? Enabled, bool? Prompted);
    private sealed record PathRequest(string? Path);
    private sealed record OrganizeRequest(DirectoryLayout? Layout);
    private sealed record CreateRequest(string? Name, string? Root, string? Mode, string? Model, string? Endpoint, Guid? GroupId, string? ApiKey);
    private sealed record RenameRequest(Guid Id, string? Name);
    private sealed record OpenRequest(Guid Id, string? Folder);
    private sealed record EditConnectionRequest(Guid Id, string? Mode, string? Model, string? Endpoint);
    private sealed record EditEnvironmentRequest(Guid Id, string? Name, Guid? GroupId, string? Mode, string? Model, string? Endpoint, string? ApiKey);
    private sealed record SessionDetailRequest(Guid Id, string? SessionId, bool Archived);
    private sealed record SaveFileRequest(Guid Id, string? Value);
    private sealed record SetKeyRequest(Guid Id, string? Key);
}
