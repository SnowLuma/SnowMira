using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SnowMira;

internal sealed record RunningStatus(Dictionary<Guid, int> Pids, string? Error, long Version);

internal sealed class DesktopRuntime(Control dispatcher, ProfileIcons icons) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<int, Process> _watched = [];
    private readonly Dictionary<string, FileSystemWatcher> _settingsWatches = new(StringComparer.OrdinalIgnoreCase);
    private Profile[] _profiles = [];
    private bool _disposed, _rescanQueued, _scanning;
    private WinEventProc? _windowCreated;
    private IntPtr _windowHook;
    public RunningStatus Status { get; private set; } = new([], null, 0);
    public event Action<RunningStatus>? Changed;

    private void Post(Action action)
    {
        if (_disposed || dispatcher.IsDisposed || !dispatcher.IsHandleCreated) return;
        try { dispatcher.BeginInvoke(() => { if (!_disposed) action(); }); }
        catch (InvalidOperationException) { }
    }

    private async void QueueScan()
    {
        _rescanQueued = true;
        if (_scanning) return;
        _scanning = true;
        try
        {
            do
            {
                _rescanQueued = false;
                await RefreshAsync();
            } while (_rescanQueued && !_disposed);
        }
        catch { }
        finally { _scanning = false; }
    }

    public void StartObserving()
    {
        _windowCreated = (_, _, window, objectId, childId, _, _) =>
        {
            if (objectId != 0 || childId != 0) return;
            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() == "SnowMira.Shell.Events") Post(QueueScan);
        };
        _windowHook = SetWinEventHook(0x8000 /* EVENT_OBJECT_CREATE */, 0x8000, IntPtr.Zero, _windowCreated, 0, 0, 2 /* SKIPOWNPROCESS */);
        if (_windowHook == IntPtr.Zero) throw new UserError("无法监听环境启动事件，请重新打开管理器。");
    }

    public async Task<RunningStatus> RefreshAsync(Profile[]? profiles = null)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return Status;
            if (profiles is not null)
            {
                _profiles = profiles;
                SyncSettingsWatchers();
            }
            var (pids, actual) = await Task.Run(() =>
            {
                var active = _profiles.Select(p => (Profile: p, Pid: CodexDesktop.FindProcess(p.Id)))
                    .Where(item => item.Pid.HasValue).ToArray();
                return (active.ToDictionary(item => item.Profile.Id, item => item.Pid!.Value),
                    active.Select(item => ProfileStore.LoadEnvironment(item.Profile)).Where(p => p.LoadError is null)
                        .Select(p => (Profile: p, Icon: ResolveIcon(p))).ToArray());
            });
            if (_disposed) return Status;
            foreach (var (p, icon) in actual)
            {
                CodexDesktop.UpdateShell(p.Id, p.Settings!.WindowLabelsEnabled, p.Name, icon);
            }
            SyncWatchers(pids.Values);
            Publish(pids, null);
        }
        catch (Exception error) when (error is UserError or Win32Exception or IOException or UnauthorizedAccessException)
        {
            if (!_disposed) Publish(Status.Pids, error is UserError ? error.Message : "无法同步客户端状态，请刷新后重试。");
        }
        finally { _gate.Release(); }
        return Status;
    }

    public async Task<string> StartAsync(Profile profile)
    {
        string result;
        await _gate.WaitAsync();
        try
        {
            result = await CodexDesktop.LaunchAsync(profile);
        }
        finally { _gate.Release(); }
        await RefreshAsync();
        return result;
    }

    public async Task<string> CloseAsync(Profile profile)
    {
        if (CodexDesktop.FindProcess(profile.Id) is not { } pid) return "此环境已停止。";
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        catch (ArgumentException) { }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            throw new UserError("无法终止此环境的 Codex 进程，请检查权限或手动关闭。");
        }
        await RefreshAsync();
        return "已终止此环境的 Codex 进程。";
    }

    private string ResolveIcon(Profile profile)
    {
        try { return icons.Resolve(profile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        { return Path.Combine(AppContext.BaseDirectory, "favicon.ico"); }
    }

    public void DetachProfiles(IEnumerable<Profile> profiles)
    {
        foreach (var profile in profiles)
        {
            if (_settingsWatches.Remove(profile.Root, out var watcher))
                watcher.Dispose();
        }
    }

    private void SyncWatchers(IEnumerable<int> activePids)
    {
        var active = activePids.ToHashSet();
        foreach (int pid in _watched.Keys.Where(pid => !active.Contains(pid)).ToArray())
        {
            _watched[pid].Dispose();
            _watched.Remove(pid);
        }
        foreach (int pid in active)
        {
            if (_watched.ContainsKey(pid)) continue;
            Process? process = null;
            try
            {
                process = Process.GetProcessById(pid);
                process.Exited += (_, _) => Post(QueueScan);
                process.EnableRaisingEvents = true;
                _watched[pid] = process;
            }
            catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
            {
                process?.Dispose();
                if (e is ArgumentException) Post(QueueScan);
            }
        }
    }

    private void SyncSettingsWatchers()
    {
        var roots = _profiles.Select(p => p.Root).Where(Directory.Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var root in _settingsWatches.Keys.Where(root => !roots.Contains(root)).ToArray())
        {
            _settingsWatches[root].Dispose();
            _settingsWatches.Remove(root);
        }
        foreach (var root in roots)
        {
            if (_settingsWatches.ContainsKey(root)) continue;
            var watcher = new FileSystemWatcher(root, "snowmira.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            watcher.Changed += (_, _) => Post(QueueScan);
            watcher.Created += (_, _) => Post(QueueScan);
            watcher.Deleted += (_, _) => Post(QueueScan);
            watcher.Renamed += (_, _) => Post(QueueScan);
            watcher.Error += (_, _) => Post(() =>
            {
                if (_settingsWatches.Remove(root, out var failed)) failed.Dispose();
                if (Directory.Exists(root))
                    Publish(Status.Pids, "环境文件监听已中断，请刷新列表。");
            });
            try
            {
                watcher.EnableRaisingEvents = true;
                _settingsWatches.Add(root, watcher);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watcher.Dispose();
            }
        }
    }

    private void Publish(Dictionary<Guid, int> pids, string? error)
    {
        if (Status.Error == error && Status.Pids.Count == pids.Count && pids.All(pair => Status.Pids.TryGetValue(pair.Key, out var old) && old == pair.Value)) return;
        Status = new(pids, error, Status.Version + 1);
        Changed?.Invoke(Status);
    }

    public void Dispose()
    {
        _disposed = true;
        if (_windowHook != IntPtr.Zero) UnhookWinEvent(_windowHook);
        foreach (var process in _watched.Values) process.Dispose();
        _watched.Clear();
        foreach (var watcher in _settingsWatches.Values) watcher.Dispose();
        _settingsWatches.Clear();
    }

    private delegate void WinEventProc(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int count);
}
