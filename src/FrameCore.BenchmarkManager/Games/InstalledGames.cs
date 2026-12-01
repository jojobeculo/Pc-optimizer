using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FrameCore.Core;
using FrameCore.Core.Platform;

namespace FrameCore.BenchmarkManager.Games;

/// <summary>One game installed on this PC, as its launcher describes it.</summary>
public sealed class InstalledGame
{
    public string Name { get; set; } = "";
    /// <summary>"Steam", "Epic Games", "Xbox", "GOG", "Ubisoft", "EA", "Riot", "Rockstar".</summary>
    public string Launcher { get; set; } = "";
    public string? InstallDir { get; set; }
    public string? AppId { get; set; }
    /// <summary>Last time the launcher saw it played (Steam), or the last session FrameCore saw.</summary>
    public DateTime? LastPlayedUtc { get; set; }
    /// <summary>Total play time according to the launcher (Steam only).</summary>
    public double? PlaytimeHours { get; set; }
    /// <summary>Address that asks the launcher to start the game (Steam, Epic), null when only the launcher can.</summary>
    public string? LaunchUri { get; set; }
    public long? SizeBytes { get; set; }
}

/// <summary>
/// Reads the games installed through the main launchers, from their own files (nothing is sent anywhere, no account is
/// needed): Steam (libraries, play time, last played), Epic Games, Xbox app, GOG, Ubisoft Connect, EA app, Riot, Rockstar.
/// </summary>
public static class InstalledGames
{
    public static List<InstalledGame> Scan(IRegistryAccess reg)
    {
        var all = new List<InstalledGame>();
        void Try(string what, Action a) { try { a(); } catch (Exception ex) { Log.Warn("Games", what + ": " + ex.Message); } }
        Try("Steam", () => all.AddRange(Steam(reg)));
        Try("Epic", () => all.AddRange(Epic()));
        Try("Xbox", () => all.AddRange(Xbox()));
        Try("GOG", () => all.AddRange(Gog(reg)));
        Try("Ubisoft", () => all.AddRange(Ubisoft(reg)));
        Try("EA", () => all.AddRange(Ea(reg)));
        Try("Riot", () => all.AddRange(Riot()));
        Try("Rockstar", () => all.AddRange(Rockstar(reg)));
        return all.Where(g => !string.IsNullOrWhiteSpace(g.Name))
            .GroupBy(g => (g.Launcher, g.Name.ToLowerInvariant())).Select(g => g.First())
            .OrderByDescending(g => g.LastPlayedUtc ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ Steam
    private static readonly Regex SteamTools = new(@"redistributable|steamworks|proton|steam linux runtime|steamvr|dedicated server|soundtrack|\bsdk\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<InstalledGame> Steam(IRegistryAccess reg)
    {
        var list = new List<InstalledGame>();
        var steam = reg.GetValue(@"HKCU\Software\Valve\Steam", "SteamPath")?.Data?.ToString();
        if (string.IsNullOrWhiteSpace(steam) || !Directory.Exists(steam)) return list;
        steam = steam.Replace('/', '\\');
        var roots = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        var playtime = SteamPlaytime(steam);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(root, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var kv = ParseAcf(File.ReadAllText(file));
                if (!kv.TryGetValue("name", out var name) || SteamTools.IsMatch(name) || !kv.TryGetValue("appid", out var id) || id == "228980") continue;
                var g = new InstalledGame
                {
                    Name = name, Launcher = "Steam", AppId = id, LaunchUri = "steam://rungameid/" + id,
                    InstallDir = kv.TryGetValue("installdir", out var dir) ? Path.Combine(apps, "common", dir) : null,
                    SizeBytes = kv.TryGetValue("SizeOnDisk", out var size) && long.TryParse(size, out var sz) ? sz : null,
                };
                if (kv.TryGetValue("LastPlayed", out var lp) && long.TryParse(lp, out var t) && t > 0) g.LastPlayedUtc = DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime;
                if (playtime.TryGetValue(id, out var pt))
                {
                    if (pt.Minutes > 0) g.PlaytimeHours = pt.Minutes / 60.0;
                    if (pt.LastPlayed > 0) g.LastPlayedUtc ??= DateTimeOffset.FromUnixTimeSeconds(pt.LastPlayed).UtcDateTime;
                }
                list.Add(g);
            }
        }
        return list;
    }

    /// <summary>Top-level "key" "value" pairs of a Steam app manifest (.acf).</summary>
    public static Dictionary<string, string> ParseAcf(string text)
    {
        var root = ParseVdf(text);
        var app = root.Values.OfType<Dictionary<string, object>>().FirstOrDefault() ?? root;
        return app.Where(kv => kv.Value is string).ToDictionary(kv => kv.Key, kv => (string)kv.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Steam's text format (KeyValues): quoted keys, quoted values or nested { } blocks.</summary>
    public static Dictionary<string, object> ParseVdf(string text)
    {
        var tokens = Regex.Matches(text, "\"((?:[^\"\\\\]|\\\\.)*)\"|[{}]").Select(m => m.Value).ToList();
        var pos = 0;
        Dictionary<string, object> Block()
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (pos < tokens.Count)
            {
                var t = tokens[pos++];
                if (t == "}") return d;
                if (t == "{") continue;
                var key = Unquote(t);
                if (pos >= tokens.Count) break;
                var next = tokens[pos];
                if (next == "{") { pos++; d[key] = Block(); }
                else if (next != "}") { pos++; d[key] = Unquote(next); }
            }
            return d;
        }
        return Block();
    }

    private static string Unquote(string t) => t.Length >= 2 && t[0] == '"' ? t[1..^1].Replace("\\\\", "\\") : t;

    /// <summary>Play time (minutes) and last played (Unix time) per app id, from the most recent Steam account on this PC.</summary>
    public static Dictionary<string, (long Minutes, long LastPlayed)> SteamPlaytime(string steamDir)
    {
        var r = new Dictionary<string, (long, long)>();
        var users = Path.Combine(steamDir, "userdata");
        if (!Directory.Exists(users)) return r;
        var config = Directory.EnumerateDirectories(users).Select(u => Path.Combine(u, "config", "localconfig.vdf")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        return config == null ? r : ParsePlaytime(File.ReadAllText(config));
    }

    public static Dictionary<string, (long Minutes, long LastPlayed)> ParsePlaytime(string localConfig)
    {
        var r = new Dictionary<string, (long, long)>();
        var root = ParseVdf(localConfig);
        object? node = root;
        foreach (var k in new[] { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps" })
            node = node is Dictionary<string, object> d && d.TryGetValue(k, out var n) ? n : null;
        if (node is not Dictionary<string, object> apps) return r;
        foreach (var (id, v) in apps)
        {
            if (v is not Dictionary<string, object> a) continue;
            long L(string key) => a.TryGetValue(key, out var x) && x is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            r[id] = (L("Playtime"), L("LastPlayed"));
        }
        return r;
    }

    // ------------------------------------------------------------------ Epic Games
    public static List<InstalledGame> Epic()
    {
        var list = new List<InstalledGame>();
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) return list;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
            try { if (ParseEpic(File.ReadAllText(f)) is { } g) list.Add(g); } catch { }
        return list;
    }

    public static InstalledGame? ParseEpic(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (e.TryGetProperty("bIsApplication", out var isApp) && isApp.ValueKind == JsonValueKind.False) return null;
        if (e.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
            && !cats.EnumerateArray().Any(c => c.GetString() is "games")) return null;
        var name = S("DisplayName");
        if (string.IsNullOrWhiteSpace(name)) return null;
        var app = S("AppName"); var ns = S("CatalogNamespace"); var item = S("CatalogItemId");
        return new InstalledGame
        {
            Name = name, Launcher = "Epic Games", AppId = app, InstallDir = S("InstallLocation"),
            LaunchUri = ns != null && item != null && app != null
                ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true"
                : app != null ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(app)}?action=launch&silent=true" : null,
            SizeBytes = e.TryGetProperty("InstallSize", out var sz) && sz.TryGetInt64(out var n) ? n : null,
        };
    }

    // ------------------------------------------------------------------ Xbox app (PC Game Pass, Microsoft Store games)
    public static List<InstalledGame> Xbox()
    {
        var list = new List<InstalledGame>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = Path.Combine(d.RootDirectory.FullName, "XboxGames");
            if (!Directory.Exists(root)) continue;
            foreach (var game in Directory.EnumerateDirectories(root))
            {
                if (Path.GetFileName(game).Equals("GameSave", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileName(game);
                var cfg = Path.Combine(game, "Content", "MicrosoftGame.config");
                if (File.Exists(cfg))
                    try
                    {
                        var shown = XDocument.Load(cfg).Descendants().FirstOrDefault(x => x.Name.LocalName == "ShellVisuals")?.Attribute("DefaultDisplayName")?.Value;
                        if (!string.IsNullOrWhiteSpace(shown) && !shown.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) name = shown;
                    }
                    catch { }
                list.Add(new InstalledGame { Name = name, Launcher = "Xbox", InstallDir = game });
            }
        }
        return list;
    }

    // ------------------------------------------------------------------ GOG, Ubisoft, EA, Rockstar (registry), Riot (folders)
    public static List<InstalledGame> Gog(IRegistryAccess reg)
    {
        const string key = @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games";
        return reg.GetSubKeyNames(key).Select(id => new InstalledGame
        {
            Name = reg.GetValue($@"{key}\{id}", "gameName")?.Data?.ToString() ?? "", Launcher = "GOG", AppId = id,
            InstallDir = reg.GetValue($@"{key}\{id}", "path")?.Data?.ToString(),
        }).ToList();
    }

    public static List<InstalledGame> Ubisoft(IRegistryAccess reg)
    {
        const string key = @"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
        return reg.GetSubKeyNames(key).Select(id =>
        {
            var dir = reg.GetValue($@"{key}\{id}", "InstallDir")?.Data?.ToString()?.Replace('/', '\\').TrimEnd('\\');
            return new InstalledGame { Name = dir != null ? Path.GetFileName(dir) : "", Launcher = "Ubisoft", AppId = id, InstallDir = dir, LaunchUri = $"uplay://launch/{id}/0" };
        }).Where(g => g.InstallDir != null && Directory.Exists(g.InstallDir)).ToList();
    }

    public static List<InstalledGame> Ea(IRegistryAccess reg)
    {
        var list = new List<InstalledGame>();
        foreach (var key in new[] { @"HKLM\SOFTWARE\WOW6432Node\EA Games", @"HKLM\SOFTWARE\EA Games" })
            foreach (var name in reg.GetSubKeyNames(key))
            {
                var dir = reg.GetValue($@"{key}\{name}", "Install Dir")?.Data?.ToString()?.TrimEnd('\\');
                if (dir != null && Directory.Exists(dir)) list.Add(new InstalledGame { Name = name, Launcher = "EA", InstallDir = dir });
            }
        return list;
    }

    public static List<InstalledGame> Rockstar(IRegistryAccess reg)
    {
        const string key = @"HKLM\SOFTWARE\WOW6432Node\Rockstar Games";
        var list = new List<InstalledGame>();
        foreach (var name in reg.GetSubKeyNames(key))
        {
            if (name.Contains("Launcher", StringComparison.OrdinalIgnoreCase) || name.Contains("Social Club", StringComparison.OrdinalIgnoreCase)) continue;
            var dir = reg.GetValue($@"{key}\{name}", "InstallFolder")?.Data?.ToString()?.TrimEnd('\\');
            if (dir != null && Directory.Exists(dir)) list.Add(new InstalledGame { Name = name, Launcher = "Rockstar", InstallDir = dir });
        }
        return list;
    }

    public static List<InstalledGame> Riot()
    {
        var list = new List<InstalledGame>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = Path.Combine(d.RootDirectory.FullName, "Riot Games");
            if (!Directory.Exists(root)) continue;
            foreach (var (folder, name) in new[] { ("VALORANT", "VALORANT"), ("League of Legends", "League of Legends"), ("2XKO", "2XKO") })
                if (Directory.Exists(Path.Combine(root, folder))) list.Add(new InstalledGame { Name = name, Launcher = "Riot", InstallDir = Path.Combine(root, folder) });
        }
        return list;
    }
}
