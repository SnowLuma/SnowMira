using System.Runtime.InteropServices;

namespace SnowMira;

internal sealed class DesktopShortcuts(string desktop, string executable, ProfileIcons icons)
{
    internal const string LaunchOption = "--launch-profile";
    private static string Arguments(Guid id) => $"{LaunchOption} {id:D}";
    private static string Description(Guid id) => $"SnowMira 环境 {id:D}";

    private static T WithLink<T>(string path, Func<dynamic, T> action)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        try
        {
            object link = ((dynamic)shell).CreateShortcut(path);
            try { return action(link); }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private void Write(string path, Profile profile)
    {
        var icon = icons.Resolve(profile);
        WithLink(path, link =>
        {
            link.TargetPath = executable;
            link.Arguments = Arguments(profile.Id);
            link.WorkingDirectory = Path.GetDirectoryName(executable);
            link.IconLocation = icon + ",0";
            link.Description = Description(profile.Id);
            link.Save();
            return true;
        });
    }

    public Profile Create(Profile profile, Action<Profile> commit)
    {
        Directory.CreateDirectory(desktop);
        var stem = "SnowMira - " + Profile.FileNamePart(profile.Name);
        var temporary = Path.Combine(desktop, $".SnowMira-{Guid.NewGuid():N}.lnk");
        try
        {
            Write(temporary, profile);
            for (int number = 1; ; number++)
            {
                var leaf = number == 1 ? stem + ".lnk" : $"{stem} ({number}).lnk";
                var target = Path.Combine(desktop, leaf);
                try { File.Move(temporary, target); }
                catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { continue; }
                var linked = profile with { ShortcutFile = leaf };
                try { commit(linked); }
                catch { if (IsOwned(target, profile.Id)) File.Delete(target); throw; }
                return linked;
            }
        }
        finally { File.Delete(temporary); }
    }

    private bool IsOwned(string path, Guid id)
    {
        try
        {
            return WithLink<bool>(path, link =>
                string.Equals((string)link.Arguments, Arguments(id), StringComparison.OrdinalIgnoreCase));
        }
        catch (COMException) { return false; } // An unrelated or invalid .lnk must stay on the desktop.
    }

    public string? Find(Profile profile)
    {
        if (!Directory.Exists(desktop)) return null;
        if (profile.ShortcutFile is { } leaf)
        {
            var expected = Path.Combine(desktop, Path.GetFileName(leaf));
            if (File.Exists(expected) && IsOwned(expected, profile.Id)) return expected;
        }
        return Directory.EnumerateFiles(desktop, "*.lnk").FirstOrDefault(path => IsOwned(path, profile.Id));
    }

    public void UpdateIcon(Profile profile)
    {
        if (Find(profile) is { } path) Write(path, profile);
    }

    public Profile Ensure(Profile profile, Action<Profile> commit)
    {
        if (Find(profile) is { } path)
        {
            Write(path, profile);
            var updated = profile with { ShortcutFile = Path.GetFileName(path) };
            commit(updated);
            return updated;
        }
        return Create(profile, commit);
    }

    // Keep the exact original link available until the catalog change has succeeded.
    public void Remove(string? path, Action commit)
    {
        if (path is null) { commit(); return; }
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
            throw new UserError("对应的桌面快捷方式为只读，请取消只读属性后重试。");
        var backup = Path.Combine(desktop, $".SnowMira-{Guid.NewGuid():N}.tmp");
        File.Move(path, backup);
        try { commit(); }
        catch { File.Move(backup, path); throw; }
        File.Delete(backup);
    }
}
