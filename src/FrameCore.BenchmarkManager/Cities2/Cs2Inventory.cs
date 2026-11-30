using System.Diagnostics;
using System.Text.RegularExpressions;
using FrameCore.Core;

namespace FrameCore.BenchmarkManager.Cities2;

/// <summary>Where Cities: Skylines II is installed and where it keeps its data.</summary>
public sealed class Cs2Install
{
    public string? GameDir { get; set; }
    public string? ExePath { get; set; }
    /// <summary>Steam | Xbox | Other | null (not found).</summary>
    public string? Platform { get; set; }
    public string? Version { get; set; }
    public string UserDataDir { get; set; } = "";
    public bool UserDataExists { get; set; }
    public bool Found => ExePath != null;
}

/// <summary>One subscribed or local mod: size on disk is what it loads into RAM/VRAM (assets) or runs every frame (code).</summary>
public sealed class Cs2Mod
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public long SizeBytes { get; set; }
    public int Files { get; set; }
    /// <summary>Contains a .dll: runs code inside the simulation (can throw exceptions every frame).</summary>
    public bool HasCode { get; set; }
    /// <summary>Contains asset files (buildings, props, textures): loaded into RAM and video memory.</summary>
    public bool HasAssets { get; set; }
    public bool Local { get; set; }
    public DateTime Updated { get; set; }
    public int DuplicateVersions { get; set; }
}

/// <summary>Errors written by the game or by a mod in the logs.</summary>
public sealed class Cs2LogIssue
{
    public string Source { get; set; } = "";
    public string? ModId { get; set; }
    public int Count { get; set; }
    public string Sample { get; set; } = "";
}

public sealed class Cs2Inventory
{
    public Cs2Install Install { get; set; } = new();
    public List<Cs2Mod> Mods { get; set; } = new();
    public long ModsBytes => Mods.Sum(m => m.SizeBytes);
    public int CodeMods => Mods.Count(m => m.HasCode);
    public int AssetMods => Mods.Count(m => m.HasAssets && !m.HasCode);
    public long SavesBytes { get; set; }
    public int Saves { get; set; }
    public DateTime? SettingsModified { get; set; }
    public int Exceptions { get; set; }
    public DateTime? LastLog { get; set; }
    public List<Cs2LogIssue> LogIssues { get; set; } = new();
}

/// <summary>
/// Read-only inventory of Cities: Skylines II: install folder (Steam / Xbox), the user data folder in LocalLow
/// (Paradox Mods cache, local mods, saves, settings, logs), every mod's size and kind, and the errors mods write
/// in the logs (a mod throwing an exception every frame is one of the biggest hidden FPS killers).
/// </summary>
public static class Cs2Scanner
{
    public const string ExeName = "Cities2";
    public const int SteamAppId = 949230;

    /// <summary>Folders worth excluding from on-access scanning: the game install and its user data (mods cache, saves).</summary>
    public static IReadOnlyList<string> FoldersToExclude(IReadOnlyList<string> gameLibraryFolders)
    {
        var i = Locate(gameLibraryFolders);
        var list = new List<string>();
        if (i.GameDir != null) list.Add(i.GameDir);
        if (i.UserDataExists) list.Add(i.UserDataDir);
        return list;
    }

    public static string DefaultUserDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II");

    private static readonly string[] AssetExtensions = { ".cok", ".cid", ".prefab", ".png", ".dds", ".fbx", ".vt", ".cdat", ".texture", ".mesh", ".geometry", ".surface" };

    public static Cs2Inventory Scan(IReadOnlyList<string> gameLibraryFolders, string? userDataDir = null)
    {
        var inv = new Cs2Inventory { Install = Locate(gameLibraryFolders, userDataDir) };
        var ud = inv.Install.UserDataDir;
        if (!Directory.Exists(ud)) return inv;
        try { inv.Mods = ScanMods(ud); } catch (Exception ex) { Log.Warn("Cities2", "Mods: " + ex.Message); }
        try
        {
            var saves = Path.Combine(ud, "Saves");
            if (Directory.Exists(saves))
            {
                var files = Directory.EnumerateFiles(saves, "*.cok", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
                inv.Saves = files.Count; inv.SavesBytes = files.Sum(f => f.Length);
            }
            var settings = Path.Combine(ud, "Settings.coc");
            if (File.Exists(settings)) inv.SettingsModified = File.GetLastWriteTime(settings);
        }
        catch (Exception ex) { Log.Warn("Cities2", "Saves: " + ex.Message); }
        try { ScanLogs(ud, inv); } catch (Exception ex) { Log.Warn("Cities2", "Logs: " + ex.Message); }
        return inv;
    }

    /// <summary>The game executable: running process first, then the game library folders (Steam, Xbox).</summary>
    public static Cs2Install Locate(IReadOnlyList<string> gameLibraryFolders, string? userDataDir = null)
    {
        var i = new Cs2Install { UserDataDir = userDataDir ?? DefaultUserDataDir };
        i.UserDataExists = Directory.Exists(i.UserDataDir);
        string? exe = null;
        try
        {
            foreach (var p in Process.GetProcessesByName(ExeName))
                using (p) { try { exe ??= p.MainModule?.FileName; } catch { } }
        }
        catch { }
        if (exe == null)
            foreach (var root in gameLibraryFolders.Where(Directory.Exists))
            {
                exe = FindExe(root, 0);
                if (exe != null) break;
            }
        if (exe != null && File.Exists(exe))
        {
            i.ExePath = exe;
            i.GameDir = Path.GetDirectoryName(exe);
            var lower = exe.ToLowerInvariant();
            i.Platform = lower.Contains(@"\steamapps\") ? "Steam" : lower.Contains("xboxgames") || lower.Contains("windowsapps") ? "Xbox" : "Other";
            try { i.Version = FileVersionInfo.GetVersionInfo(exe).ProductVersion; } catch { }
        }
        return i;
    }

    private static string? FindExe(string dir, int depth)
    {
        if (depth > 3) return null;
        try
        {
            var direct = Path.Combine(dir, ExeName + ".exe");
            if (File.Exists(direct)) return direct;
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                // Only descend into folders that can hold the game (avoid scanning whole libraries).
                if (depth == 0 && !(name.Contains("Cities", StringComparison.OrdinalIgnoreCase) && name.Contains("Skylines", StringComparison.OrdinalIgnoreCase))) continue;
                var found = FindExe(sub, depth + 1);
                if (found != null) return found;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Paradox Mods cache (".cache\Mods\mods_subscribed\{id}_{version}") and local mods ("Mods").</summary>
    public static List<Cs2Mod> ScanMods(string userDataDir)
    {
        var list = new List<Cs2Mod>();
        var subscribed = Path.Combine(userDataDir, ".cache", "Mods", "mods_subscribed");
        if (Directory.Exists(subscribed))
        {
            var folders = Directory.GetDirectories(subscribed);
            foreach (var g in folders.GroupBy(f => Regex.Match(Path.GetFileName(f), @"^(\d+)").Groups[1].Value))
            {
                // Several versions of the same mod: only the newest counts, the others are disk space.
                var ordered = g.OrderByDescending(Directory.GetLastWriteTimeUtc).ToList();
                var m = Describe(ordered[0], string.IsNullOrEmpty(g.Key) ? Path.GetFileName(ordered[0]) : g.Key, false);
                m.DuplicateVersions = ordered.Count - 1;
                list.Add(m);
            }
        }
        var local = Path.Combine(userDataDir, "Mods");
        if (Directory.Exists(local))
            foreach (var d in Directory.GetDirectories(local)) list.Add(Describe(d, Path.GetFileName(d), true));
        return list.OrderByDescending(m => m.SizeBytes).ToList();
    }

    private static Cs2Mod Describe(string folder, string id, bool local)
    {
        var m = new Cs2Mod { Id = id, Folder = folder, Local = local, Updated = Directory.GetLastWriteTime(folder) };
        string? mainDll = null; long dllSize = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var fi = new FileInfo(f);
            m.SizeBytes += fi.Length; m.Files++;
            var ext = fi.Extension.ToLowerInvariant();
            if (ext == ".dll")
            {
                m.HasCode = true;
                var n = Path.GetFileNameWithoutExtension(f);
                if (!n.Contains("Harmony", StringComparison.OrdinalIgnoreCase) && fi.Length > dllSize) { mainDll = n; dllSize = fi.Length; }
            }
            else if (AssetExtensions.Contains(ext)) m.HasAssets = true;
        }
        m.Name = mainDll ?? (local ? id : $"#{id}");
        return m;
    }

    private static readonly Regex ModPath = new(@"mods_subscribed[\\/](\d+)_", RegexOptions.Compiled);

    /// <summary>Counts exceptions in the latest logs and attributes them to mods (pure on the text, tested).</summary>
    public static void ScanLogs(string userDataDir, Cs2Inventory inv)
    {
        var files = new List<string>();
        var player = Path.Combine(userDataDir, "Player.log");
        if (File.Exists(player)) files.Add(player);
        var logs = Path.Combine(userDataDir, "Logs");
        if (Directory.Exists(logs)) files.AddRange(Directory.GetFiles(logs, "*.log"));
        var recent = files.Select(f => new FileInfo(f)).Where(f => f.LastWriteTime > DateTime.Now.AddDays(-14)).ToList();
        if (recent.Count == 0) return;
        inv.LastLog = recent.Max(f => f.LastWriteTime);
        var text = new System.Text.StringBuilder();
        foreach (var f in recent)
        {
            try
            {
                using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > 30_000_000) fs.Seek(-30_000_000, SeekOrigin.End);
                using var sr = new StreamReader(fs);
                text.AppendLine(sr.ReadToEnd());
            }
            catch { }
        }
        var (count, issues) = AnalyzeLogText(text.ToString(), inv.Mods);
        inv.Exceptions = count;
        inv.LogIssues = issues;
    }

    public static (int Count, List<Cs2LogIssue> Issues) AnalyzeLogText(string text, IReadOnlyList<Cs2Mod> mods)
    {
        var lines = text.Split('\n');
        var byId = mods.Where(m => !m.Local).ToDictionary(m => m.Id, m => m, StringComparer.OrdinalIgnoreCase);
        var names = mods.Where(m => m.HasCode && !m.Name.StartsWith('#')).Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var issues = new Dictionary<string, Cs2LogIssue>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.Contains("Exception", StringComparison.Ordinal)) continue;
            count++;
            // Attribution: the stack trace lines that follow name the mod's folder or assembly.
            string source = "game", sample = line.Trim();
            string? modId = null;
            for (var j = i; j < Math.Min(lines.Length, i + 25); j++)
            {
                var m = ModPath.Match(lines[j]);
                if (m.Success) { modId = m.Groups[1].Value; source = byId.TryGetValue(modId, out var mod) ? mod.Name : "#" + modId; break; }
                var hit = names.FirstOrDefault(n => lines[j].Contains(n + ".", StringComparison.OrdinalIgnoreCase) || lines[j].Contains("[" + n + "]", StringComparison.OrdinalIgnoreCase));
                if (hit != null) { source = hit; modId = mods.FirstOrDefault(x => x.Name == hit)?.Id; break; }
            }
            if (!issues.TryGetValue(source, out var issue))
                issues[source] = issue = new Cs2LogIssue { Source = source, ModId = modId, Sample = sample.Length > 200 ? sample[..200] : sample };
            issue.Count++;
        }
        return (count, issues.Values.OrderByDescending(x => x.Count).Take(15).ToList());
    }
}
