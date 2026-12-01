using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Windows.Management.Deployment;

namespace SnowMira;

internal static class CodexDesktop
{
    private const string PackageFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const uint WmCopyData = 0x004A;
    private static readonly IntPtr ShellUpdateTag = new(0x534D5550);

    public static string? FindExecutable()
    {
        var packages = new PackageManager().FindPackagesForUser(string.Empty, PackageFamily);
        var package = packages.Where(p => !p.IsResourcePackage && !p.IsFramework)
            .OrderByDescending(p => (p.Id.Version.Major, p.Id.Version.Minor, p.Id.Version.Build, p.Id.Version.Revision))
            .FirstOrDefault();
        if (package is null) return null;

        var folder = package.InstalledLocation.Path;
        var manifest = XElement.Load(Path.Combine(folder, "AppxManifest.xml"));
        var ns = manifest.Name.Namespace;
        var app = manifest.Element(ns + "Applications")?.Elements(ns + "Application")
            .FirstOrDefault(entry => (string?)entry.Attribute("Id") == "App");
        if ((string?)app?.Attribute("Executable") is not { Length: > 0 } relativePath) return null;
        var executable = Path.GetFullPath(relativePath, folder);
        return File.Exists(executable) ? executable : null;
    }

    public static string ValidateExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new UserError("找不到指定的 Codex 客户端，请在全局设置中重新选择。");
        if (!Path.GetFileName(path).Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase))
            throw new UserError("请选择 Codex 桌面客户端的 ChatGPT.exe。");
        return Path.GetFullPath(path);
    }

    private static IntPtr ShellWindow(Guid id) => FindWindow("SnowMira.Shell.Events", $"SnowMira.Shell.{id:D}");

    public static int? FindProcess(Guid id)
    {
        return GetWindowThreadProcessId(ShellWindow(id), out int pid) == 0 ? null : pid;
    }

    public static async Task<string> LaunchAsync(Profile profile)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SnowMiraLauncher.exe"))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("--environment");
        info.ArgumentList.Add(profile.Root);
        info.ArgumentList.Add("--report");
        using var launcher = Process.Start(info) ?? throw new UserError("无法启动原生启动器。");
        var diagnostic = launcher.StandardError.ReadToEndAsync();

        var buffer = new byte[8];
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await launcher.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(read));
            if (n == 0) break;
            read += n;
        }
        await launcher.WaitForExitAsync();

        var message = await diagnostic;
        if (read < buffer.Length)
            throw new UserError(string.IsNullOrWhiteSpace(message) ? $"启动器异常退出（退出码 {launcher.ExitCode}）。" : message);

        int error = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(0, 4));
        if (error != 0) throw new UserError(string.IsNullOrWhiteSpace(message) ? $"启动器失败（错误码 {error}）。" : message);
        return "已打开 Codex。";
    }

    public static void UpdateShell(Guid profileId, bool labelsEnabled, string name, string iconPath)
    {
        var sink = ShellWindow(profileId);
        if (sink == IntPtr.Zero) return;
        byte[] payload = Encoding.Unicode.GetBytes($"{(labelsEnabled ? "1" : "0")}\0{name}\0{iconPath}\0");
        var pinned = GCHandle.Alloc(payload, GCHandleType.Pinned);
        try
        {
            var data = new CopyDataStruct
            {
                DwData = ShellUpdateTag,
                CbData = payload.Length,
                LpData = pinned.AddrOfPinnedObject()
            };
            SendMessageTimeout(sink, WmCopyData, IntPtr.Zero, ref data, 0x0002 /* SMTO_ABORTIFHUNG */, 200, out _);
        }
        finally { pinned.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyDataStruct
    {
        public IntPtr DwData;
        public int CbData;
        public IntPtr LpData;
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, ref CopyDataStruct lParam,
        uint flags, uint timeout, out IntPtr result);

}
