using System.Net.Http;
using System.Text;
using Bodu.Text.DotEnv;
using Bodu.Text.DotEnv.Reader;

namespace SnowMira;

internal static class DotEnv
{
    private static readonly string[] ProxyKeys = ["HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY"];
    private const string DefaultBypass = "NO_PROXY=localhost,127.0.0.1,::1 # SnowMira";

    private static List<(string Key, string Value)> Read(byte[] source, Func<string, bool> include)
    {
        var entries = new List<(string, string)>();
        var reader = new Utf8DotEnvReader(source);
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType != DotEnvTokenType.PropertyName) continue;
                var key = reader.GetString()!;
                reader.Read();
                if (include(key)) entries.Add((key, reader.GetString()!));
            }
        }
        catch (DotEnvFormatException error)
        {
            throw new UserError($".env 第 {error.LineNumber} 行无法解析。请在 .env 编辑页检查这一行，多行值使用双引号。");
        }
        return entries;
    }

    private static bool IsProxyKey(string key) => ProxyKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    private static bool IsValidProxyUri(Uri uri) =>
        uri.IsAbsoluteUri && uri.Host.Length > 0
        && uri.Scheme is ("http" or "https" or "socks4" or "socks4a" or "socks5" or "socks5h");

    private static string? FormatProxyUri(Uri uri)
    {
        if (uri.Scheme.Equals("socks", StringComparison.OrdinalIgnoreCase))
            uri = new UriBuilder(uri) { Scheme = "socks5" }.Uri;
        return IsValidProxyUri(uri)
            ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.UserInfo, UriFormat.UriEscaped)
            : null;
    }

    private static string? NormalizeProxyAddress(string raw)
    {
        var candidate = raw.Contains("://", StringComparison.Ordinal) ? raw : $"http://{raw}";
        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ? FormatProxyUri(uri) : null;
    }

    /// <summary>Detects the current Windows system proxy or proxy environment variable, if configured.</summary>
    public static string? TryGetSystemProxy()
    {
        var target = new Uri("https://api.openai.com");
        try
        {
            var proxy = HttpClient.DefaultProxy;
            if (proxy is not null && !proxy.IsBypassed(target))
            {
                var uri = proxy.GetProxy(target);
                if (uri is not null && !Uri.Equals(uri, target) && FormatProxyUri(uri) is { } address)
                    return address;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or UriFormatException)
        {
            // Best-effort system proxy detection; never block environment creation.
        }

        foreach (var scope in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            foreach (var key in ProxyKeys)
            {
                var raw = Environment.GetEnvironmentVariable(key, scope)?.Trim();
                if (string.IsNullOrEmpty(raw)) continue;
                if (NormalizeProxyAddress(raw) is { } address) return address;
            }
        }

        return null;
    }

    public static string ReadProxy(string text) =>
        Read(Encoding.UTF8.GetBytes(text), IsProxyKey).FirstOrDefault(entry => entry.Value.Length > 0).Value ?? "";

    public static string SetProxy(string text, string address)
    {
        address = address.Trim();
        if (address.Length > 0 && (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !IsValidProxyUri(uri)))
            throw new UserError("请输入完整的 HTTP、HTTPS 或 SOCKS 代理地址，例如 http://127.0.0.1:7890。");

        Read(Encoding.UTF8.GetBytes(text), static _ => false);
        var literal = address.Contains('$') ? $"'{address.Replace("'", "%27")}'" : address;
        var newline = text.Contains("\r\n") ? "\r\n" : text.Contains('\n') ? "\n" : Environment.NewLine;
        var lines = text.Length == 0 ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var key = ParseKey(lines[i]);
            if (key is null) continue;
            if (key.Equals("NO_PROXY", StringComparison.OrdinalIgnoreCase))
            {
                seen.Add("NO_PROXY");
                if (address.Length == 0 && lines[i] == DefaultBypass) lines.RemoveAt(i);
                continue;
            }
            if (!IsProxyKey(key)) continue;
            seen.Add(key);
            if (address.Length == 0) lines.RemoveAt(i);
            else lines[i] = $"{key}={literal}";
        }

        if (address.Length > 0)
        {
            foreach (var key in ProxyKeys)
                if (!seen.Contains(key)) lines.Add($"{key}={literal}");
            if (!seen.Contains("NO_PROXY"))
                lines.Add(DefaultBypass);
        }

        return lines.Count == 0 ? "" : string.Join(newline, lines) + newline;
    }

    private static string? ParseKey(string line)
    {
        var span = line.AsSpan().TrimStart(" \t");
        if (span.StartsWith("export", StringComparison.Ordinal) && span.Length > 6 && span[6] is ' ' or '\t')
            span = span[7..].TrimStart(" \t");
        if (span.IsEmpty || span[0] == '#') return null;
        int eq = span.IndexOf('=');
        return eq > 0 ? span[..eq].TrimEnd(" \t").ToString() : null;
    }
}
