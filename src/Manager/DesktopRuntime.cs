using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SnowMira;

internal sealed record RunningStatus(Dictionary<Guid, int> Pids, string? Error, long Version);

internal sealed class DesktopRuntime(Control dispatcher, ProfileIcons icons, Func<bool> windowLabelsEnabled) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<int, Process> _watched = [];
    private Profile[] _profiles = [];
    private bool _disposed, _rescanQueued, _scanning;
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
        if (_profiles.Length == 0) return;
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
        finally { _scanning = false; }
    }

    public async Task SetLabels(bool enabled)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var p in _profiles)
            {
                if (Status.Pids.ContainsKey(p.Id))
                    CodexDesktop.UpdateShell(p.Id, enabled, p.Name, ResolveIcon(p));
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<RunningStatus> RefreshAsync(Profile[]? profiles = null)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return Status;
            if (profiles is not null) _profiles = profiles;
            var running = _profiles.Length == 0 ? [] : await Task.Run(CodexDesktop.ReadRunning);
            var pids = new Dictionary<Guid, int>();
            bool labels = windowLabelsEnabled();
            foreach (var p in _profiles)
            {
                if (!running.TryGetValue(p.UserData, out int pid)) continue;
                pids[p.Id] = pid;
                CodexDesktop.UpdateShell(p.Id, labels, p.Name, ResolveIcon(p));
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

    public async Task<string> StartAsync(Profile profile, string? codexExecutable)
    {
        string result;
        await _gate.WaitAsync();
        try
        {
            result = await CodexDesktop.LaunchAsync(profile, ResolveIcon(profile), windowLabelsEnabled(), codexExecutable);
        }
        finally { _gate.Release(); }
        await RefreshAsync();
        return result;
    }

    public async Task<string> CloseAsync(Profile profile)
    {
        var running = await Task.Run(CodexDesktop.ReadRunning);
        if (!running.TryGetValue(profile.UserData, out int pid)) return "此环境已停止。";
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
            try
            {
                var process = Process.GetProcessById(pid);
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) => Post(QueueScan);
                if (process.HasExited) { process.Dispose(); continue; }
                _watched[pid] = process;
            }
            catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { }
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
        foreach (var process in _watched.Values) process.Dispose();
        _watched.Clear();
    }
}
