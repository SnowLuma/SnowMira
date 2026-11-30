using System.Text.Json;
using System.Text.Json.Nodes;

namespace SnowMira;

internal static class ProfileAuth
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static string Export(Profile profile, string format)
    {
        profile.RequireRoot();
        var config = ProfileConfig.Read(profile);
        var authPath = Path.Combine(profile.Home, "auth.json");
        var authNode = File.Exists(authPath) ? JsonNode.Parse(LocalFiles.ReadText(authPath)) as JsonObject : null;
        var tokens = authNode?["tokens"] as JsonObject;
        var apiKey = ProfileConfig.ReadApiKey(profile) ?? authNode?["OPENAI_API_KEY"]?.GetValue<string?>();

        return format.ToLowerInvariant() switch
        {
            "official" => ExportOfficial(authNode, config, apiKey),
            "cpa" => ExportCpa(tokens, authNode),
            "sub2api" => ExportSub2Api(profile, config, tokens, apiKey),
            _ => throw new UserError("不支持的导出格式。")
        };
    }

    public static void Import(Profile profile, string rawJson)
    {
        profile.RequireRoot();
        if (string.IsNullOrWhiteSpace(rawJson))
            throw new UserError("请粘贴 JSON 配置内容。");

        JsonObject root;
        try { root = JsonNode.Parse(rawJson) as JsonObject ?? throw new UserError("JSON 根节点必须是对象。"); }
        catch (JsonException) { throw new UserError("JSON 格式无效，请检查后重试。"); }

        // 1. Detect OAuth tokens (Official: tokens.*, Sub2Api: credentials.*, CPA: flat access_token/refresh_token)
        var tokenObj = root["tokens"] as JsonObject ?? root["credentials"] as JsonObject;
        var accessToken = GetStr(tokenObj, "access_token") ?? GetStr(root, "access_token");
        var refreshToken = GetStr(tokenObj, "refresh_token") ?? GetStr(root, "refresh_token");
        var idToken = GetStr(tokenObj, "id_token") ?? GetStr(root, "id_token");
        var accountId = GetStr(tokenObj, "account_id") ?? GetStr(root, "account_id");

        if (!string.IsNullOrWhiteSpace(accessToken) || !string.IsNullOrWhiteSpace(refreshToken))
        {
            var official = new JsonObject
            {
                ["auth_mode"] = "chatgpt",
                ["OPENAI_API_KEY"] = null,
                ["tokens"] = new JsonObject
                {
                    ["id_token"] = idToken ?? "",
                    ["access_token"] = accessToken ?? "",
                    ["refresh_token"] = refreshToken ?? "",
                    ["account_id"] = accountId ?? ""
                },
                ["last_refresh"] = GetStr(root, "last_refresh") ?? DateTimeOffset.UtcNow.ToString("O")
            };
            LocalFiles.WriteText(Path.Combine(profile.Home, "auth.json"), official.ToJsonString(PrettyJson));
            var model = GetStr(root, "model");
            ProfileStore.UpdateConnection(profile, "oauth", model, null);
            return;
        }

        // 2. Detect API Key / Relay configuration
        var apiKey = GetStr(root, "OPENAI_API_KEY") ?? GetStr(root, "api_key") ?? GetStr(root, "apiKey") ?? GetStr(root, "key");
        var endpoint = GetStr(root, "base_url") ?? GetStr(root, "baseUrl") ?? GetStr(root, "endpoint");
        var modelName = GetStr(root, "model");
        if (!string.IsNullOrWhiteSpace(apiKey) || !string.IsNullOrWhiteSpace(endpoint))
        {
            ProfileStore.UpdateConnection(profile, "api-key", modelName, endpoint);
            if (!string.IsNullOrWhiteSpace(apiKey))
                ProfileConfig.SaveApiKey(profile, apiKey);
            return;
        }

        throw new UserError("无法识别的凭证 JSON，请确认包含 OAuth 令牌或 API 密钥。");
    }

    public static string BuildProtocolUri(Profile profile)
    {
        profile.RequireRoot();
        var config = ProfileConfig.Read(profile);
        var query = new List<string> { $"name={Uri.EscapeDataString(profile.Name)}" };

        if (config.Mode == "oauth")
        {
            query.Add("mode=oauth");
            var authPath = Path.Combine(profile.Home, "auth.json");
            if (File.Exists(authPath))
            {
                var json = LocalFiles.ReadText(authPath);
                var b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                query.Add($"json={b64}");
            }
        }
        else
        {
            query.Add("mode=api-key");
            if (config.DisplayUrl is { } url) query.Add($"endpoint={Uri.EscapeDataString(url)}");
            if (config.Model is { } model) query.Add($"model={Uri.EscapeDataString(model)}");
            if (ProfileConfig.ReadApiKey(profile) is { } key) query.Add($"apiKey={Uri.EscapeDataString(key)}");
        }

        return $"snowmra://create?{string.Join("&", query)}";
    }

    private static string ExportOfficial(JsonObject? authNode, ProfileConfig config, string? apiKey)
    {
        if (authNode is not null && authNode["tokens"] is JsonObject)
            return authNode.ToJsonString(PrettyJson);
        if (config.Mode == "api-key" && !string.IsNullOrWhiteSpace(apiKey))
        {
            return new JsonObject
            {
                ["auth_mode"] = "apikey",
                ["OPENAI_API_KEY"] = apiKey
            }.ToJsonString(PrettyJson);
        }
        throw new UserError("当前环境未包含可导出的官方凭证（auth.json 或 API 密钥）。");
    }

    private static string ExportCpa(JsonObject? tokens, JsonObject? authNode)
    {
        if (tokens is null)
            throw new UserError("CPA 格式仅支持已登录的 OAuth 环境（缺少 auth.json tokens）。");
        return new JsonObject
        {
            ["type"] = "codex",
            ["account_id"] = GetStr(tokens, "account_id") ?? "",
            ["access_token"] = GetStr(tokens, "access_token") ?? "",
            ["refresh_token"] = GetStr(tokens, "refresh_token") ?? "",
            ["id_token"] = GetStr(tokens, "id_token") ?? "",
            ["last_refresh"] = GetStr(authNode, "last_refresh") ?? DateTimeOffset.UtcNow.ToString("O")
        }.ToJsonString(PrettyJson);
    }

    private static string ExportSub2Api(Profile profile, ProfileConfig config, JsonObject? tokens, string? apiKey)
    {
        if (tokens is not null)
        {
            return new JsonObject
            {
                ["name"] = profile.Name,
                ["type"] = "codex",
                ["credentials"] = new JsonObject
                {
                    ["account_id"] = GetStr(tokens, "account_id") ?? "",
                    ["access_token"] = GetStr(tokens, "access_token") ?? "",
                    ["refresh_token"] = GetStr(tokens, "refresh_token") ?? "",
                    ["id_token"] = GetStr(tokens, "id_token") ?? ""
                }
            }.ToJsonString(PrettyJson);
        }
        if (config.Mode == "api-key" && !string.IsNullOrWhiteSpace(apiKey))
        {
            return new JsonObject
            {
                ["name"] = profile.Name,
                ["mode"] = "api-key",
                ["base_url"] = config.DisplayUrl ?? ProfileConfig.OfficialApiUrl,
                ["api_key"] = apiKey,
                ["model"] = config.Model
            }.ToJsonString(PrettyJson);
        }
        throw new UserError("当前环境未包含可导出的 Sub2Api 凭证。");
    }

    private static string? GetStr(JsonObject? obj, string key) =>
        obj?[key] is JsonValue val && val.TryGetValue<string>(out var str) ? str : null;
}
