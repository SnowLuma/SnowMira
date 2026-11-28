using System.Text.Json;

namespace SnowMira;

internal static class ProfileKeys
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record SavedKey(string Provider, string Variable, string? Endpoint, string Key);

    public static string Status(Profile profile, ProfileConfig config)
    {
        if (ReadSavedKey(profile, config) is not null) return "saved";
        return config.EnvKey is { } key && HasDotEnvKey(profile, key) ? "dotenv" : "missing";
    }

    private static bool HasDotEnvKey(Profile profile, string variable) =>
        !variable.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) && DotEnv.HasValue(LocalFiles.ReadText(profile.DotEnvPath), variable);

    public static void Save(Profile profile, ProfileConfig config, string key)
    {
        if (string.IsNullOrWhiteSpace(config.EnvKey))
            throw new UserError("请在 config.toml 中为当前供应商设置 API 密钥变量，例如 CUSTOM_API_KEY。");

        key = LocalFiles.RequireText(key, 8192, "请输入有效的 API 密钥。");

        var saved = new SavedKey(config.Provider, config.EnvKey, config.BaseUrl, key);
        LocalFiles.WriteText(KeyPath(profile), JsonSerializer.Serialize(saved, JsonOptions));
    }

    public static string? Read(Profile profile, ProfileConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.EnvKey))
            return null;
        if (ReadSavedKey(profile, config) is not { } saved)
        {
            if (HasDotEnvKey(profile, config.EnvKey)) return null;
            throw new UserError("请先为当前供应商设置 API 密钥。");
        }

        return saved.Key;
    }

    private static string KeyPath(Profile profile) => Path.Combine(profile.Home, "provider-key.json");

    private static SavedKey? ReadSavedKey(Profile profile, ProfileConfig config)
    {
        try
        {
            var saved = LocalFiles.ReadJson<SavedKey>(KeyPath(profile), JsonOptions);
            return saved is not null && saved.Provider == config.Provider && saved.Variable == config.EnvKey && saved.Endpoint == config.BaseUrl
                ? saved : null;
        }
        catch (JsonException) { throw new UserError("当前环境的密钥文件格式无效，请重新设置 API 密钥。"); }
    }
}
