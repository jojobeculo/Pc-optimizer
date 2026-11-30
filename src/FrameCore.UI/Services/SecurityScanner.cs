using System.Text.RegularExpressions;
using FrameCore.Core;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;
using FrameCore.Core.Platform;
using FrameCore.StartupManager;
using Microsoft.Win32;

namespace FrameCore.UI.Services;

/// <summary>One point of the light security check: never deleted by FrameCore, only reported with what to do.</summary>
public sealed class SecurityItem
{
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Advice { get; set; } = "";
    /// <summary>Success | Info | Warning | Danger</summary>
    public string Level { get; set; } = "Info";
    /// <summary>protection | suspicious | unwanted | slowing | setting</summary>
    public string Category { get; set; } = "setting";
    public string CategoryText => Loc.T("security.cat." + Category);
    public string? FilePath { get; set; }
    public bool HasFile => !string.IsNullOrEmpty(FilePath) && File.Exists(FilePath);
    /// <summary>Only programs are worth a VirusTotal look (not the hosts file).</summary>
    public bool IsProgram => HasFile && Path.GetExtension(FilePath!).ToLowerInvariant() is ".exe" or ".dll" or ".scr" or ".com" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js";
    public bool HasButtons => HasFile || ActionId != null;
    public string? ActionId { get; set; }
    public string? ActionLabel { get; set; }
    public bool HasAction => ActionId != null;
}

/// <summary>
/// Light security check (2.3) — not an antivirus. Looks at what is easy to verify and often wrong on gaming PCs:
/// real-time protection, firewall, account control, a redirected hosts file, a forced proxy, start-up programs that are
/// unsigned or launched from temporary folders, and well-known unwanted programs (fake optimisers, browser hijackers,
/// miners). Nothing is changed or deleted: FrameCore explains and links to the right Windows page.
/// </summary>
public static class SecurityScanner
{
    /// <summary>Programs that are unwanted on a gaming PC (bundled "optimisers", hijackers, adware, miners).</summary>
    private static readonly (string pattern, string cat)[] KnownUnwanted =
    {
        (@"xmrig|nicehash|phoenixminer|nbminer|t-rex|lolminer|cpuminer|minerd", "suspicious"),
        (@"segurazo|shield antivirus|bytefence|reimage|restoro|fortect|pc ?accelerate|systweak|advanced system ?care|driver ?booster|driver ?easy|driver ?support|pc ?app ?store|webcompanion|web companion|onelaunch|wave ?browser|shift ?browser|search ?baron|mysearch|conduit|babylon|hola", "unwanted"),
        (@"mcafee ?webadvisor|avast ?secure ?browser|avg ?secure ?browser|norton ?safe ?search|opera ?gx ?assistant|ccleaner ?(browser|update)?|iobit|glary|wise ?care|smart ?game ?booster|razer ?cortex", "slowing"),
    };

    public static List<SecurityItem> Scan(IReadOnlyList<StartupEntry> startup)
    {
        var items = new List<SecurityItem>();
        Protection(items);
        Firewall(items);
        Uac(items);
        Hosts(items);
        Proxy(items);
        StartupEntries(items, startup);
        RunningProcesses(items);
        return items.OrderBy(i => i.Level switch { "Danger" => 0, "Warning" => 1, "Info" => 2, _ => 3 }).ToList();
    }

    private static void Protection(List<SecurityItem> items)
    {
        try
        {
            var products = Wmi.Query("SELECT displayName, productState FROM AntiVirusProduct", @"root\SecurityCenter2");
            // productState bits 12-13 = 0x1000: real-time protection on.
            var active = products.Where(p => (p.Long("productState") ?? 0) is var st && ((st >> 12) & 0x1) == 1).Select(p => p.Str("displayName") ?? "?").Distinct().ToList();
            if (active.Count > 0)
                items.Add(new SecurityItem { Category = "protection", Level = "Success", Title = Loc.T("security.av.ok"), Detail = string.Join(", ", active) });
            else if (products.Count > 0)
                items.Add(new SecurityItem { Category = "protection", Level = "Danger", Title = Loc.T("security.av.off"), Detail = string.Join(", ", products.Select(p => p.Str("displayName"))), Advice = Loc.T("security.av.offAdvice"), ActionId = "open:windowsdefender:", ActionLabel = Loc.T("security.openSecurity") });
            var defender = Wmi.First("SELECT AntivirusSignatureAge, RealTimeProtectionEnabled FROM MSFT_MpComputerStatus", @"root\Microsoft\Windows\Defender");
            if (defender?.Bool("RealTimeProtectionEnabled") == true && defender.Long("AntivirusSignatureAge") is { } age and > 7)
                items.Add(new SecurityItem { Category = "protection", Level = "Warning", Title = Loc.T("security.av.old", age), Advice = Loc.T("security.av.oldAdvice"), ActionId = "open:windowsdefender:", ActionLabel = Loc.T("security.openSecurity") });
        }
        catch (Exception ex) { Log.Warn("Security", "antivirus: " + ex.Message); }
    }

    private static void Firewall(List<SecurityItem> items)
    {
        try
        {
            var third = Wmi.Query("SELECT displayName, productState FROM FirewallProduct", @"root\SecurityCenter2")
                .Where(p => (((p.Long("productState") ?? 0) >> 12) & 0x1) == 1).Select(p => p.Str("displayName")).ToList();
            var off = new List<string>();
            foreach (var profile in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
            {
                var v = Registry.GetValue($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{profile}", "EnableFirewall", null);
                if (v is int i && i == 0) off.Add(Loc.T("security.fw." + profile));
            }
            if (off.Count > 0 && third.Count == 0)
                items.Add(new SecurityItem { Category = "protection", Level = "Danger", Title = Loc.T("security.fw.off"), Detail = string.Join(", ", off), Advice = Loc.T("security.fw.advice"), ActionId = "open:windowsdefender://network", ActionLabel = Loc.T("security.openSecurity") });
            else items.Add(new SecurityItem { Category = "protection", Level = "Success", Title = Loc.T("security.fw.ok"), Detail = third.Count > 0 ? string.Join(", ", third) : "" });
        }
        catch (Exception ex) { Log.Warn("Security", "firewall: " + ex.Message); }
    }

    private static void Uac(List<SecurityItem> items)
    {
        var lua = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1);
        if (lua is int v && v == 0)
            items.Add(new SecurityItem { Category = "setting", Level = "Danger", Title = Loc.T("security.uac.off"), Advice = Loc.T("security.uac.advice") });
    }

    private static readonly string[] SensitiveDomains = { "microsoft", "windowsupdate", "google", "bing", "steam", "epicgames", "nvidia", "amd", "paypal", "facebook", "discord", "riotgames", "battle.net", "ea.com" };

    private static void Hosts(List<SecurityItem> items)
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
            if (!File.Exists(path)) return;
            var entries = File.ReadAllLines(path).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0)
                .Select(l => Regex.Split(l, @"\s+")).Where(p => p.Length >= 2).SelectMany(p => p.Skip(1).Select(host => (ip: p[0], host)))
                .Where(e => !e.host.Equals("localhost", StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count == 0) return;
            var redirected = entries.Where(e => e.ip is not ("0.0.0.0" or "127.0.0.1" or "::1") && SensitiveDomains.Any(d => e.host.Contains(d, StringComparison.OrdinalIgnoreCase))).ToList();
            if (redirected.Count > 0)
                items.Add(new SecurityItem { Category = "suspicious", Level = "Danger", Title = Loc.T("security.hosts.redirect"), Detail = string.Join(", ", redirected.Take(5).Select(e => e.host + " → " + e.ip)), Advice = Loc.T("security.hosts.redirectAdvice"), FilePath = path });
            else
                items.Add(new SecurityItem { Category = "setting", Level = "Info", Title = Loc.T("security.hosts.entries", entries.Count), Detail = string.Join(", ", entries.Take(4).Select(e => e.host)), Advice = Loc.T("security.hosts.advice"), FilePath = path });
        }
        catch (Exception ex) { Log.Warn("Security", "hosts: " + ex.Message); }
    }

    private static void Proxy(List<SecurityItem> items)
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var enabled = Registry.GetValue(key, "ProxyEnable", 0) is int e && e == 1;
        var server = Registry.GetValue(key, "ProxyServer", null) as string;
        var pac = Registry.GetValue(key, "AutoConfigURL", null) as string;
        if (enabled || !string.IsNullOrWhiteSpace(pac))
            items.Add(new SecurityItem { Category = "setting", Level = "Warning", Title = Loc.T("security.proxy"), Detail = enabled ? server ?? "" : pac ?? "", Advice = Loc.T("security.proxy.advice"), ActionId = "open:ms-settings:network-proxy", ActionLabel = Loc.T("security.openProxy") });
    }

    private static bool InTempFolder(string? path) => path != null &&
        (path.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase));

    private static void StartupEntries(List<SecurityItem> items, IReadOnlyList<StartupEntry> startup)
    {
        foreach (var e in startup.Where(e => e.Enabled))
        {
            var name = e.DisplayName ?? e.Name;
            var path = e.FilePath;
            var known = KnownUnwanted.FirstOrDefault(k => Regex.IsMatch(name + " " + (path ?? "") + " " + (e.Publisher ?? ""), k.pattern, RegexOptions.IgnoreCase));
            if (known.pattern != null)
            {
                items.Add(new SecurityItem
                {
                    Category = known.cat, Level = known.cat == "suspicious" ? "Danger" : "Warning", Title = Loc.T("security.startup." + known.cat, name),
                    Detail = path ?? e.Command ?? "", Advice = Loc.T("security.startup." + known.cat + ".advice"), FilePath = path,
                    ActionId = "nav:pro:Startup", ActionLabel = Loc.T("security.openStartup"),
                });
                continue;
            }
            if (e.IsMicrosoft) continue;
            var unsigned = string.IsNullOrEmpty(e.Signer);
            var randomName = path != null && Regex.IsMatch(Path.GetFileNameWithoutExtension(path), @"^[a-z0-9]{10,}$", RegexOptions.IgnoreCase) && !Regex.IsMatch(Path.GetFileNameWithoutExtension(path), "[aeiou]{2}", RegexOptions.IgnoreCase);
            if (InTempFolder(path) || (unsigned && randomName))
                items.Add(new SecurityItem
                {
                    Category = "suspicious", Level = "Danger", Title = Loc.T("security.startup.temp", name), Detail = path ?? "",
                    Advice = Loc.T("security.startup.temp.advice"), FilePath = path, ActionId = "nav:pro:Startup", ActionLabel = Loc.T("security.openStartup"),
                });
            else if (unsigned && e.FileExists && path != null && path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase))
                items.Add(new SecurityItem
                {
                    Category = "suspicious", Level = "Warning", Title = Loc.T("security.startup.unsigned", name), Detail = path,
                    Advice = Loc.T("security.startup.unsigned.advice"), FilePath = path, ActionId = "nav:pro:Startup", ActionLabel = Loc.T("security.openStartup"),
                });
            else if (!e.FileExists && e.Kind is StartupKind.RunKey or StartupKind.ScheduledTask)
                items.Add(new SecurityItem
                {
                    Category = "setting", Level = "Info", Title = Loc.T("security.startup.missing", name), Detail = e.Command ?? "",
                    Advice = Loc.T("security.startup.missing.advice"), ActionId = "nav:pro:Startup", ActionLabel = Loc.T("security.openStartup"),
                });
        }
        var slowing = startup.Count(e => e.Enabled && e.Classification is StartupClassification.Optional && e.Kind is StartupKind.RunKey or StartupKind.StartupFolder);
        if (slowing >= 4)
            items.Add(new SecurityItem { Category = "slowing", Level = "Info", Title = Loc.T("security.startup.many", slowing), Advice = Loc.T("security.startup.many.advice"), ActionId = "nav:pro:Startup", ActionLabel = Loc.T("security.openStartup") });
    }

    private static void RunningProcesses(List<SecurityItem> items)
    {
        try
        {
            foreach (var p in System.Diagnostics.Process.GetProcesses())
            {
                using (p)
                {
                    string name;
                    try { name = p.ProcessName; } catch { continue; }
                    var known = KnownUnwanted.FirstOrDefault(k => Regex.IsMatch(name, k.pattern, RegexOptions.IgnoreCase));
                    if (known.pattern == null || items.Any(i => i.Title.Contains(name, StringComparison.OrdinalIgnoreCase))) continue;
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { /* other user / elevated */ }
                    items.Add(new SecurityItem
                    {
                        Category = known.cat, Level = known.cat == "suspicious" ? "Danger" : "Warning", Title = Loc.T("security.process." + known.cat, name),
                        Detail = path ?? "", Advice = Loc.T("security.startup." + known.cat + ".advice"), FilePath = path,
                    });
                }
            }
        }
        catch (Exception ex) { Log.Warn("Security", "processes: " + ex.Message); }
    }
}
