using System.Text.Json;

namespace SnowMira;

internal sealed record EnvironmentSettings(
    Guid Id, string Name, bool ShortcutEnabled = true, bool WindowLabelsEnabled = true,
    string? CodexExecutable = null, string? Icon = null,
    bool OAuthInterceptEnabled = true, string? BrowserCommandTemplate = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static EnvironmentSettings? Read(string root)
    {
        var value = LocalFiles.ReadJson<EnvironmentSettings>(Path.Combine(root, "snowmira.json"), JsonOptions);
        if (value is not null && (value.Id == Guid.Empty || string.IsNullOrWhiteSpace(value.Name)))
            throw new UserError("snowmira.json 缺少有效的环境标识或名称。");
        if (value?.Icon is { } icon)
        {
            try { _ = Path.GetFullPath(icon, root); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            { throw new UserError("snowmira.json 中的图标路径无效。"); }
        }
        return value;
    }

    public void Save(string root)
    {
        if (!Directory.Exists(root)) throw new UserError("环境根目录不存在。");
        LocalFiles.WriteText(Path.Combine(root, "snowmira.json"), JsonSerializer.Serialize(this, JsonOptions));
    }

    public static void Update(Profile profile, Func<EnvironmentSettings, EnvironmentSettings> update)
    {
        profile.RequireRoot();
        var current = Read(profile.Root) ?? throw new UserError("找不到环境的 snowmira.json，请恢复文件或从列表移除后重新导入。");
        if (current.Id != profile.Id) throw new UserError("环境标识已改变，请从列表移除后重新导入。");
        var next = update(current);
        if (next != current) next.Save(profile.Root);
    }

    public Profile Apply(Profile profile) => profile with { Name = Name, ShortcutEnabled = ShortcutEnabled, Settings = this };
}
