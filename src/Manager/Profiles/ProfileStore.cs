using System.Runtime.InteropServices;
using System.Text.Json;

namespace SnowMira;

internal sealed class ProfileStore(string directory, DesktopShortcuts shortcuts)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, RespectRequiredConstructorParameters = true
    };
    public string DefaultParent => Path.Combine(directory, "Environments");
    private string IndexPath => Path.Combine(directory, "profiles.json");
    private sealed record Entry(Guid Id, string Root, Guid? GroupId = null);
    private sealed record Index(List<Entry> Profiles, List<ProfileGroup> Groups, int? UngroupedIndex = null, string? UngroupedName = null);

    public ProfileCatalog Read()
    {
        var index = LocalFiles.ReadJson<Index>(IndexPath, JsonOptions);
        if (index is null) return new([], []);
        if (index.Profiles is null || index.Groups is null)
            throw new JsonException("The environment catalog requires profiles and groups.");
        var catalog = new ProfileCatalog([], index.Groups, index.UngroupedIndex, index.UngroupedName);
        foreach (var entry in index.Profiles)
            catalog.Profiles.Add(LoadEnvironment(new(entry.Id, Path.GetFileName(entry.Root), entry.Root, entry.GroupId)));
        return catalog;
    }

    internal static Profile LoadEnvironment(Profile profile)
    {
        profile = profile with { LoadError = null };
        try
        {
            profile.RequireRoot();
            var settings = EnvironmentSettings.Read(profile.Root)
                ?? throw new UserError("找不到环境的 snowmira.json，请重新导入环境。");
            if (settings.Id != profile.Id) throw new UserError("snowmira.json 的环境标识与索引不一致，请重新导入。");
            return settings.Apply(profile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or UserError)
        {
            return profile with { LoadError = error is UserError ? error.Message : "无法读取环境的 snowmira.json，请检查文件和权限。" };
        }
    }

    public Profile Find(Guid id) => Read().Profiles.Find(profile => profile.Id == id)
        ?? throw new UserError("找不到这套环境，请刷新列表。");

    public Profile Import(string root, bool createShortcut = true, bool labels = true, string? executable = null)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var catalog = Read();
        var profiles = catalog.Profiles;
        var previous = profiles.Find(profile => PathsEqual(profile.Root, root));
        if (previous is { LoadError: null })
            return previous;

        if (!Directory.Exists(Path.Combine(root, "codex-home")))
            throw new UserError("请选择包含 codex-home 的环境根目录。");
        CheckRoot(profiles.Where(profile => profile != previous).ToList(), root);
        var settings = EnvironmentSettings.Read(root) ?? new(previous?.Id ?? Guid.NewGuid(), Path.GetFileName(root), createShortcut, labels, executable);
        if (profiles.Any(profile => profile != previous && profile.Id == settings.Id))
            throw new UserError("已有相同标识的环境，请勿同时导入同一环境的副本。");
        var profile = settings.Apply(new Profile(settings.Id, settings.Name, root, previous?.GroupId));
        if (previous is not null) profiles.Remove(previous);
        return Add(catalog, profile);
    }

    public Profile Create(string name, string root, string mode, string? model, string? endpoint,
        Guid? groupId, string? apiKey = null, bool createShortcut = true, bool labels = true, string? executable = null,
        bool applySystemProxy = true, bool requireApiKey = true)
    {
        name = ValidateName(name);
        var config = ProfileConfig.SetConnection("", mode, model, endpoint);
        if (string.Equals(mode, "api-key", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                apiKey = LocalFiles.RequireText(apiKey, 8192, "请输入有效的 API 密钥。");
            else if (requireApiKey)
                throw new UserError("请输入有效的 API 密钥。");
        }

        root = NormalizeDirectory(root);
        if (Path.GetDirectoryName(root) is null)
            throw new UserError("请选择一个子目录作为环境目录。");
        var catalog = Read();
        if (groupId is not null && !catalog.Groups.Exists(group => group.Id == groupId))
            throw new UserError("找不到这个分组，请刷新列表。");
        CheckRoot(catalog.Profiles, root);
        var id = Guid.NewGuid();
        var profile = new Profile(id, name, root, groupId, ShortcutEnabled: createShortcut,
            Settings: new(id, name, createShortcut, labels, executable));
        var createdRoot = !Directory.Exists(root);
        if (!createdRoot && Directory.EnumerateFileSystemEntries(root).Any())
            throw new UserError("环境目录已有文件，请选择空目录或输入新的目录。");
        try
        {
            Directory.CreateDirectory(root);
            EnsureLayout(profile);
            File.WriteAllText(profile.ConfigPath, config);
            File.WriteAllText(Path.Combine(profile.Home, "installation_id"), Guid.NewGuid().ToString("D"));
            if (!string.IsNullOrWhiteSpace(apiKey))
                ProfileConfig.SaveApiKey(profile, apiKey);
            if (applySystemProxy && DotEnv.TryGetSystemProxy() is { } proxyAddress)
                File.WriteAllText(profile.DotEnvPath, DotEnv.SetProxy("", proxyAddress));
            return Add(catalog, profile);
        }
        catch
        {
            if (createdRoot && Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            else
            {
                File.Delete(profile.ConfigPath);
                File.Delete(profile.DotEnvPath);
                File.Delete(Path.Combine(root, "snowmira.json"));
                foreach (var path in new[] { profile.Home, profile.UserData, profile.Workspace })
                    if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
            throw;
        }
    }

    internal static string NormalizeDirectory(string value)
    {
        var path = value.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path))
            throw new UserError("请输入完整的本地目录或网络共享路径。");
        try
        {
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (File.Exists(path))
                throw new UserError("路径中包含已有文件，请选择目录。");
            return path;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new UserError("目录路径无效，请修改后重试。");
        }
    }

    public static void UpdateConnection(Profile profile, string mode, string? model, string? endpoint)
    {
        profile.RequireRoot();
        var original = LocalFiles.ReadText(profile.ConfigPath);
        var updated = ProfileConfig.SetConnection(original, mode, model, endpoint);
        LocalFiles.WriteText(profile.ConfigPath, updated);
    }

    public void UpdateEnvironment(Guid id, string name, Guid? groupId, string mode, string? model, string? endpoint, string? apiKey)
    {
        var catalog = Read();
        var index = catalog.Profiles.FindIndex(p => p.Id == id);
        if (index < 0) throw new UserError("找不到这套环境，请刷新列表。");
        var profile = catalog.Profiles[index];
        profile.RequireRoot();
        var nextName = ValidateName(name);
        if (groupId is not null && !catalog.Groups.Exists(g => g.Id == groupId))
            throw new UserError("找不到这个分组，请刷新列表。");

        string? updatedConfig = null;
        string? validatedKey = null;
        if (mode != "external")
        {
            updatedConfig = ProfileConfig.SetConnection(LocalFiles.ReadText(profile.ConfigPath), mode, model, endpoint);
            if (string.Equals(mode, "api-key", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(apiKey))
                validatedKey = LocalFiles.RequireText(apiKey, 8192, "请输入有效的 API 密钥。");
        }

        RenameProfile(profile, nextName);
        if (updatedConfig is not null)
        {
            LocalFiles.WriteText(profile.ConfigPath, updatedConfig);
            if (validatedKey is not null)
                ProfileConfig.SaveApiKey(profile, validatedKey);
        }

        if (profile.GroupId != groupId)
        {
            catalog.Profiles[index] = profile with { GroupId = groupId };
            Save(catalog);
        }
    }

    private void RenameProfile(Profile previous, string nextName)
    {
        var renamed = previous with { Name = nextName };
        if (renamed.Name == previous.Name) return;
        void Commit() => EnvironmentSettings.Update(previous, settings => settings with { Name = renamed.Name });
        if (previous.ShortcutEnabled)
            shortcuts.Remove(shortcuts.Find(previous), () => shortcuts.Create(renamed, Commit));
        else
        {
            shortcuts.Prepare(renamed);
            Commit();
        }
    }

    public void Unlink(Guid id)
    {
        var catalog = Read();
        var profile = catalog.Profiles.Find(profile => profile.Id == id)
            ?? throw new UserError("找不到这套环境，请刷新列表。");
        var path = shortcuts.Find(profile);
        catalog.Profiles.Remove(profile);
        shortcuts.Remove(path, () => Save(catalog));
    }

    public List<Profile> DeleteWithData(IReadOnlyList<Guid> ids)
    {
        var catalog = Read();
        var targets = new List<Profile>(ids.Count);
        foreach (var id in ids.Distinct())
        {
            var profile = catalog.Profiles.Find(p => p.Id == id);
            if (profile is not null) targets.Add(profile);
        }
        if (targets.Count == 0)
            throw new UserError("找不到选中的环境，请刷新列表。");

        foreach (var profile in targets)
        {
            catalog.Profiles.Remove(profile);
            var shortcut = shortcuts.Find(profile);
            if (shortcut is not null)
                try { File.Delete(shortcut); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Save(catalog);

        foreach (var profile in targets)
        {
            if (Directory.Exists(profile.Root))
                Directory.Delete(profile.Root, recursive: true);
        }
        return targets;
    }

    public bool SetShortcutEnabled(Guid id, bool enabled)
    {
        SetShortcutEnabled(Find(id), enabled);
        return enabled;
    }

    private void SetShortcutEnabled(Profile profile, bool enabled)
    {
        void Commit() => EnvironmentSettings.Update(profile, settings => settings with { ShortcutEnabled = enabled });
        if (enabled)
            shortcuts.Ensure(profile, Commit);
        else
            shortcuts.Remove(shortcuts.Find(profile), Commit);
    }

    public void SetAllShortcutsEnabled(bool enabled)
    {
        var failures = new List<string>();
        foreach (var profile in Read().Profiles)
        {
            try { SetShortcutEnabled(profile, enabled); }
            catch (Exception error) when (IsShortcutError(error))
            {
                failures.Add(profile.Name);
            }
        }
        if (failures.Count > 0)
            throw new UserError($"以下环境的桌面快捷方式未能{(enabled ? "开启" : "关闭")}：{string.Join("、", failures)}。请检查桌面目录权限、文件占用或只读属性后重试。");
    }

    // Reconcile on startup/refresh without rewriting healthy links or enabling opted-out profiles.
    public Dictionary<Guid, string> RestoreMissingShortcuts(ProfileCatalog catalog)
    {
        var errors = new Dictionary<Guid, string>();
        foreach (var current in catalog.Profiles)
        {
            if (current.LoadError is not null) continue;
            try
            {
                if (current.ShortcutEnabled && shortcuts.NeedsUpdate(current))
                    SetShortcutEnabled(current, true);
                else shortcuts.Prepare(current);
            }
            catch (Exception error) when (IsShortcutError(error))
            {
                errors[current.Id] = "无法恢复桌面快捷方式，请检查桌面目录权限、文件占用或只读属性后点击修复。";
            }
        }
        return errors;
    }

    private static bool IsShortcutError(Exception error) =>
        error is IOException or UnauthorizedAccessException or COMException or UserError;

    public void ApplyDirectoryChange(DirectoryLayout next)
    {
        var catalog = Read();
        var groups = new List<ProfileGroup>();
        var groupIds = new HashSet<Guid>();
        foreach (var group in next.Groups)
        {
            if (group.Id == Guid.Empty || !groupIds.Add(group.Id))
                throw new UserError("分组标识重复或无效。");
            groups.Add(group with { Name = ValidateGroupName(groups, group.Name) });
        }

        var existing = catalog.Profiles.ToDictionary(p => p.Id);
        var profiles = new List<Profile>();
        foreach (var position in next.Profiles)
        {
            if (!existing.Remove(position.Id, out var profile) ||
                position.GroupId is { } id && !groupIds.Contains(id))
                throw new UserError("目录包含无效的环境或分组。");
            profiles.Add(profile with { GroupId = position.GroupId });
        }
        if (existing.Count != 0)
            throw new UserError("目录缺少环境，请刷新后重试。");
        var ungroupedName = string.IsNullOrWhiteSpace(next.UngroupedName) || next.UngroupedName.Trim() == "未分组"
            ? null
            : ValidateGroupName(groups, next.UngroupedName);
        Save(new(profiles, groups, next.UngroupedIndex, ungroupedName));
    }

    public static void EnsureLayout(Profile profile)
    {
        Directory.CreateDirectory(profile.Home);
        Directory.CreateDirectory(profile.UserData);
        Directory.CreateDirectory(profile.Workspace);
    }

    private static bool PathsEqual(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);

    public void UpdateLaunchSettings(Func<EnvironmentSettings, EnvironmentSettings> update)
    {
        foreach (var profile in Read().Profiles)
            EnvironmentSettings.Update(profile, update);
    }

    private void Save(ProfileCatalog catalog) => LocalFiles.WriteText(IndexPath, JsonSerializer.Serialize(new
    {
        profiles = catalog.Profiles.Select(profile => new { profile.Id, profile.Root, profile.GroupId }),
        catalog.Groups, catalog.UngroupedIndex, catalog.UngroupedName
    }, JsonOptions));

    private Profile Add(ProfileCatalog catalog, Profile profile)
    {
        profile.Settings!.Save(profile.Root);
        void Commit()
        {
            catalog.Profiles.Add(profile);
            Save(catalog);
        }
        if (profile.ShortcutEnabled) shortcuts.Create(profile, Commit);
        else
        {
            shortcuts.Prepare(profile);
            Commit();
        }
        return profile;
    }

    private static string ValidateGroupName(List<ProfileGroup> groups, string name)
    {
        name = LocalFiles.RequireText(name, 40, "请输入 1 至 40 个字符作为分组名称。");
        if (name == "未分组" || groups.Any(group => group.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new UserError("这个分组名称已被使用。");
        return name;
    }

    private static void CheckRoot(List<Profile> profiles, string root)
    {
        if (profiles.Any(profile => InFolder(root, profile.Root) || InFolder(profile.Root, root)))
            throw new UserError("这套环境的根目录与列表中的环境重叠，请选择独立目录。");
    }

    private static bool InFolder(string path, string root) => PathsEqual(path, root)
        || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static string ValidateName(string name) =>
        LocalFiles.RequireText(name, 60, "请输入 1 至 60 个字符作为环境名称。");

}
