namespace SnowMira;

internal sealed record Profile(
    Guid Id,
    string Name,
    string Root,
    Guid? GroupId = null,
    bool ShortcutEnabled = true,
    EnvironmentSettings? Settings = null,
    string? LoadError = null)
{
    public string Home => Path.Combine(Root, "codex-home");
    public string UserData => Path.GetFullPath(Path.Combine(Root, "desktop-data"));
    public string Workspace => Path.Combine(Root, "workspace");
    public string ConfigPath => Path.Combine(Home, "config.toml");
    public string DotEnvPath => Path.Combine(Home, ".env");
    public void RequireRoot()
    {
        if (LoadError is not null) throw new UserError(LoadError);
        if (!Directory.Exists(Root)) throw new UserError("环境根目录不存在，请恢复目录后重试。");
    }
    public static string FileNamePart(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}

internal sealed record ProfileGroup(Guid Id, string Name);
internal sealed record ProfileCatalog(List<Profile> Profiles, List<ProfileGroup> Groups, int? UngroupedIndex = null, string? UngroupedName = null);

internal sealed record ProfilePosition(Guid Id, Guid? GroupId);
internal sealed record DirectoryLayout(List<ProfileGroup> Groups, List<ProfilePosition> Profiles, int? UngroupedIndex, string? UngroupedName = null);
