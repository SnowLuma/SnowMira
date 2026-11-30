using System.Text.Json;

namespace SnowMira;

internal static class ProfileInspector
{
    public static object ReadStorage(Profile profile)
    {
        profile.RequireRoot();
        var homeBytes = MeasureDirectory(profile.Home);
        var desktopBytes = MeasureDirectory(profile.UserData);
        var workspaceBytes = MeasureDirectory(profile.Workspace);
        var totalBytes = MeasureDirectory(profile.Root);

        var sessionsBytes = MeasureDirectory(Path.Combine(profile.Home, "sessions"));
        var archivedBytes = MeasureDirectory(Path.Combine(profile.Home, "archived_sessions"));
        var cacheBytes = MeasureDirectory(Path.Combine(profile.Home, "cache"));
        var logsBytes = MeasureDirectory(Path.Combine(profile.Home, "log")) + MeasurePattern(profile.Home, "logs_*.sqlite*");
        var historyBytes = MeasurePattern(profile.Home, "thread_history_*.sqlite*");

        return new
        {
            totalBytes,
            homeBytes,
            desktopBytes,
            workspaceBytes,
            breakdown = new[]
            {
                new { id = "sessions", label = "活跃会话", bytes = sessionsBytes },
                new { id = "archived", label = "归档会话", bytes = archivedBytes },
                new { id = "history", label = "会话历史", bytes = historyBytes },
                new { id = "logs", label = "运行日志", bytes = logsBytes },
                new { id = "cache", label = "本地缓存", bytes = cacheBytes }
            }
        };
    }

    public static object ReadSessions(Profile profile)
    {
        profile.RequireRoot();
        var index = ReadSessionIndex(profile.Home);
        var entries = new List<SessionRow>();
        int activeCount = 0, archivedCount = 0;

        foreach (var (file, archived) in EnumerateSessionFiles(profile.Home))
        {
            if (archived) archivedCount++;
            else activeCount++;

            var meta = ReadSessionMeta(file);
            var info = new FileInfo(file);
            var id = meta.Id ?? ExtractIdFromFileName(info.Name);
            index.TryGetValue(id, out var indexed);

            entries.Add(new SessionRow(
                id,
                indexed.Title ?? id,
                indexed.UpdatedAt ?? meta.Timestamp ?? info.LastWriteTimeUtc,
                meta.Cwd,
                meta.Provider,
                meta.Source,
                archived,
                info.Length));
        }

        var sorted = entries.OrderByDescending(e => e.UpdatedAt).Take(100).ToArray();
        return new
        {
            totalCount = activeCount + archivedCount,
            activeCount,
            archivedCount,
            sessions = sorted
        };
    }

    public static object ReadBilling(Profile profile)
    {
        profile.RequireRoot();
        var fallbackModel = TryReadProfileModel(profile);
        var index = ReadSessionIndex(profile.Home);
        long totalInput = 0, totalCached = 0, totalOutput = 0, totalReasoning = 0, totalTokens = 0;
        double totalCostUsd = 0, inputCostUsd = 0, cachedCostUsd = 0, outputCostUsd = 0;
        var sessionUsages = new List<BillingSessionRow>();
        RateLimitSnapshot? latestRateLimit = null;
        DateTimeOffset latestRateLimitTime = DateTimeOffset.MinValue;

        foreach (var (file, archived) in EnumerateSessionFiles(profile.Home))
        {
            var usage = ReadSessionUsage(file);
            if (usage.RateLimit is { } rl && usage.RateLimitTime > latestRateLimitTime)
            {
                latestRateLimitTime = usage.RateLimitTime;
                latestRateLimit = rl;
            }
            if (usage.Total is not { } u) continue;

            var model = usage.Model ?? fallbackModel;
            var cost = CalculateCost(model, u);
            totalInput += u.InputTokens;
            totalCached += u.CachedInputTokens;
            totalOutput += u.OutputTokens;
            totalReasoning += u.ReasoningOutputTokens;
            totalTokens += u.TotalTokens;
            totalCostUsd += cost.TotalUsd;
            inputCostUsd += cost.InputUsd;
            cachedCostUsd += cost.CachedUsd;
            outputCostUsd += cost.OutputUsd;

            var info = new FileInfo(file);
            var id = usage.SessionId ?? ExtractIdFromFileName(info.Name);
            index.TryGetValue(id, out var indexed);
            sessionUsages.Add(new BillingSessionRow(
                id,
                indexed.Title ?? id,
                indexed.UpdatedAt ?? usage.Timestamp ?? info.LastWriteTimeUtc,
                model,
                u.InputTokens,
                u.CachedInputTokens,
                u.OutputTokens,
                u.ReasoningOutputTokens,
                u.TotalTokens,
                cost.TotalUsd,
                archived));
        }

        var topSessions = sessionUsages.OrderByDescending(s => s.UpdatedAt).Take(50).ToArray();
        return new
        {
            summary = new
            {
                inputTokens = totalInput,
                cachedInputTokens = totalCached,
                outputTokens = totalOutput,
                reasoningOutputTokens = totalReasoning,
                totalTokens,
                totalCostUsd,
                inputCostUsd,
                cachedCostUsd,
                outputCostUsd,
                sessionCount = sessionUsages.Count
            },
            rateLimit = latestRateLimit,
            sessions = topSessions
        };
    }

    public static object ReadSessionDetail(Profile profile, string sessionId, bool archived)
    {
        profile.RequireRoot();
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.IndexOfAny(['\\', '/', '*', '?']) >= 0)
            throw new UserError("无效的会话标识。");

        var folder = archived ? "archived_sessions" : "sessions";
        var dir = Path.Combine(profile.Home, folder);
        if (!Directory.Exists(dir))
            throw new UserError("找不到会话目录。");

        var file = Directory.EnumerateFiles(dir, $"*{sessionId}*.jsonl", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new UserError("找不到该会话文件。");

        var index = ReadSessionIndex(profile.Home);
        index.TryGetValue(sessionId, out var indexed);

        string? model = TryReadProfileModel(profile);
        string? cwd = null;
        DateTimeOffset? timestamp = null;
        TokenUsage? lastUsage = null;
        var messages = new List<SessionMessage>();

        using var reader = OpenReadShared(file);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = GetString(root, "type");
                var msgTime = GetString(root, "timestamp");
                if (!TryGetObject(root, "payload", out var payload)) continue;

                if (type == "session_meta")
                {
                    cwd ??= GetString(payload, "cwd");
                    if (timestamp is null && DateTimeOffset.TryParse(GetString(payload, "timestamp"), out var dt))
                        timestamp = dt;
                }
                else if (type == "turn_context")
                {
                    model = GetString(payload, "model") ?? model;
                }
                else if (type == "event_msg")
                {
                    var pType = GetString(payload, "type");
                    if (pType == "thread_settings_applied" && TryGetObject(payload, "thread_settings", out var ts))
                        model = GetString(ts, "model") ?? model;
                    else if (pType == "token_count" && TryGetObject(payload, "info", out var info)
                        && TryGetObject(info, "total_token_usage", out var total))
                    {
                        lastUsage = ReadTokenUsage(total);
                    }
                }
                else if (type == "response_item")
                {
                    var itemType = GetString(payload, "type");
                    if (itemType == "message")
                    {
                        var role = GetString(payload, "role");
                        if (role is not ("user" or "assistant")) continue;
                        var text = ExtractMessageText(payload);
                        if (string.IsNullOrWhiteSpace(text) || (role == "user" && IsInjectedContext(text))) continue;
                        messages.Add(new SessionMessage(role, text.Trim(), null, msgTime));
                    }
                    else if (itemType is "custom_tool_call" or "function_call")
                    {
                        var name = GetString(payload, "name") ?? "tool";
                        var rawInput = GetString(payload, "input") ?? GetString(payload, "arguments") ?? "";
                        var preview = rawInput.Length > 180 ? rawInput[..180] + "…" : rawInput;
                        messages.Add(new SessionMessage("tool", preview, name, msgTime));
                    }
                }
            }
            catch (JsonException) { }
        }

        if (messages.Count > 300)
            messages = messages.GetRange(messages.Count - 300, 300);

        var fileInfo = new FileInfo(file);
        var cost = lastUsage is { } u ? CalculateCost(model, u).TotalUsd : 0;

        return new
        {
            id = sessionId,
            title = indexed.Title ?? sessionId,
            updatedAt = indexed.UpdatedAt ?? timestamp ?? fileInfo.LastWriteTimeUtc,
            cwd,
            model,
            archived,
            costUsd = cost,
            totalTokens = lastUsage?.TotalTokens ?? 0,
            messages
        };
    }

    private static IEnumerable<(string Path, bool Archived)> EnumerateSessionFiles(string home)
    {
        foreach (var (folder, archived) in new[] { ("sessions", false), ("archived_sessions", true) })
        {
            var dir = Path.Combine(home, folder);
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.AllDirectories); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
                yield return (file, archived);
        }
    }

    private static StreamReader OpenReadShared(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    private static Dictionary<string, (string? Title, DateTimeOffset? UpdatedAt)> ReadSessionIndex(string home)
    {
        var map = new Dictionary<string, (string?, DateTimeOffset?)>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(home, "session_index.jsonl");
        if (!File.Exists(path)) return map;
        try
        {
            using var reader = OpenReadShared(path);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var id = GetString(root, "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    var title = GetString(root, "thread_name");
                    DateTimeOffset? updatedAt = DateTimeOffset.TryParse(GetString(root, "updated_at"), out var dt) ? dt : null;
                    map[id] = (title, updatedAt);
                }
                catch (JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }

    private static SessionMeta ReadSessionMeta(string path)
    {
        try
        {
            using var reader = OpenReadShared(path);
            for (int i = 0; i < 12 && reader.ReadLine() is { } line; i++)
            {
                if (!line.Contains("\"session_meta\"", StringComparison.Ordinal)) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (GetString(root, "type") != "session_meta" || !TryGetObject(root, "payload", out var payload)) continue;
                var id = GetString(payload, "id") ?? GetString(payload, "session_id");
                DateTimeOffset? ts = DateTimeOffset.TryParse(GetString(payload, "timestamp"), out var dt) ? dt : null;
                return new SessionMeta(id, ts, GetString(payload, "cwd"), GetString(payload, "model_provider"), GetString(payload, "source"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return default;
    }

    private static SessionUsageResult ReadSessionUsage(string path)
    {
        string? sessionId = null;
        string? model = null;
        DateTimeOffset? timestamp = null;
        TokenUsage? lastUsage = null;
        RateLimitSnapshot? rateLimit = null;
        DateTimeOffset rateLimitTime = DateTimeOffset.MinValue;

        try
        {
            using var reader = OpenReadShared(path);
            int lineIndex = 0;
            while (reader.ReadLine() is { } line)
            {
                lineIndex++;
                if (lineIndex <= 8 && line.Contains("\"session_meta\"", StringComparison.Ordinal))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        if (GetString(root, "type") == "session_meta" && TryGetObject(root, "payload", out var payload))
                        {
                            sessionId ??= GetString(payload, "id") ?? GetString(payload, "session_id");
                            if (timestamp is null && DateTimeOffset.TryParse(GetString(payload, "timestamp"), out var dt))
                                timestamp = dt;
                        }
                    }
                    catch (JsonException) { }
                    continue;
                }

                if (line.Contains("\"thread_settings_applied\"", StringComparison.Ordinal) || line.Contains("\"turn_context\"", StringComparison.Ordinal))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        var type = GetString(root, "type");
                        if (TryGetObject(root, "payload", out var payload))
                        {
                            if (type == "turn_context") model = GetString(payload, "model") ?? model;
                            else if (type == "event_msg" && TryGetObject(payload, "thread_settings", out var ts))
                                model = GetString(ts, "model") ?? model;
                        }
                    }
                    catch (JsonException) { }
                    continue;
                }

                if (!line.Contains("\"token_count\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (GetString(root, "type") != "event_msg" || !TryGetObject(root, "payload", out var payload)) continue;
                    if (GetString(payload, "type") != "token_count") continue;

                    if (TryGetObject(payload, "info", out var info) && TryGetObject(info, "total_token_usage", out var total))
                        lastUsage = ReadTokenUsage(total);

                    if (TryGetObject(payload, "rate_limits", out var rl))
                    {
                        DateTimeOffset eventTime = DateTimeOffset.TryParse(GetString(root, "timestamp"), out var ts) ? ts : DateTimeOffset.UtcNow;
                        if (eventTime >= rateLimitTime)
                        {
                            double? usedPercent = TryGetObject(rl, "primary", out var primary)
                                && primary.TryGetProperty("used_percent", out var pct) && pct.TryGetDouble(out var p) ? p : null;
                            long? resetsAt = TryGetObject(rl, "primary", out var pr)
                                && pr.TryGetProperty("resets_at", out var ra) && ra.TryGetInt64(out var r) ? r : null;
                            string? balance = TryGetObject(rl, "credits", out var credits) ? GetString(credits, "balance") : null;
                            if (usedPercent is not null || GetString(rl, "plan_type") is not null)
                            {
                                rateLimitTime = eventTime;
                                rateLimit = new RateLimitSnapshot(GetString(rl, "plan_type"), usedPercent, resetsAt, balance);
                            }
                        }
                    }
                }
                catch (JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        return new SessionUsageResult(sessionId, model, timestamp, lastUsage, rateLimit, rateLimitTime);
    }

    private static TokenUsage ReadTokenUsage(JsonElement total) => new(
        GetLong(total, "input_tokens"),
        GetLong(total, "cached_input_tokens"),
        GetLong(total, "output_tokens"),
        GetLong(total, "reasoning_output_tokens"),
        GetLong(total, "total_tokens"));

    private static string? TryReadProfileModel(Profile profile)
    {
        try { return ProfileConfig.Read(profile).Model; }
        catch { return null; }
    }

    private static string ExtractMessageText(JsonElement payload)
    {
        if (!payload.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return "";
        var parts = new List<string>();
        foreach (var part in content.EnumerateArray())
        {
            var text = GetString(part, "text");
            if (!string.IsNullOrEmpty(text)) parts.Add(text);
        }
        return string.Join("\n", parts);
    }

    private static bool IsInjectedContext(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith("<environment_context>", StringComparison.Ordinal)
            || trimmed.StartsWith("<permissions", StringComparison.Ordinal)
            || trimmed.StartsWith("<skills_instructions>", StringComparison.Ordinal)
            || trimmed.StartsWith("<user_instructions>", StringComparison.Ordinal)
            || trimmed.StartsWith("<collaboration_mode>", StringComparison.Ordinal)
            || trimmed.StartsWith("<turn_aborted>", StringComparison.Ordinal);
    }

    private static CostBreakdown CalculateCost(string? model, TokenUsage usage)
    {
        var price = ResolveModelPrice(model);
        long uncachedInput = Math.Max(0, usage.InputTokens - usage.CachedInputTokens);
        double inputUsd = uncachedInput * price.Input / 1_000_000.0;
        double cachedUsd = usage.CachedInputTokens * price.Cached / 1_000_000.0;
        double outputUsd = usage.OutputTokens * price.Output / 1_000_000.0;
        return new CostBreakdown(inputUsd, cachedUsd, outputUsd, inputUsd + cachedUsd + outputUsd);
    }

    private static readonly (string Pattern, ModelPrice Price)[] ModelPrices =
    [
        // Lightweight / Nano / Luna
        ("gpt-5-nano", new(0.05, 0.005, 0.40)),
        ("4.1-nano", new(0.10, 0.025, 0.40)),
        ("4o-mini", new(0.15, 0.075, 0.60)),
        ("gpt-5-mini", new(0.25, 0.025, 2.00)),
        ("luna", new(0.25, 0.025, 2.00)),
        ("4.1-mini", new(0.40, 0.10, 1.60)),
        // Fast / Sol / Mini
        ("sol", new(0.75, 0.075, 6.00)),
        ("o4-mini", new(1.10, 0.275, 4.40)),
        ("codex-mini", new(1.50, 0.375, 6.00)),
        ("mini", new(0.35, 0.035, 2.80)),
        // Standard / Terra / Codex
        ("gpt-5.3-codex", new(1.75, 0.175, 14.00)),
        ("gpt-5.2-codex", new(1.75, 0.175, 14.00)),
        ("terra", new(1.75, 0.175, 14.00)),
        ("o3", new(2.00, 0.50, 8.00)),
        ("4.1", new(2.00, 0.50, 8.00)),
        ("gpt-4o", new(2.50, 1.25, 10.00)),
        // Flagship / Astra / Pro / Reserve
        ("reserve", new(5.00, 0.50, 30.00)),
        ("astra", new(2.50, 0.25, 15.00)),
        ("gpt-5.4", new(2.50, 0.25, 15.00)),
        ("gpt-6", new(2.50, 0.25, 15.00)),
        ("gpt-5", new(1.25, 0.125, 10.00)),
        ("codex", new(1.50, 0.375, 6.00)),
    ];

    private static bool TryGetObject(JsonElement el, string name, out JsonElement obj)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out obj) && obj.ValueKind == JsonValueKind.Object)
            return true;
        obj = default;
        return false;
    }

    private static ModelPrice ResolveModelPrice(string? model)
    {
        var key = (model ?? "").Trim().ToLowerInvariant();
        foreach (var (pattern, price) in ModelPrices)
            if (key.Contains(pattern, StringComparison.Ordinal)) return price;
        return new(1.75, 0.175, 14.00);
    }

    private static string ExtractIdFromFileName(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return stem.Length > 36 ? stem[^36..] : stem;
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;

    private static long GetLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var val) && val.TryGetInt64(out var n) ? n : 0;

    private static long MeasureDirectory(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
                total += file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total;
    }

    private static long MeasurePattern(string directory, string pattern)
    {
        if (!Directory.Exists(directory)) return 0;
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles(pattern, SearchOption.TopDirectoryOnly))
                total += file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total;
    }

    private readonly record struct ModelPrice(double Input, double Cached, double Output);
    private readonly record struct CostBreakdown(double InputUsd, double CachedUsd, double OutputUsd, double TotalUsd);
    private readonly record struct SessionMeta(string? Id, DateTimeOffset? Timestamp, string? Cwd, string? Provider, string? Source);
    private readonly record struct TokenUsage(long InputTokens, long CachedInputTokens, long OutputTokens, long ReasoningOutputTokens, long TotalTokens);
    private readonly record struct SessionUsageResult(string? SessionId, string? Model, DateTimeOffset? Timestamp, TokenUsage? Total, RateLimitSnapshot? RateLimit, DateTimeOffset RateLimitTime);
    private sealed record RateLimitSnapshot(string? PlanType, double? UsedPercent, long? ResetsAt, string? CreditsBalance);
    private sealed record SessionRow(string Id, string Title, DateTimeOffset UpdatedAt, string? Cwd, string? Provider, string? Source, bool Archived, long Bytes);
    private sealed record SessionMessage(string Role, string Text, string? ToolName, string? Timestamp);
    private sealed record BillingSessionRow(string Id, string Title, DateTimeOffset UpdatedAt, string? Model, long InputTokens, long CachedInputTokens, long OutputTokens, long ReasoningOutputTokens, long TotalTokens, double CostUsd, bool Archived);
}
