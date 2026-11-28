using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Windows.Management.Deployment;

namespace SnowMira;

internal static class CodexDesktop
{
    private const string PackageFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const uint WmClose = 0x0010;
    private const uint WmCopyData = 0x004A;
    private static readonly IntPtr ShellUpdateTag = new(0x534D5550);

    public static string? FindExecutable(string? configuredPath)
    {
        if (configuredPath is not null) return ValidateExecutable(configuredPath);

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

    public static Dictionary<string, int> ReadRunning()
    {
        using var current = Process.GetCurrentProcess();
        var sessionId = current.SessionId;
        var running = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var process in Process.GetProcessesByName("ChatGPT"))
        {
            using (process)
            {
                var userData = ReadUserDataPath(ReadCommandLine(process, sessionId));
                if (userData is not null) running.TryAdd(userData, process.Id);
            }
        }
        return running;
    }

    public static async Task<string> LaunchAsync(Profile profile, string iconPath, bool labelsEnabled, string? configuredPath)
    {
        var running = await Task.Run(ReadRunning);
        if (running.TryGetValue(profile.UserData, out var existing))
            return FocusWindow(existing) ? "已切换到 Codex 窗口。" : "此环境的 Codex 已在运行。";

        var executable = await Task.Run(() => FindExecutable(configuredPath))
            ?? throw new UserError("未找到已安装的 OpenAI.Codex 桌面客户端。");
        ProfileStore.EnsureLayout(profile);
        var config = ProfileConfig.Read(profile);
        var key = ProfileKeys.Read(profile, config);

        int pid = await RunLauncherAsync(
            executable, profile.Workspace, profile.UserData, profile.Home,
            profile.Id.ToString("D"), profile.Name, iconPath, labelsEnabled ? "1" : "0",
            config.EnvKey ?? "", key ?? "");

        // A newly started Electron process can hand off to a replacement instance.
        int? exitCode = null;
        try
        {
            using var child = Process.GetProcessById(pid);
            using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
            try { await child.WaitForExitAsync(grace.Token); exitCode = child.ExitCode; }
            catch (OperationCanceledException) when (grace.IsCancellationRequested) { }
        }
        catch (ArgumentException) { exitCode = -1; }
        if (exitCode is not null)
        {
            var launched = await Task.Run(ReadRunning);
            if (!launched.ContainsKey(profile.UserData))
                throw new UserError($"Codex 启动后退出（退出码 {exitCode}）。请检查客户端和环境配置。");
        }

        return "已启动 Codex。";
    }

    private static async Task<int> RunLauncherAsync(params string[] fields)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SnowMiraLauncher.exe"))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        using var launcher = Process.Start(info) ?? throw new UserError("无法启动原生启动器。");
        byte[] payload = Encoding.Unicode.GetBytes(string.Join('\0', fields) + '\0');
        await launcher.StandardInput.BaseStream.WriteAsync(payload);
        launcher.StandardInput.Close();

        var buffer = new byte[8];
        await launcher.StandardOutput.BaseStream.ReadExactlyAsync(buffer);
        await launcher.WaitForExitAsync();

        int error = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(0, 4));
        int pid = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(4, 4));
        if (error != 0) throw new Win32Exception(error);
        return pid;
    }

    public static bool FocusWindow(int pid)
    {
        var main = FindMainWindow(pid);
        if (main == IntPtr.Zero) return false;
        AllowSetForegroundWindow(pid);
        bool restored = (IsIconic(main) || !IsWindowVisible(main)) && ShowWindowAsync(main, 9 /* SW_RESTORE */);
        return SetForegroundWindow(main) || restored;
    }

    public static bool CloseWindow(int pid)
    {
        var main = FindMainWindow(pid);
        return main != IntPtr.Zero && PostMessage(main, WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    public static void UpdateShell(Guid profileId, bool labelsEnabled, string name, string iconPath)
    {
        var sink = FindWindow("SnowMira.Shell.Events", $"SnowMira.Shell.{profileId:D}");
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

    private static IntPtr FindMainWindow(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint owner);
            if (owner != pid) return true;
            var cls = new StringBuilder(64);
            GetClassName(hwnd, cls, cls.Capacity);
            if (cls.ToString() != "Chrome_WidgetWin_1" || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero || GetWindowTextLength(hwnd) == 0)
                return true;
            if (found == IntPtr.Zero || (!IsWindowVisible(found) && IsWindowVisible(hwnd)))
                found = hwnd;
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string? ReadCommandLine(Process process, int sessionId)
    {
        try
        {
            if (process.SessionId != sessionId) return null;
            var handle = process.Handle;
            NtQueryInformationProcess(handle, 60, IntPtr.Zero, 0, out int length);
            if (length <= 0) return null;
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (NtQueryInformationProcess(handle, 60, buffer, length, out _) != 0) return null;
                var text = Marshal.PtrToStructure<UnicodeString>(buffer);
                return text.Buffer != IntPtr.Zero && text.Length > 0
                    ? Marshal.PtrToStringUni(text.Buffer, text.Length / 2)
                    : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string? ReadUserDataPath(string? commandLine)
    {
        const string flag = "--user-data-dir";
        if (commandLine is null || !commandLine.Contains(flag, StringComparison.OrdinalIgnoreCase))
            return null;
        var pointers = CommandLineToArgvW(commandLine, out var count);
        if (pointers == IntPtr.Zero)
            return null;

        try
        {
            var arguments = new string[count];
            for (var i = 0; i < count; i++)
                arguments[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointers, i * IntPtr.Size)) ?? "";

            if (arguments.Any(argument => argument == "--type" || argument.StartsWith("--type=", StringComparison.Ordinal)))
                return null;

            for (var i = 1; i < arguments.Length; i++)
            {
                var value = arguments[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase)
                    ? arguments[i][(flag.Length + 1)..]
                    : arguments[i].Equals(flag, StringComparison.OrdinalIgnoreCase) && i + 1 < arguments.Length
                        ? arguments[i + 1] : null;
                if (value is not null && Path.IsPathFullyQualified(value))
                    return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
            }

            return null;
        }
        catch (ArgumentException) { return null; }
        finally { LocalFree(pointers); }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyDataStruct
    {
        public IntPtr DwData;
        public int CbData;
        public IntPtr LpData;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass,
        IntPtr processInformation, int processInformationLength, out int returnLength);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int argumentCount);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, ref CopyDataStruct lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int cmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
}
