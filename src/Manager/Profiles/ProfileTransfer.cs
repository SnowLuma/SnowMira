using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;

namespace SnowMira;

internal static class ProfileTransfer
{
    public static int TransferSessions(Profile source, Profile target, string[] sessionIds, bool move)
    {
        if (source.Id == target.Id) throw new UserError("不能转移到当前环境。");
        source.RequireRoot();
        target.RequireRoot();

        var validIds = new HashSet<string>(
            sessionIds.Where(id => !string.IsNullOrWhiteSpace(id) && id.IndexOfAny(['\\', '/', '*', '?']) < 0),
            StringComparer.OrdinalIgnoreCase);
        if (validIds.Count == 0) throw new UserError("未选择有效的会话。");

        int fileCount = 0;
        foreach (var folder in new[] { "sessions", "archived_sessions" })
        {
            var srcDir = Path.Combine(source.Home, folder);
            if (!Directory.Exists(srcDir)) continue;
            var dstDir = Path.Combine(target.Home, folder);

            foreach (var file in Directory.EnumerateFiles(srcDir, "*.jsonl", SearchOption.AllDirectories).ToArray())
            {
                var name = Path.GetFileName(file);
                if (!validIds.Any(id => name.Contains(id, StringComparison.OrdinalIgnoreCase))) continue;
                var rel = Path.GetRelativePath(srcDir, file);
                var dstFile = Path.Combine(dstDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                File.Copy(file, dstFile, overwrite: true);
                if (move) File.Delete(file);
                fileCount++;
            }
        }

        if (fileCount == 0)
            throw new UserError("未找到对应的会话文件。");

        TransferSessionIndexEntries(source.Home, target.Home, validIds, move);
        return validIds.Count;
    }

    private static void TransferSessionIndexEntries(string srcHome, string dstHome, HashSet<string> ids, bool move)
    {
        var srcIndex = Path.Combine(srcHome, "session_index.jsonl");
        if (!File.Exists(srcIndex)) return;

        var lines = File.ReadAllLines(srcIndex);
        var movedLines = new List<string>();
        var keptLines = new List<string>();

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? id = null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("id", out var el) && el.ValueKind == JsonValueKind.String)
                    id = el.GetString();
            }
            catch (JsonException) { }

            if (id is not null && ids.Contains(id)) movedLines.Add(line);
            else keptLines.Add(line);
        }

        if (movedLines.Count > 0)
        {
            var dstIndex = Path.Combine(dstHome, "session_index.jsonl");
            Directory.CreateDirectory(dstHome);
            File.AppendAllLines(dstIndex, movedLines);
            if (move)
                File.WriteAllLines(srcIndex, keptLines);
        }
    }

    public static object ReadTools(Profile profile)
    {
        profile.RequireRoot();
        var items = new List<ToolItem>();

        var skillsDir = Path.Combine(profile.Home, "skills");
        if (Directory.Exists(skillsDir))
        {
            foreach (var dir in Directory.EnumerateDirectories(skillsDir))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.')) continue;
                items.Add(new ToolItem(name, "skill", name, $"skills/{name}"));
            }
        }

        var rulesDir = Path.Combine(profile.Home, "rules");
        if (Directory.Exists(rulesDir))
        {
            foreach (var file in Directory.EnumerateFiles(rulesDir))
            {
                var name = Path.GetFileName(file);
                items.Add(new ToolItem(name, "rule", name, $"rules/{name}"));
            }
        }

        var agentsPath = Path.Combine(profile.Home, "AGENTS.md");
        if (File.Exists(agentsPath))
            items.Add(new ToolItem("AGENTS.md", "agents", "AGENTS.md", "全局指令"));

        if (File.Exists(profile.ConfigPath))
        {
            try
            {
                var config = Toml.ToModel(LocalFiles.ReadText(profile.ConfigPath));
                if (config.TryGetValue("mcp_servers", out var serversObj) && serversObj is TomlTable servers)
                {
                    foreach (var (name, val) in servers)
                    {
                        var detail = val is TomlTable t
                            ? (t.TryGetValue("command", out var cmd) ? cmd?.ToString() : t.TryGetValue("url", out var url) ? url?.ToString() : null) ?? "MCP"
                            : "MCP";
                        items.Add(new ToolItem(name, "mcp", name, detail));
                    }
                }
            }
            catch (TomlException) { }
        }

        return new { items };
    }

    public static void TransferTool(Profile source, Profile target, string kind, string id, bool move)
    {
        if (source.Id == target.Id) throw new UserError("不能转移到当前环境。");
        source.RequireRoot();
        target.RequireRoot();
        if (string.IsNullOrWhiteSpace(id) || id.Contains("..") || id.IndexOfAny(['\\', '/']) >= 0)
            throw new UserError("无效的工具标识。");

        switch (kind)
        {
            case "skill":
                var srcSkill = Path.Combine(source.Home, "skills", id);
                var dstSkill = Path.Combine(target.Home, "skills", id);
                if (!Directory.Exists(srcSkill)) throw new UserError("找不到该 Skill 目录。");
                CopyDirectory(srcSkill, dstSkill);
                if (move) Directory.Delete(srcSkill, recursive: true);
                break;

            case "rule":
                var srcRule = Path.Combine(source.Home, "rules", id);
                var dstRule = Path.Combine(target.Home, "rules", id);
                if (!File.Exists(srcRule)) throw new UserError("找不到该规则文件。");
                Directory.CreateDirectory(Path.GetDirectoryName(dstRule)!);
                File.Copy(srcRule, dstRule, overwrite: true);
                if (move) File.Delete(srcRule);
                break;

            case "agents":
                var srcAgents = Path.Combine(source.Home, "AGENTS.md");
                var dstAgents = Path.Combine(target.Home, "AGENTS.md");
                if (!File.Exists(srcAgents)) throw new UserError("找不到 AGENTS.md。");
                File.Copy(srcAgents, dstAgents, overwrite: true);
                if (move) File.Delete(srcAgents);
                break;

            case "mcp":
                var srcToml = Toml.ToModel(LocalFiles.ReadText(source.ConfigPath));
                if (!srcToml.TryGetValue("mcp_servers", out var sObj) || sObj is not TomlTable srcServers || !srcServers.TryGetValue(id, out var entry))
                    throw new UserError("找不到该 MCP 配置。");
                var dstToml = Toml.ToModel(LocalFiles.ReadText(target.ConfigPath));
                if (!dstToml.TryGetValue("mcp_servers", out var dObj) || dObj is not TomlTable dstServers)
                {
                    dstServers = new TomlTable();
                    dstToml["mcp_servers"] = dstServers;
                }
                dstServers[id] = entry;
                LocalFiles.WriteText(target.ConfigPath, Toml.FromModel(dstToml));
                if (move)
                {
                    srcServers.Remove(id);
                    LocalFiles.WriteText(source.ConfigPath, Toml.FromModel(srcToml));
                }
                break;

            default:
                throw new UserError("不支持的工具类型。");
        }
    }

    public static string ReadToolContent(Profile profile, string kind, string id)
    {
        profile.RequireRoot();
        var path = ResolveToolFile(profile, kind, id);
        return LocalFiles.ReadText(path);
    }

    public static void SaveToolContent(Profile profile, string kind, string id, string content)
    {
        profile.RequireRoot();
        var path = ResolveToolFile(profile, kind, id);
        LocalFiles.WriteText(path, content);
    }

    private static string ResolveToolFile(Profile profile, string kind, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains("..") || id.IndexOfAny(['\\', '/']) >= 0)
            throw new UserError("无效的工具标识。");
        return kind switch
        {
            "skill" => Path.Combine(profile.Home, "skills", id, "SKILL.md"),
            "rule" => Path.Combine(profile.Home, "rules", id),
            "agents" => Path.Combine(profile.Home, "AGENTS.md"),
            _ => throw new UserError("该工具类型不支持直接编辑。")
        };
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
            CopyDirectory(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
    }

    private sealed record ToolItem(string Id, string Kind, string Name, string Detail);
}
