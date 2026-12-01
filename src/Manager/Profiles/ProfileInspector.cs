using System.Collections.Concurrent;
using System.Text.Json;

namespace SnowMira;

internal static class ProfileInspector
{
    private const int MaxCachedFiles = 2048;
    private static readonly ConcurrentDictionary<string, CachedFileSummary> SummaryCache = new(StringComparer.OrdinalIgnoreCase);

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
        var byId = new Dictionary<string, SessionRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in EnumerateResolvedSessions(profile.Home))
        {
            if (item.IsSkippedSubagent)
            {
                if (byId.TryGetValue(item.Id, out var existing))
                    byId[item.Id] = existing with { Bytes = existing.Bytes + item.Bytes };
                continue;
            }

            if (byId.TryGetValue(item.Id, out var current))
            {
                byId[item.Id] = current with
                {
                    UpdatedAt = item.UpdatedAt > current.UpdatedAt ? item.UpdatedAt : current.UpdatedAt,
                    Cwd = current.Cwd ?? item.Summary.Cwd,
                    Archived = current.Archived && item.Archived,
                    Bytes = current.Bytes + item.Bytes
                };
            }
            else
            {
                byId[item.Id] = new SessionRow(
                    item.Id, item.Title, item.UpdatedAt, item.Summary.Cwd,
                    item.Summary.Provider, item.Summary.Source, item.Archived, item.Bytes);
            }
        }

        int activeCount = byId.Values.Count(s => !s.Archived);
        int archivedCount = byId.Values.Count(s => s.Archived);
        var sorted = byId.Values.OrderByDescending(e => e.UpdatedAt).Take(100).ToArray();
        return new
        {
            totalCount = byId.Count,
            activeCount,
            archivedCount,
            sessions = sorted
        };
    }

    public static object ReadBilling(Profile profile)
    {
        profile.RequireRoot();
        long totalInput = 0, totalCached = 0, totalOutput = 0, totalReasoning = 0, totalTokens = 0;
        double totalCostUsd = 0, inputCostUsd = 0, cachedCostUsd = 0, outputCostUsd = 0;
        var byId = new Dictionary<string, BillingSessionRow>(StringComparer.OrdinalIgnoreCase);
        RateLimitSnapshot? latestRateLimit = null;
        DateTimeOffset latestRateLimitTime = DateTimeOffset.MinValue;

        foreach (var item in EnumerateResolvedSessions(profile.Home))
        {
            var summary = item.Summary;
            if (summary.RateLimit is { } rl && summary.RateLimitTime > latestRateLimitTime)
            {
                latestRateLimitTime = summary.RateLimitTime;
                latestRateLimit = rl;
            }
            if (summary.Total is not { } u) continue;

            var model = summary.Model;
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

            if (item.IsSkippedSubagent)
            {
                if (byId.TryGetValue(item.Id, out var parent))
                    byId[item.Id] = MergeBillingRow(parent, u, cost, model, item.UpdatedAt, item.Archived);
                continue;
            }

            if (byId.TryGetValue(item.Id, out var current))
            {
                byId[item.Id] = MergeBillingRow(current, u, cost, model, item.UpdatedAt, item.Archived);
            }
            else
            {
                byId[item.Id] = new BillingSessionRow(
                    item.Id, item.Title, item.UpdatedAt, model,
                    u.InputTokens, u.CachedInputTokens, u.OutputTokens, u.ReasoningOutputTokens, u.TotalTokens,
                    cost.TotalUsd, cost.InputUsd, cost.CachedUsd, cost.OutputUsd, item.Archived);
            }
        }

        var sessions = byId.Values.OrderByDescending(s => s.UpdatedAt).ToArray();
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
                sessionCount = byId.Count
            },
            rateLimit = latestRateLimit,
            sessions
        };
    }

    private static IEnumerable<ResolvedSessionFile> EnumerateResolvedSessions(string home)
    {
        var index = ReadSessionIndex(home);
        foreach (var (file, archived) in EnumerateSessionFiles(home))
        {
            var info = new FileInfo(file);
            var summary = GetOrReadFileSummary(info);
            var id = summary.SessionId ?? ExtractIdFromFileName(info.Name);
            var isIndexed = index.TryGetValue(id, out var indexed);
            var isSkippedSubagent = !isIndexed && summary.Source is "subagent" or "exec";
            var title = indexed.Title ?? summary.FallbackTitle ?? id;
            var updatedAt = indexed.UpdatedAt ?? summary.Timestamp ?? info.LastWriteTimeUtc;
            yield return new ResolvedSessionFile(id, title, updatedAt, archived, info.Length, isSkippedSubagent, summary);
        }
    }

    private static BillingSessionRow MergeBillingRow(
        BillingSessionRow current, TokenUsage u, CostBreakdown cost, string? model, DateTimeOffset updatedAt, bool archived) =>
        current with
        {
            UpdatedAt = updatedAt > current.UpdatedAt ? updatedAt : current.UpdatedAt,
            Model = current.Model ?? model,
            InputTokens = current.InputTokens + u.InputTokens,
            CachedInputTokens = current.CachedInputTokens + u.CachedInputTokens,
            OutputTokens = current.OutputTokens + u.OutputTokens,
            ReasoningOutputTokens = current.ReasoningOutputTokens + u.ReasoningOutputTokens,
            TotalTokens = current.TotalTokens + u.TotalTokens,
            CostUsd = current.CostUsd + cost.TotalUsd,
            InputCostUsd = current.InputCostUsd + cost.InputUsd,
            CachedCostUsd = current.CachedCostUsd + cost.CachedUsd,
            OutputCostUsd = current.OutputCostUsd + cost.OutputUsd,
            Archived = current.Archived && archived
        };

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

        string? model = null;
        string? cwd = null;
        string? fallbackTitle = null;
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
                else if (type == "turn_context" || type == "event_msg")
                {
                    model = ExtractModel(type, payload) ?? model;
                    if (type == "event_msg" && GetString(payload, "type") == "token_count"
                        && TryGetObject(payload, "info", out var info) && TryGetObject(info, "total_token_usage", out var total))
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
                        var clean = text.Trim();
                        if (role == "user" && fallbackTitle is null)
                            fallbackTitle = FirstLineTitle(clean);
                        messages.Add(new SessionMessage(role, clean, null, msgTime));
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
            title = indexed.Title ?? fallbackTitle ?? sessionId,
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

    private static SessionFileSummary GetOrReadFileSummary(FileInfo info)
    {
        var fullPath = info.FullName;
        var length = info.Length;
        var lastWrite = info.LastWriteTimeUtc;

        if (SummaryCache.TryGetValue(fullPath, out var cached) && cached.Length == length && cached.LastWriteUtc == lastWrite)
            return cached.Summary;

        var summary = ReadFileSummary(fullPath);
        if (SummaryCache.Count >= MaxCachedFiles)
            SummaryCache.Clear();
        SummaryCache[fullPath] = new CachedFileSummary(length, lastWrite, summary);
        return summary;
    }

    private static SessionFileSummary ReadFileSummary(string path)
    {
        string? sessionId = null, cwd = null, provider = null, source = null, model = null, fallbackTitle = null;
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
                if (sessionId is null && lineIndex <= 8 && line.Contains("\"session_meta\"", StringComparison.Ordinal))
                {
                    using var doc = TryParseJson(line);
                    if (doc is not null && GetString(doc.RootElement, "type") == "session_meta"
                        && TryGetObject(doc.RootElement, "payload", out var payload))
                    {
                        sessionId = GetString(payload, "id") ?? GetString(payload, "session_id");
                        if (DateTimeOffset.TryParse(GetString(payload, "timestamp"), out var dt))
                            timestamp = dt;
                        cwd = GetString(payload, "cwd");
                        provider = GetString(payload, "model_provider");
                        source = GetString(payload, "source");
                    }
                    continue;
                }

                if (fallbackTitle is null && lineIndex <= 60 && line.Contains("\"response_item\"", StringComparison.Ordinal) && line.Contains("\"user\"", StringComparison.Ordinal))
                {
                    using var doc = TryParseJson(line);
                    if (doc is not null) fallbackTitle = TryExtractFallbackTitle(doc.RootElement);
                    continue;
                }

                if (line.Contains("\"thread_settings_applied\"", StringComparison.Ordinal) || line.Contains("\"turn_context\"", StringComparison.Ordinal))
                {
                    using var doc = TryParseJson(line);
                    if (doc is not null && TryGetObject(doc.RootElement, "payload", out var payload))
                        model = ExtractModel(GetString(doc.RootElement, "type"), payload) ?? model;
                    continue;
                }

                if (!line.Contains("\"token_count\"", StringComparison.Ordinal)) continue;
                using var tokenDoc = TryParseJson(line);
                if (tokenDoc is null) continue;
                var root = tokenDoc.RootElement;
                if (GetString(root, "type") != "event_msg" || !TryGetObject(root, "payload", out var tokenPayload)) continue;
                if (GetString(tokenPayload, "type") != "token_count") continue;

                if (TryGetObject(tokenPayload, "info", out var info) && TryGetObject(info, "total_token_usage", out var total))
                    lastUsage = ReadTokenUsage(total);

                if (TryGetObject(tokenPayload, "rate_limits", out var rl))
                    TryUpdateRateLimit(root, rl, ref rateLimit, ref rateLimitTime);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        return new SessionFileSummary(sessionId, timestamp, cwd, provider, source, fallbackTitle, model, lastUsage, rateLimit, rateLimitTime);
    }

    private static JsonDocument? TryParseJson(string line)
    {
        try { return JsonDocument.Parse(line); }
        catch (JsonException) { return null; }
    }

    private static void TryUpdateRateLimit(JsonElement root, JsonElement rl, ref RateLimitSnapshot? rateLimit, ref DateTimeOffset rateLimitTime)
    {
        var eventTime = DateTimeOffset.TryParse(GetString(root, "timestamp"), out var ts) ? ts : DateTimeOffset.UtcNow;
        if (eventTime < rateLimitTime) return;

        double? usedPercent = null;
        long? resetsAt = null;
        if (TryGetObject(rl, "primary", out var primary))
        {
            if (primary.TryGetProperty("used_percent", out var pct) && pct.TryGetDouble(out var p)) usedPercent = p;
            if (primary.TryGetProperty("resets_at", out var ra) && ra.TryGetInt64(out var r)) resetsAt = r;
        }
        var planType = GetString(rl, "plan_type");
        if (usedPercent is null && planType is null) return;

        var balance = TryGetObject(rl, "credits", out var credits) ? GetString(credits, "balance") : null;
        rateLimitTime = eventTime;
        rateLimit = new RateLimitSnapshot(planType, usedPercent, resetsAt, balance);
    }

    private static string? ExtractModel(string? type, JsonElement payload) =>
        type == "turn_context" ? GetString(payload, "model")
        : type == "event_msg" && GetString(payload, "type") == "thread_settings_applied" && TryGetObject(payload, "thread_settings", out var ts)
            ? GetString(ts, "model")
        : null;

    private static string? TryExtractFallbackTitle(JsonElement root)
    {
        if (GetString(root, "type") != "response_item" || !TryGetObject(root, "payload", out var payload)) return null;
        if (GetString(payload, "type") != "message" || GetString(payload, "role") != "user") return null;
        var text = ExtractMessageText(payload).Trim();
        if (string.IsNullOrEmpty(text) || IsInjectedContext(text)) return null;
        return FirstLineTitle(text);
    }

    private static string? FirstLineTitle(string text)
    {
        var firstLine = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(firstLine)) return null;
        return firstLine.Length > 60 ? firstLine[..60] + "…" : firstLine;
    }

    private static TokenUsage ReadTokenUsage(JsonElement total) => new(
        GetLong(total, "input_tokens"),
        GetLong(total, "cached_input_tokens"),
        GetLong(total, "output_tokens"),
        GetLong(total, "reasoning_output_tokens"),
        GetLong(total, "total_tokens"));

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
    private readonly record struct TokenUsage(long InputTokens, long CachedInputTokens, long OutputTokens, long ReasoningOutputTokens, long TotalTokens);
    private readonly record struct SessionFileSummary(string? SessionId, DateTimeOffset? Timestamp, string? Cwd, string? Provider, string? Source, string? FallbackTitle, string? Model, TokenUsage? Total, RateLimitSnapshot? RateLimit, DateTimeOffset RateLimitTime);
    private sealed record CachedFileSummary(long Length, DateTime LastWriteUtc, SessionFileSummary Summary);
    private readonly record struct ResolvedSessionFile(string Id, string Title, DateTimeOffset UpdatedAt, bool Archived, long Bytes, bool IsSkippedSubagent, SessionFileSummary Summary);
    private sealed record RateLimitSnapshot(string? PlanType, double? UsedPercent, long? ResetsAt, string? CreditsBalance);
    private sealed record SessionRow(string Id, string Title, DateTimeOffset UpdatedAt, string? Cwd, string? Provider, string? Source, bool Archived, long Bytes);
    private sealed record SessionMessage(string Role, string Text, string? ToolName, string? Timestamp);
    private sealed record BillingSessionRow(string Id, string Title, DateTimeOffset UpdatedAt, string? Model, long InputTokens, long CachedInputTokens, long OutputTokens, long ReasoningOutputTokens, long TotalTokens, double CostUsd, double InputCostUsd, double CachedCostUsd, double OutputCostUsd, bool Archived);
}
