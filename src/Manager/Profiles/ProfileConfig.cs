using Tomlyn;
using Tomlyn.Model;

namespace SnowMira;

internal sealed record ProfileConfig(string? Model, string? BaseUrl, string Mode, bool HasApiKey)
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
        var token = GetString(current, "experimental_bearer_token");
        var mode = token is not null ? "api-key"
            : provider == "openai" && GetString(config, "chatgpt_base_url") is null && apiUrl is null ? "oauth"
            : "external";
        return new ProfileConfig(GetString(config, "model"), apiUrl, mode, !string.IsNullOrWhiteSpace(token));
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
            ConfigureApiKey(config, ValidateEndpoint(endpoint));
        }
        else
        {
            throw new UserError("请选择 API Key 接入或官方 OAuth。");
        }

        return Toml.FromModel(config);
    }

    private static void ConfigureApiKey(TomlTable config, string endpoint)
    {
        var providers = GetTable(config, "model_providers") ?? new TomlTable();
        var current = GetString(config, "model_provider");
        var provider = current is null or "openai" ? "snowmira" : current;
        var selected = GetTable(providers, provider) ?? new TomlTable
        {
            ["name"] = endpoint == OfficialApiUrl ? "OpenAI API" : "Custom Responses API",
            ["wire_api"] = "responses",
            ["supports_websockets"] = false
        };
        selected.Remove("env_key");
        selected["requires_openai_auth"] = false;
        if (!selected.ContainsKey("experimental_bearer_token") || !UrlEquals(GetString(selected, "base_url"), endpoint))
            selected["experimental_bearer_token"] = "";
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

    public static string? ReadApiKey(Profile profile)
    {
        var config = ParseTable(LocalFiles.ReadText(profile.ConfigPath));
        var provider = GetString(config, "model_provider") ?? "openai";
        var token = GetString(GetTable(GetTable(config, "model_providers"), provider), "experimental_bearer_token");
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    public static void SaveApiKey(Profile profile, string key)
    {
        profile.RequireRoot();
        key = LocalFiles.RequireText(key, 8192, "请输入有效的 API 密钥。");
        var config = ParseTable(LocalFiles.ReadText(profile.ConfigPath));
        var provider = GetString(config, "model_provider") ?? "openai";
        var selected = GetTable(GetTable(config, "model_providers"), provider)
            ?? throw new UserError("请先配置 API 接入方式。");
        selected.Remove("env_key");
        selected["experimental_bearer_token"] = key;
        selected["requires_openai_auth"] = false;
        LocalFiles.WriteText(profile.ConfigPath, Toml.FromModel(config));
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

    private static object? Get(TomlTable? table, string key) => table?.TryGetValue(key, out var value) == true ? value : null;
    private static TomlTable? GetTable(TomlTable? table, string key) => Get(table, key) as TomlTable;
    private static string? GetString(TomlTable? table, string key) => Get(table, key) as string;
}
