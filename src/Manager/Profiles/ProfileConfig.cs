using Tomlyn;
using Tomlyn.Model;

namespace SnowMira;

internal sealed record ProfileConfig(string? Model, string Provider, string? BaseUrl, string? EnvKey, string Mode)
{
    public const string OfficialApiUrl = "https://api.openai.com/v1";

    public string? DisplayUrl => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http" ? uri.AbsoluteUri : null;

    public static ProfileConfig Read(Profile profile) => Parse(LocalFiles.ReadText(profile.ConfigPath));

    public static ProfileConfig Parse(string text) => Describe(ParseTable(text));

    private static ProfileConfig Describe(TomlTable config)
    {
        var provider = GetString(config, "model_provider") ?? "openai";
        var providers = GetTable(config, "model_providers");
        var current = GetTable(providers, provider);
        var apiUrl = GetString(current, "base_url") ?? (provider == "openai" ? GetString(config, "openai_base_url") : null);
        var envKey = ProviderKey(current);
        var mode = envKey is not null || GetString(config, "forced_login_method") == "api" ? "api-key"
            : provider == "openai" && GetString(config, "chatgpt_base_url") is null && apiUrl is null ? "oauth"
            : "external";
        return new ProfileConfig(GetString(config, "model"), provider, apiUrl, envKey, mode);
    }

    public static string SetConnection(string original, string mode, string? model, string? endpoint)
    {
        var trimmedModel = model?.Trim();
        if (!string.IsNullOrEmpty(trimmedModel))
            trimmedModel = LocalFiles.RequireText(trimmedModel, 160, "请输入有效的模型 ID。");

        var config = ParseTable(original);
        if (!string.IsNullOrEmpty(trimmedModel))
            config["model"] = trimmedModel;
        else
            config.Remove("model");
        config["cli_auth_credentials_store"] = "file";

        if (mode == "oauth")
        {
            config["model_provider"] = "openai";
            config["forced_login_method"] = "chatgpt";
            config.Remove("openai_base_url");
            config.Remove("chatgpt_base_url");
        }
        else if (mode == "api-key")
        {
            ConfigureApiKey(config, Describe(config), ValidateEndpoint(endpoint));
        }
        else
        {
            throw new UserError("请选择 API Key 接入或官方 OAuth。");
        }

        return Toml.FromModel(config);
    }

    private static void ConfigureApiKey(TomlTable config, ProfileConfig previous, string endpoint)
    {
        var providers = GetTable(config, "model_providers") ?? new TomlTable();
        var provider = previous.EnvKey is null ? "environment_manager" : previous.Provider;
        var selected = GetTable(providers, provider) ?? new TomlTable
        {
            ["name"] = endpoint == OfficialApiUrl ? "OpenAI API" : "Custom Responses API",
            ["env_key"] = "CODEX_PROVIDER_API_KEY",
            ["wire_api"] = "responses",
            ["requires_openai_auth"] = false,
            ["supports_websockets"] = false
        };
        if (!UrlEquals(GetString(selected, "base_url"), endpoint))
            selected["base_url"] = endpoint;
        providers[provider] = selected;
        config["model_providers"] = providers;
        config["model_provider"] = provider;
        config.Remove("forced_login_method");
        config.Remove("chatgpt_base_url");
        config.Remove("openai_base_url");
    }

    private static TomlTable ParseTable(string text)
    {
        try { return Toml.ToModel(text); }
        catch (TomlException)
        {
            throw new UserError("config.toml 的 TOML 语法有误，请检查表名、键名和引号。");
        }
    }

    private static string ValidateEndpoint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return OfficialApiUrl;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new UserError("请输入有效的 HTTP 或 HTTPS API 地址。");
        return uri.AbsoluteUri.TrimEnd('/');
    }

    private static bool UrlEquals(string? stored, string endpoint) =>
        Uri.TryCreate(stored, UriKind.Absolute, out var uri) && uri.AbsoluteUri.TrimEnd('/') == endpoint;

    private static string? ProviderKey(TomlTable? table) =>
        Get(table, "requires_openai_auth") is true ? null : GetString(table, "env_key");

    private static object? Get(TomlTable? table, string key) => table?.TryGetValue(key, out var value) == true ? value : null;
    private static TomlTable? GetTable(TomlTable? table, string key) => Get(table, key) as TomlTable;
    private static string? GetString(TomlTable? table, string key) => Get(table, key) as string;
}
