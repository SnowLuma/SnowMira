using System.Runtime.InteropServices;

namespace SnowMira;

internal sealed class DesktopShortcuts(string desktop, string executable, ProfileIcons icons)
{
    private const string DescriptionPrefix = "SnowMira 环境 ";
    private string Launcher => Path.Combine(Path.GetDirectoryName(executable)!, "SnowMiraLauncher.exe");
    private static string Arguments(Profile profile) => $"--environment \"{Path.TrimEndingDirectorySeparator(profile.Root)}\"";
    private static string Description(Guid id) => $"{DescriptionPrefix}{id:D}";

    public static Guid ReadProfileId(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var description = WithLink<string>(path, link => link.Description);
                if (description.StartsWith(DescriptionPrefix, StringComparison.Ordinal) &&
                    Guid.TryParseExact(description.AsSpan(DescriptionPrefix.Length), "D", out var id)) return id;
            }
            catch (COMException) { }
        }
        throw new UserError("请拖入 SnowMira 环境快捷方式。");
    }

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
        var icon = Prepare(profile);
        WithLink(path, link =>
        {
            link.TargetPath = Launcher;
            link.Arguments = Arguments(profile);
            link.WorkingDirectory = profile.Root;
            link.IconLocation = icon + ",0";
            link.Description = Description(profile.Id);
            link.Save();
            return true;
        });
    }

    public void Create(Profile profile, Action commit)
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
                try { commit(); }
                catch { if (IsOwned(target, profile)) File.Delete(target); throw; }
                return;
            }
        }
        finally
        {
            File.Delete(temporary);
            NotifyDesktop();
        }
    }

    private bool IsOwned(string path, Profile profile)
    {
        try
        {
            return WithLink<bool>(path, link =>
                string.Equals((string)link.Arguments, Arguments(profile), StringComparison.OrdinalIgnoreCase) &&
                    (string)link.Description == Description(profile.Id));
        }
        catch (COMException) { return false; } // An unrelated or invalid .lnk must stay on the desktop.
    }

    public string? Find(Profile profile)
    {
        if (!Directory.Exists(desktop)) return null;
        var expected = Path.Combine(desktop, "SnowMira - " + Profile.FileNamePart(profile.Name) + ".lnk");
        if (File.Exists(expected) && IsOwned(expected, profile)) return expected;
        return Directory.EnumerateFiles(desktop, "*.lnk").FirstOrDefault(path => IsOwned(path, profile));
    }

    public string Prepare(Profile profile)
    {
        profile.RequireRoot();
        var icon = icons.Resolve(profile);
        EnvironmentSettings.Update(profile, settings => settings with { Icon = Path.GetRelativePath(profile.Root, icon) });
        return icon;
    }

    public bool NeedsUpdate(Profile profile)
    {
        var path = Find(profile);
        return path is null || WithLink(path, link =>
            !string.Equals((string)link.TargetPath, Launcher, StringComparison.OrdinalIgnoreCase));
    }

    public void UpdateIcon(Profile profile)
    {
        if (Find(profile) is { } path) Write(path, profile);
        else Prepare(profile);
    }

    public void Ensure(Profile profile, Action commit)
    {
        if (Find(profile) is { } path)
        {
            Write(path, profile);
            commit();
        }
        else Create(profile, commit);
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
        NotifyDesktop();
    }

    private void NotifyDesktop() => SHChangeNotify(0x1000 /* SHCNE_UPDATEDIR */,
        0x3005 /* SHCNF_PATHW | SHCNF_FLUSHNOWAIT */, desktop, IntPtr.Zero);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item, IntPtr unused);
}
