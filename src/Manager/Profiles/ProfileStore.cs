using System.Text.Json;

namespace SnowMira;

internal sealed class ProfileStore(string directory, DesktopShortcuts shortcuts)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, IgnoreReadOnlyProperties = true, RespectRequiredConstructorParameters = true
    };
    public string DefaultParent => Path.Combine(directory, "Environments");
    private string IndexPath => Path.Combine(directory, "profiles.json");

    public ProfileCatalog Read()
    {
        var catalog = LocalFiles.ReadJson<ProfileCatalog>(IndexPath, JsonOptions);
        if (catalog is null) return new([], []);
        if (catalog.Profiles is null || catalog.Groups is null)
            throw new JsonException("The environment catalog requires profiles and groups.");
        return catalog;
    }

    public Profile Find(Guid id) => Read().Profiles.Find(profile => profile.Id == id)
        ?? throw new UserError("找不到这套环境，请刷新列表。");

    public Profile Import(string root, bool createShortcut = true)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var catalog = Read();
        var profiles = catalog.Profiles;
        var previous = profiles.Find(profile => PathsEqual(profile.Root, root));
        if (previous is not null)
            return previous;

        if (!Directory.Exists(Path.Combine(root, "codex-home")))
            throw new UserError("请选择包含 codex-home 的环境根目录。");
        CheckRoot(profiles, root);
        var profile = new Profile(Guid.NewGuid(), Path.GetFileName(root), root, ShortcutEnabled: createShortcut);
        if (!createShortcut)
        {
            profiles.Add(profile);
            Save(catalog);
            return profile;
        }
        return shortcuts.Create(profile, linked =>
        {
            profiles.Add(linked);
            Save(catalog);
        });
    }

    public Profile Create(string name, string root, string mode, string? model, string? endpoint,
        Guid? groupId, string? apiKey = null, bool createShortcut = true)
    {
        name = ValidateName(name);
        var config = ProfileConfig.SetConnection("", mode, model, endpoint);
        if (string.Equals(mode, "api-key", StringComparison.OrdinalIgnoreCase))
            apiKey = LocalFiles.RequireText(apiKey ?? "", 8192, "请输入有效的 API 密钥。");

        root = NormalizeDirectory(root);
        if (Path.GetDirectoryName(root) is null)
            throw new UserError("请选择一个子目录作为环境目录。");
        var catalog = Read();
        if (groupId is not null && !catalog.Groups.Exists(group => group.Id == groupId))
            throw new UserError("找不到这个分组，请刷新列表。");
        CheckRoot(catalog.Profiles, root);
        var profile = new Profile(Guid.NewGuid(), name, root, groupId, ShortcutEnabled: createShortcut);
        var createdRoot = !Directory.Exists(root);
        if (!createdRoot && Directory.EnumerateFileSystemEntries(root).Any())
            throw new UserError("环境目录已有文件，请选择空目录或输入新的目录。");
        try
        {
            Directory.CreateDirectory(root);
            EnsureLayout(profile);
            File.WriteAllText(profile.ConfigPath, config);
            if (!string.IsNullOrWhiteSpace(apiKey))
                ProfileKeys.Save(profile, ProfileConfig.Parse(config), apiKey);
            if (!createShortcut)
            {
                catalog.Profiles.Add(profile);
                Save(catalog);
                return profile;
            }
            return shortcuts.Create(profile, linked =>
            {
                catalog.Profiles.Add(linked);
                Save(catalog);
            });
        }
        catch
        {
            if (createdRoot && Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            else
            {
                File.Delete(profile.ConfigPath);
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

    public void Rename(Guid id, string name)
    {
        var catalog = Read();
        var index = FindProfileIndex(catalog.Profiles, id);
        var previous = catalog.Profiles[index];
        var renamed = previous with { Name = ValidateName(name) };
        if (renamed == previous) return;
        void Commit(Profile updated)
        {
            catalog.Profiles[index] = updated;
            Save(catalog);
        }
        if (shortcuts.Find(previous) is { } path)
            shortcuts.Remove(path, () => shortcuts.Create(renamed, Commit));
        else Commit(renamed);
    }

    public void Unlink(Guid id)
    {
        var catalog = Read();
        var index = FindProfileIndex(catalog.Profiles, id);
        var path = shortcuts.Find(catalog.Profiles[index]);
        catalog.Profiles.RemoveAt(index);
        shortcuts.Remove(path, () => Save(catalog));
    }

    public bool SetShortcutEnabled(Guid id, bool enabled)
    {
        var catalog = Read();
        var index = FindProfileIndex(catalog.Profiles, id);
        var previous = catalog.Profiles[index];
        var next = previous with { ShortcutEnabled = enabled };
        void Commit(Profile updated)
        {
            catalog.Profiles[index] = updated;
            Save(catalog);
        }
        if (enabled)
            shortcuts.Ensure(next, Commit);
        else
            shortcuts.Remove(shortcuts.Find(previous), () => Commit(next with { ShortcutFile = null }));
        return enabled;
    }

    public void RepairShortcut(Guid id)
    {
        var catalog = Read();
        var index = FindProfileIndex(catalog.Profiles, id);
        var next = catalog.Profiles[index] with { ShortcutEnabled = true };
        shortcuts.Ensure(next, updated =>
        {
            catalog.Profiles[index] = updated;
            Save(catalog);
        });
    }

    public void DisableAllShortcuts()
    {
        var catalog = Read();
        var changed = false;
        for (int i = 0; i < catalog.Profiles.Count; i++)
        {
            var current = catalog.Profiles[i];
            var path = shortcuts.Find(current);
            if (path is null && current.ShortcutEnabled == false && current.ShortcutFile is null)
                continue;
            var index = i;
            shortcuts.Remove(path, () =>
            {
                catalog.Profiles[index] = current with { ShortcutEnabled = false, ShortcutFile = null };
                Save(catalog);
            });
            changed = true;
        }
        if (changed) Save(catalog);
    }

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
        Save(new(profiles, groups, next.UngroupedIndex));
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

    private void Save(ProfileCatalog catalog) => LocalFiles.WriteText(IndexPath, JsonSerializer.Serialize(catalog, JsonOptions));

    private static int FindProfileIndex(List<Profile> profiles, Guid id)
    {
        var index = profiles.FindIndex(profile => profile.Id == id);
        return index >= 0 ? index : throw new UserError("找不到这套环境，请刷新列表。");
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
