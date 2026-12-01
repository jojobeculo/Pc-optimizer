using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FrameCore.Core;
using FrameCore.Core.Localization;
using FrameCore.UI.ViewModels;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// Automated UI walk-through used by CI on a disposable Windows runner (<c>FrameCore.exe --ui-tour &lt;dir&gt;</c>):
/// visits every page, saves a PNG of each, records WPF binding errors, timings, memory and idle CPU, dumps the
/// detected hardware profile, then exits. Nothing is applied: dialogs are headless and elevation is declined.
/// </summary>
public static class UiTour
{
    private sealed class BindingErrorListener : TraceListener
    {
        public readonly List<string> Errors = new();
        private string _pending = "";
        public override void Write(string? message) => _pending += message;
        public override void WriteLine(string? message)
        {
            var line = (_pending + message).Trim();
            _pending = "";
            if (line.Length > 0) lock (Errors) if (Errors.Count < 500) Errors.Add(line);
        }
    }

    private static BindingErrorListener? _listener;

    /// <summary>Must be called before any window is created.</summary>
    public static void AttachBindingListener()
    {
        PresentationTraceSources.Refresh();
        _listener = new BindingErrorListener();
        PresentationTraceSources.DataBindingSource.Listeners.Add(_listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
    }

    public static async Task RunAsync(string dir, ShellViewModel shell, Window window, Stopwatch sinceStart)
    {
        Directory.CreateDirectory(dir);
        var report = new Dictionary<string, object?>
        {
            ["version"] = AppInfo.Version,
            ["os"] = Environment.OSVersion.VersionString,
            ["elevated"] = AppInfo.IsElevated,
            ["firstWindowMs"] = sinceStart.ElapsedMilliseconds,
        };
        var pages = new List<Dictionary<string, object?>>();
        try
        {
            var sw = Stopwatch.StartNew();
            await shell.StartupAsync();
            report["diagnosticMs"] = sw.ElapsedMilliseconds;
            report["readyMs"] = sinceStart.ElapsedMilliseconds;
            DumpJson(Path.Combine(dir, "profile.json"), shell.Diagnostic?.Profile);
            DumpJson(Path.Combine(dir, "findings.json"), shell.Diagnostic?.Findings.Select(f => new { f.Id, f.Category, f.Severity, f.Title, f.Detail, f.Recommendation, f.Context }));
            if (shell.Diagnostic is { } d0)
            {
                // The diagnostic report a user would share (anonymised, as by default).
                try
                {
                    File.WriteAllText(Path.Combine(dir, "diagnostic-report.html"), Services.ReportService.BuildHtml(d0, shell.Services.Journal, anonymize: true));
                    File.WriteAllText(Path.Combine(dir, "diagnostic-report.json"), Services.ReportService.BuildJson(d0, shell.Services.Journal, anonymize: true));
                }
                catch (Exception ex) { report["reportError"] = ex.ToString(); }
                report["evaluationStatus"] = d0.Evaluations.GroupBy(e => e.Status.ToString()).ToDictionary(g => g.Key, g => g.Count());
                report["unreadableStates"] = d0.Evaluations.SelectMany(e => e.ActionStates.Where(a => !a.Readable).Select(a => e.Tweak.Id + ": " + a.Error)).Distinct().ToList();
            }
            DumpJson(Path.Combine(dir, "evaluations.json"), shell.Diagnostic?.Evaluations.Select(e => new { e.Tweak.Id, Status = e.Status.ToString(), e.Compatible, e.IncompatibilityReasons, Current = e.CurrentSummary, e.NeedsElevation }));

            var a11y = new List<string>();
            var focusCounts = new Dictionary<string, int>();
            foreach (var nav in shell.Navigation.Where(n => !n.IsHeader).Select(n => n.Key).ToList())
            {
                pages.Add(await Visit(shell, window, dir, nav, () => shell.CurrentKey = nav, scrollShots: 3));
                a11y.AddRange(AccessibilityAudit(window, nav));
                focusCounts[nav] = await KeyboardWalk(window);
            }
            report["accessibilityIssues"] = a11y.Distinct().ToList();
            report["manualDrivers"] = shell.Drivers.ManualDrivers.Select(m => $"{m.Title}: {m.Device} [{m.State}] {m.Installed} → {m.Where} ({m.Url})").ToList();
            report["keyboardFocusStops"] = focusCounts;

            foreach (var cat in shell.Pro.Categories.Select(c => c.Key).ToList())
                pages.Add(await Visit(shell, window, dir, "pro-" + cat, () => { shell.CurrentKey = "pro"; shell.Pro.SelectedCategory = cat; }, scrollShots: 2));

            foreach (var section in new[] { "overview", "processes", "cpu", "gpu", "ram", "board", "storage", "display", "network", "windows", "quality" })
                pages.Add(await Visit(shell, window, dir, "hardware-" + section, () => { shell.CurrentKey = "hardware"; shell.Hardware.Section = section; }, scrollShots: 2));
            // Command centre: every instrument opened large, the boot range, a selected core and an expanded process.
            foreach (var (section, key) in new[] { ("cpu", "cpu.clock"), ("cpu", "cpu.temp"), ("cpu", "cpu.power"), ("gpu", "gpu.vram"), ("overview", "ov.net") })
                pages.Add(await Visit(shell, window, dir, "cc-" + key.Replace('.', '-'), () =>
                {
                    shell.CurrentKey = "hardware"; shell.Hardware.Section = section;
                    var list = section == "overview" ? shell.Hardware.Overview : section == "gpu" ? shell.Hardware.GpuInstruments : shell.Hardware.CpuInstruments;
                    shell.Hardware.SelectInstrumentCommand.Execute(list.First(i => i.Key == key));
                }, scrollShots: 1));
            pages.Add(await Visit(shell, window, dir, "cc-boot-range", () => { shell.CurrentKey = "hardware"; shell.Hardware.Section = "overview"; shell.Hardware.Range = "boot"; }, scrollShots: 1));
            pages.Add(await Visit(shell, window, dir, "cc-core", () =>
            {
                shell.CurrentKey = "hardware"; shell.Hardware.Range = "10m"; shell.Hardware.Section = "cpu";
                if (shell.Hardware.Cores.Count > 0) shell.Hardware.SelectCoreCommand.Execute(shell.Hardware.Cores[0]);
            }, scrollShots: 2));
            pages.Add(await Visit(shell, window, dir, "cc-process-open", () =>
            {
                shell.CurrentKey = "hardware"; shell.Hardware.Section = "processes";
                if (shell.Hardware.Apps.FirstOrDefault() is { } row) row.IsExpanded = true;
            }, scrollShots: 1));
            report["processes"] = shell.Activity.Processes.Count;
            report["processSample"] = shell.Activity.Processes.OrderByDescending(p => p.MemoryBytes).Take(8)
                .Select(p => $"{p.Title} pid={p.Pid} cpu={p.CpuPercent:0.0}% mem={p.MemoryBytes / 1048576}MB io={p.IoBytesPerSec / 1024:0}KB/s gpu={p.GpuPercent:0} win={p.HasWindow} started={p.StartedLocal:t}").ToList();
            report["gamesInstalled"] = shell.GameCenter.Library.Select(g => $"{g.Launcher}: {g.Name}").ToList();

            foreach (var level in new[] { "Balanced", "Performance", "Maximum", "Extreme" })
                pages.Add(await Visit(shell, window, dir, "plan-" + level, () => { shell.CurrentKey = "optimization"; shell.Optimization.PrepareCommand.Execute(level); }, scrollShots: 3));

            foreach (var section in new[] { "quick", "lab", "ingame" })
                pages.Add(await Visit(shell, window, dir, "bench-" + section, () => { shell.CurrentKey = "benchmark"; shell.Benchmark.Section = section; }, scrollShots: 2));

            // 2.3: PC health page, every section, with this VM's real data.
            shell.CurrentKey = "health";
            await shell.HealthPage.RefreshAsync();
            foreach (var section in new[] { "summary", "problems", "storage", "security", "upgrade" })
                pages.Add(await Visit(shell, window, dir, "health-" + section, () => { shell.CurrentKey = "health"; shell.HealthPage.Section = section; }, scrollShots: 2));
            try { report["pdfReport"] = await shell.HealthPage.ExportPdfToAsync(Path.Combine(dir, "FrameCore-rapport.pdf")); }
            catch (Exception ex) { report["pdfReportError"] = ex.ToString(); }
            report["health"] = new Dictionary<string, object?>
            {
                ["status"] = shell.HealthPage.Status, ["power"] = Finite(shell.HealthPage.PowerScore), ["condition"] = Finite(shell.HealthPage.HealthScore),
                ["scores"] = shell.HealthPage.Scores.Select(c => $"{c.Name}: {c.Health} · {c.RankText} · {c.TierText}").ToList(),
                ["problems"] = shell.HealthPage.Problems.Select(p => $"[{p.Level}] {p.Title} ×{p.Count}").ToList(),
                ["disks"] = shell.HealthPage.Disks.Select(d => $"{d.Name}: {d.HealthText} · {d.WearText} · {d.LinkText}").ToList(),
                ["security"] = shell.HealthPage.Security.Select(x => $"[{x.Level}] {x.Title}").ToList(),
                ["upgrades"] = shell.HealthPage.Upgrades.Select(u => $"{u.Rank}. {u.Title}").ToList(),
            };

            // Drivers to install yourself: the VM only has Microsoft devices (nothing to show), so the list a typical
            // gaming PC would get is built for one capture (nothing is read from or written to this machine), then restored.
            {
                var real = shell.Drivers.ManualDrivers.ToList();
                var today = DateTime.Today;
                var sample = new List<DriverManager.DriverEntry>
                {
                    new() { DeviceName = "NVIDIA GeForce RTX 4070", Category = "Gpu", Provider = "NVIDIA", Manufacturer = "NVIDIA", Version = "32.0.15.6094", Date = today.AddDays(-420), HardwareId = "PCI\\VEN_10DE&DEV_2786" },
                    new() { DeviceName = "Realtek Gaming 2.5GbE Family Controller", Category = "Ethernet", Provider = "Microsoft", Manufacturer = "Realtek", Version = "10.0.26100.1", Date = new DateTime(2006, 6, 21), HardwareId = "PCI\\VEN_10EC&DEV_8125" },
                    new() { DeviceName = "Realtek USB Audio", Category = "Audio", Provider = "Realtek Semiconductor Corp.", Manufacturer = "Realtek", Version = "6.3.9600.2355", Date = today.AddDays(-250), HardwareId = "USB\\VID_0BDA&PID_4014" },
                    new() { DeviceName = "Intel(R) Wi-Fi 6E AX210 160MHz", Category = "WiFi", Provider = "Intel", Manufacturer = "Intel Corporation", Version = "23.60.0.10", Date = today.AddDays(-60), HardwareId = "PCI\\VEN_8086&DEV_2725" },
                };
                var pc = new Core.Hardware.MachineProfile
                {
                    Cpu = new Core.Hardware.CpuInfo { Vendor = Core.Hardware.CpuVendor.Amd, Name = "AMD Ryzen 5 7600 6-Core Processor" },
                    Board = new Core.Hardware.BoardInfo { Manufacturer = "Micro-Star International Co., Ltd.", Product = "MAG B650 TOMAHAWK WIFI (MS-7D75)" },
                };
                shell.Drivers.SetManual(ViewModels.DriverGuide.Build(sample, pc));
                report["manualDriversDemo"] = shell.Drivers.ManualDrivers.Select(m => $"{m.Title}: {m.Device} [{m.State}] {m.StateText} → {m.Where} | {string.Join(" / ", m.Steps)}").ToList();
                pages.Add(await Visit(shell, window, dir, "drivers-manual-demo", () => shell.CurrentKey = "drivers", scrollShots: 2));
                shell.Drivers.SetManual(real);
            }

            // "Potential gain" on Home: the VM is balanced for what FrameCore can measure (nothing to advise), so the list an
            // older gaming PC gets (GTX 1660 SUPER with a Ryzen 7 5800X3D, 16 GB in one stick without XMP, Windows on a hard
            // disk) is computed by the same code for the captures; the real list is put back afterwards.
            {
                var realUpgrades = shell.HealthPage.Upgrades.ToList();
                var older = new Core.Hardware.MachineProfile
                {
                    Cpu = new Core.Hardware.CpuInfo { Vendor = Core.Hardware.CpuVendor.Amd, Name = "AMD Ryzen 7 5800X3D 8-Core Processor", Socket = "AM4" },
                    Gpus = { new Core.Hardware.GpuInfo { Name = "NVIDIA GeForce GTX 1660 SUPER", DedicatedVramBytes = 6L << 30 } },
                    Memory = new Core.Hardware.MemoryInfo
                    {
                        TotalBytes = 16L << 30, Channels = Core.Hardware.ChannelMode.Single, Xmp = Core.Hardware.XmpState.LikelyDisabled,
                        Modules = { new Core.Hardware.MemoryModule { CapacityBytes = 16L << 30, Type = "DDR4", ConfiguredSpeedMts = 2133, RatedSpeedMts = 3200 } },
                    },
                    Storage = { new Core.Hardware.StorageDevice { FriendlyName = "ST1000DM010", IsSystemDisk = true, Media = Core.Hardware.MediaKind.Hdd } },
                };
                var advice = Services.PcHealthService.Upgrades(older, shell.Services.Games, new Services.HealthSummary(),
                    Array.Empty<BenchmarkManager.Detective.StabilityEvent>(), Array.Empty<Services.Incident>(), Array.Empty<StorageManager.NvmeLink>(), null);
                shell.HealthPage.Upgrades.Clear();
                foreach (var demoAdvice in advice) shell.HealthPage.Upgrades.Add(demoAdvice);
                report["gainsDemo"] = advice.Select(adv => $"{adv.Rank}. {adv.Title} [{adv.ImpactKey}{(adv.Bottleneck ? ", bottleneck" : "")}] {string.Join(" ; ", adv.Products.Select(pr => pr.Name + " " + pr.Price))}").ToList();
                shell.CurrentKey = "home";
                await Settle();
                await shell.Home.OpenGainsCommand.ExecuteAsync(null);
                pages.Add(await Visit(shell, window, dir, "home-gains", () => { }, scrollShots: 1));
                if (advice.Count > 1)
                {
                    shell.Home.SelectGainCommand.Execute(advice.FirstOrDefault(adv => adv.Products.Count > 0) ?? advice[1]);
                    pages.Add(await Visit(shell, window, dir, "home-gains-product", () => { }, scrollShots: 1));
                }
                shell.Home.CloseGainsCommand.Execute(null);
                shell.HealthPage.Upgrades.Clear();
                foreach (var kept in realUpgrades) shell.HealthPage.Upgrades.Add(kept);
            }

            // CPU overclocking guide: the test VM has a server CPU (no guide), so a desktop Ryzen 5 7600 profile is shown
            // for the screenshots only (nothing is read from or written to this machine), then the real profile is restored.
            {
                var guide = shell.Overclock.CpuGuide;
                var demo = new Core.Hardware.MachineProfile
                {
                    Cpu = new Core.Hardware.CpuInfo { Vendor = Core.Hardware.CpuVendor.Amd, Name = "AMD Ryzen 5 7600 6-Core Processor" },
                    Board = new Core.Hardware.BoardInfo { Manufacturer = "Micro-Star International Co., Ltd." },
                };
                guide.Brand = null;
                guide.OnProfile(demo);
                var (realName, realSpecs) = (shell.Overclock.CpuName, shell.Overclock.CpuSpecs);
                shell.Overclock.CpuName = demo.Cpu.Name; shell.Overclock.CpuSpecs = "6 cœurs · 12 threads · jusqu'à 5,1 GHz";
                foreach (var (level, brand) in new[] { ("Light", "msi"), ("High", "msi"), ("High", "asus"), ("Moderate", "gigabyte"), ("High", "asrock") })
                {
                    guide.Level = level;
                    guide.Brand = guide.Brands.First(b => b.Id == brand);
                    if (level == "High") guide.SelectStepCommand.Execute(guide.Steps.FirstOrDefault(x => x.SettingId == "co"));
                    pages.Add(await Visit(shell, window, dir, $"oc-cpu-guide-{level}-{brand}", () => { shell.CurrentKey = "overclock"; shell.Overclock.Section = "cpu"; shell.Overclock.CpuPage = 2; }, scrollShots: 2));
                }
                // The guided path, page by page, then the graphics card tab.
                guide.Level = "Moderate";
                guide.Brand = guide.Brands.First(b => b.Id == "msi");
                foreach (var page in new[] { 1, 3, 4 })
                    pages.Add(await Visit(shell, window, dir, $"oc-cpu-page{page}", () => { shell.CurrentKey = "overclock"; shell.Overclock.Section = "cpu"; shell.Overclock.CpuPage = page; }, scrollShots: 1));
                pages.Add(await Visit(shell, window, dir, "oc-gpu", () => { shell.CurrentKey = "overclock"; shell.Overclock.Section = "gpu"; }, scrollShots: 2));
                shell.Overclock.Section = "cpu"; shell.Overclock.CpuPage = 1;
                (shell.Overclock.CpuName, shell.Overclock.CpuSpecs) = (realName, realSpecs);
                report["cpuGuideDemo"] = new Dictionary<string, object?>
                {
                    ["family"] = guide.FamilyTitle, ["steps"] = guide.Steps.Select(x => $"{x.Label} = {x.Value} [{x.Path}]").ToList(),
                    ["screen"] = guide.Screen?.Breadcrumb, ["highlight"] = guide.Screen?.Rows.FirstOrDefault(r => r.Highlight)?.Label,
                };
                guide.Brand = null;
                if (shell.Diagnostic != null) guide.OnProfile(shell.Diagnostic.Profile);
            }

            shell.CurrentKey = "games";
            await WaitUntil(() => shell.Games.Ready, TimeSpan.FromSeconds(60));
            // "Explore the games" from the top of the page: the page must glide down to the list by itself.
            shell.Games.ShowExplorer = false;
            await Settle();
            FindPageScroller(window)?.ScrollToTop();
            await Settle();
            shell.Games.ToggleExplorerCommand.Execute(null);
            await Task.Delay(900);
            await Settle();
            report["explorerAutoScroll"] = FindPageScroller(window)?.VerticalOffset;
            Save(window, Path.Combine(dir, "games-explorer-opened.png"));
            shell.Games.Selected = shell.Games.Rows.FirstOrDefault();
            pages.Add(await Visit(shell, window, dir, "games-explorer", () => { }, scrollShots: 3));
            report["gamesEstimated"] = shell.Games.Rows.Count(r => r.Estimate.Fps != null);
            report["gamesShowcase"] = shell.Games.Showcase.Select(r => $"{r.Name}: {r.FpsText} ({r.RangeText}) {r.LimiterText} / {r.ConfidenceText} / {r.BasisText}").ToList();

            // Cities: Skylines II page with a simulated inventory and session on the reference PC
            // (Ryzen 7 5700X, RTX 4060 8 GB, 16 GB DDR4-3200, ~200 mods): nothing is changed on this machine.
            {
                var cs = shell.Cities2;
                shell.CurrentKey = "cities2";
                await Settle();
                cs.Simulated = new FrameCore.BenchmarkManager.Cities2.Cs2Machine
                {
                    CpuName = "AMD Ryzen 7 5700X 8-Core Processor", RamGb = 16, RamSpeedMts = 3200, DualChannel = true, RamSticks = 2, RamSlots = 4,
                    GpuName = "NVIDIA GeForce RTX 4060", VramGb = 8, Nvidia = true, ScreenHeight = 1080, RefreshHz = 144, BoardBrand = "Gigabyte Technology Co., Ltd.",
                };
                var rnd = new Random(7);
                var mods = Enumerable.Range(1, 198).Select(i => new FrameCore.BenchmarkManager.Cities2.Cs2Mod
                {
                    Id = (70000 + i * 37).ToString(), Name = i % 3 == 0 ? $"#{70000 + i * 37}" : (i % 2 == 0 ? "AssetPack" : "CodeMod") + i,
                    SizeBytes = (long)(rnd.NextDouble() * rnd.NextDouble() * 900_000_000), HasCode = i % 2 == 1, HasAssets = i % 2 == 0 || i % 5 == 0,
                    DuplicateVersions = i % 17 == 0 ? 2 : 0,
                }).OrderByDescending(m => m.SizeBytes).ToList();
                var inv = new FrameCore.BenchmarkManager.Cities2.Cs2Inventory
                {
                    Install = new FrameCore.BenchmarkManager.Cities2.Cs2Install { GameDir = @"C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II", ExePath = @"C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II\Cities2.exe", Platform = "Steam", Version = "1.2.5", UserDataExists = true },
                    Mods = mods,
                    Saves = 23, SavesBytes = 3_400_000_000, SettingsModified = DateTime.Now.AddDays(-1), Exceptions = 1240,
                    LogIssues = new()
                    {
                        new() { Source = mods[1].Name, ModId = mods[1].Id, Count = 812, Sample = "NullReferenceException: Object reference not set to an instance of an object" },
                        new() { Source = mods[4].Name, ModId = mods[4].Id, Count = 301, Sample = "InvalidOperationException: Sequence contains no elements" },
                        new() { Source = "game", Count = 127, Sample = "IndexOutOfRangeException: Index was outside the bounds of the array." },
                    },
                };
                cs.ShowInventory(inv);
                var session = new FrameCore.BenchmarkManager.Cities2.Cs2Session { RamTotalGb = 15.9, VramTotalGb = 8, NewExceptions = 140, AverageFps = 15.2, Low1Fps = 6.8, Seconds = 60 };
                for (var i = 0; i < 60; i++)
                    session.Samples.Add(new FrameCore.BenchmarkManager.Cities2.Cs2Sample
                    {
                        RamUsedPercent = 91 + rnd.NextDouble() * 6, PageReadsPerSec = 250 + rnd.NextDouble() * 1400 * (i % 9 == 0 ? 2.5 : 1), CpuMaxCore = 78 + rnd.NextDouble() * 18,
                        CpuTotal = 38 + rnd.NextDouble() * 10, GpuUtil = 52 + rnd.NextDouble() * 20, VramUsedGb = 6.9 + rnd.NextDouble() * 0.8, CommitGb = 21 + rnd.NextDouble() * 2,
                    });
                session.FpsPerSecond = Enumerable.Range(0, 60).Select(i => Math.Round(15.5 + 3 * Math.Sin(i / 4.0) + rnd.NextDouble() * 2 - (i % 9 == 0 ? 9 : 0), 1)).ToList();
                session.Stutters = 23; session.StuttersDuringPaging = 78;
                session.Bottlenecks = FrameCore.BenchmarkManager.Cities2.Cs2SessionAnalyzer.Analyze(session);
                cs.ShowSession(session);
                pages.Add(await Visit(shell, window, dir, "flow-cities2-demo", () => { }, scrollShots: 7));
                cs.PresetStyle = "fluid";
                pages.Add(await Visit(shell, window, dir, "flow-cities2-fluid", () => { }, scrollShots: 1));
                pages.Add(await Visit(shell, window, dir, "flow-home-cs2", () => shell.CurrentKey = "home", scrollShots: 1));
                report["cities2Demo"] = new Dictionary<string, object?>
                {
                    ["verdict"] = cs.VerdictTitle, ["bottlenecks"] = session.Bottlenecks.Select(b => $"{b.Kind} {b.Score:0}").ToList(),
                    ["actions"] = cs.Actions.Select(a => $"{a.Key}: {a.State} selected={a.IsSelected}").ToList(),
                    ["advice"] = cs.Advice.Select(a => $"[{a.ImpactText}] {a.Title}").ToList(),
                    ["presetRows"] = cs.PresetRows.Count, ["screens"] = cs.GameScreens.Count, ["mods"] = cs.Mods.Count, ["issues"] = cs.Issues.Count,
                };
                cs.Simulated = null;
                cs.PresetStyle = "quality";
                await cs.ScanAsync(); // back to this machine's real inventory
            }

            // 2.3 overlay: shown with every value for a few seconds, pictured, then closed (settings left as they were).
            try { await shell.Overlay.CaptureForTourAsync(Path.Combine(dir, "overlay.png")); report["overlay"] = File.Exists(Path.Combine(dir, "overlay.png")); }
            catch (Exception ex) { report["overlayError"] = ex.ToString(); }

            // 2.3.1 opening animation: three exact moments (frames arriving, woven mark, frames flying apart).
            if (window is MainWindow mw)
            {
                try
                {
                    var splash = mw.ShowSplashFrame(0.42, 0);
                    await Task.Delay(400); Save(window, Path.Combine(dir, "splash-1-arrive.png"));
                    splash.Intro = 1; await Task.Delay(300); Save(window, Path.Combine(dir, "splash-2-logo.png"));
                    splash.Exit = 0.42; await Task.Delay(300); Save(window, Path.Combine(dir, "splash-3-open.png"));
                    mw.HideSplash(splash);
                    report["splash"] = true;
                }
                catch (Exception ex) { report["splashError"] = ex.ToString(); }
            }

            // Windows start-up time (read only): what Windows recorded, with or without administrator rights.
            await WaitUntil(() => shell.Diagnostic?.StartupTask.IsCompleted ?? true, TimeSpan.FromSeconds(60));
            await Settle();
            shell.CurrentKey = "home"; shell.Navigate("pro:startup");
            await Settle();
            await WaitUntil(() => !shell.Pro.BootLoading, TimeSpan.FromSeconds(30));
            pages.Add(await Visit(shell, window, dir, "pro-startup-boot", () => { }, scrollShots: 2));
            var boot = shell.Diagnostic?.Boot;
            report["bootHistory"] = new Dictionary<string, object?>
            {
                ["selectedCategory"] = shell.Pro.SelectedCategory,
                ["boots"] = boot?.Boots.Count, ["culprits"] = boot?.Culprits.Count, ["accessDenied"] = boot?.AccessDenied,
                ["unavailable"] = boot?.Unavailable, ["error"] = boot?.Error,
                ["recentMedianSeconds"] = boot?.RecentMedianMainPath(),
                ["shownRows"] = shell.Pro.BootRuns.Count, ["needsRightsButton"] = shell.Pro.BootNeedsRights,
                ["summary"] = shell.Pro.BootSummary, ["status"] = shell.Pro.BootStatus,
            };

            // User-like flows. They change system settings, so they only run on a disposable CI machine.
            if (Environment.GetEnvironmentVariable("FRAMECORE_DISPOSABLE_VM") == "1")
            {
                Dialogs.AutoConfirm = true;
                report["workerRoundTrip"] = await Task.Run(() => WorkerRoundTrip(shell));

                // Detective: the real investigation on this VM (kernel trace, processes, network, logs).
                {
                    var flowDet = Stopwatch.StartNew();
                    shell.CurrentKey = "detective";
                    var rep = await shell.DetectivePage.RunAsync(false, Core.Models.ProfileLevel.Maximum);
                    report["detective"] = rep == null ? "failed" : new Dictionary<string, object?>
                    {
                        ["seconds"] = flowDet.Elapsed.TotalSeconds,
                        ["findings"] = rep.Findings.Select(f => $"{f.Severity} [{f.Area}] {f.Title} | {f.Evidence}").ToList(),
                        ["latencyError"] = rep.Latency?.Error,
                        ["maxDpcMs"] = rep.Latency?.MaxDpcMs, ["maxIsrMs"] = rep.Latency?.MaxIsrMs, ["dpcCount"] = rep.Latency?.DpcCount,
                        ["topDrivers"] = rep.Latency?.Drivers.Take(6).Select(d => $"{d.Driver} ({d.Component}) max {d.MaxMs:0.000} ms, {d.Count} calls").ToList(),
                        ["processes"] = rep.Processes.Sum(p => p.Instances),
                        ["tiers"] = rep.Processes.GroupBy(p => p.Tier).ToDictionary(g => g.Key.ToString(), g => g.Sum(p => p.Instances)),
                        ["topWakeups"] = rep.Processes.OrderByDescending(p => p.WakeupsPerSec).Take(8).Select(p => $"{p.Name} x{p.Instances} {p.Tier} {p.WakeupsPerSec:0}/s {p.CpuPercent:0.00}%").ToList(),
                        ["gatewayPing"] = rep.Network?.Gateway?.AvgMs, ["internetPing"] = rep.Network?.Internet?.AvgMs,
                        ["stabilityEvents"] = rep.Stability.Count,
                    };
                    pages.Add(await Visit(shell, window, dir, "flow-detective-report", () => shell.CurrentKey = "detective", scrollShots: 6));
                    shell.DetectivePage.TierFilter = "LowValue";
                    pages.Add(await Visit(shell, window, dir, "flow-detective-lowvalue", () => { }, scrollShots: 0));
                    shell.DetectivePage.TierFilter = "all";
                }
                var flow = Stopwatch.StartNew();
                shell.CurrentKey = "benchmark"; shell.Benchmark.Section = "quick";
                shell.Benchmark.Quick.Mode = "express";
                await shell.Benchmark.Quick.RunFromTourAsync();
                report["flowQuickBenchMs"] = flow.ElapsedMilliseconds;
                pages.Add(await Visit(shell, window, dir, "flow-quickbench-result", () => { }, scrollShots: 3));
                report["quickBenchMetrics"] = shell.Benchmark.Quick.Metrics.Select(m => $"{m.Name}: {m.Value} {m.Unit} [{m.Spread}]").ToList();
                report["quickBenchThrottle"] = shell.Benchmark.Quick.ThrottleText;

                flow.Restart();
                shell.CurrentKey = "optimization";
                shell.Optimization.PrepareCommand.Execute("Balanced");
                await Settle();
                shell.Optimization.MeasureBeforeAfter = true;
                await shell.Optimization.ApplyCommand.ExecuteAsync(null);
                report["flowApplyMs"] = flow.ElapsedMilliseconds;
                report["applyResult"] = shell.Optimization.ResultText;
                report["applyVerification"] = shell.Optimization.VerificationText;
                report["applyPerformance"] = shell.Optimization.PerformanceText;
                report["applyLines"] = shell.Optimization.ResultLines.ToList();
                pages.Add(await Visit(shell, window, dir, "flow-apply-outcome", () => { }, scrollShots: 4));

                // Shareable before/after comparison of the two measurements taken around the application.
                var quick = shell.Benchmark.Quick;
                quick.Load();
                if (quick.History.Count >= 2) { quick.CompareAfter = quick.History[0]; quick.CompareBefore = quick.History[1]; }
                report["comparisonExported"] = quick.ExportComparisonTo(Path.Combine(dir, "comparison.html"));
                // Graphical results: one measurement and one comparison line opened, as a user clicking them.
                if (quick.History.Count > 0) quick.Show(quick.History[0].Result);
                if (quick.Metrics.FirstOrDefault(m => m.HasSamples) is { } open) quick.ToggleRowCommand.Execute(open);
                if (quick.Comparison.FirstOrDefault() is { } openCmp) quick.ToggleComparisonCommand.Execute(openCmp);
                pages.Add(await Visit(shell, window, dir, "flow-bench-graphical", () => { shell.CurrentKey = "benchmark"; shell.Benchmark.Section = "quick"; }, scrollShots: 5));
                report["benchGraphical"] = new Dictionary<string, object?>
                {
                    ["components"] = quick.Components.Select(c => $"{c.Name}: {c.Value} {c.Unit} · {c.Trend}").ToList(),
                    ["expandedRow"] = quick.Metrics.FirstOrDefault(m => m.IsExpanded)?.Name,
                    ["explained"] = quick.Metrics.Count(m => m.HasWhat) + "/" + quick.Metrics.Count,
                    ["chartBars"] = quick.ChartBars.Count,
                    ["comparisonSummary"] = quick.ComparisonSummary,
                };

                shell.Games.Ready = false;
                pages.Add(await Visit(shell, window, dir, "flow-games-after", () => shell.CurrentKey = "games", scrollShots: 2));
                await WaitUntil(() => shell.Games.Ready, TimeSpan.FromSeconds(60));
                pages.Add(await Visit(shell, window, dir, "flow-games-after-loaded", () => { }, scrollShots: 2));
                report["gamesShowcaseAfter"] = shell.Games.Showcase.Select(r => $"{r.Name}: {r.FpsText} -> {r.AfterText} ({r.GainText}) {r.GainReason}").ToList();

                // Pro mode: one optimisation applied with its own button, then its whole category restored.
                var single = shell.Diagnostic!.Evaluations.FirstOrDefault(e => e.Compatible && e.Tweak.Reversible && e.Status == Core.Models.TweakStatus.NotApplied
                    && e.Tweak.Restart == Core.Models.RestartRequirement.None && e.Tweak.Confidence is Core.Models.Confidence.Confirmed or Core.Models.Confidence.Probable);
                if (single != null)
                {
                    shell.CurrentKey = "pro"; shell.Pro.SelectedCategory = single.Tweak.Category;
                    await Settle();
                    var row = shell.Pro.Rows.FirstOrDefault(r => r.Tweak.Id == single.Tweak.Id);
                    var proFlow = new Dictionary<string, object?> { ["tweak"] = single.Tweak.Id, ["rowFound"] = row != null, ["canApplyBefore"] = row?.CanApply };
                    if (row != null)
                    {
                        await row.ApplyCommand.ExecuteAsync(null);
                        await WaitUntil(() => shell.Pro.Rows.FirstOrDefault(r => r.Tweak.Id == single.Tweak.Id)?.Status == Core.Models.TweakStatus.Applied, TimeSpan.FromSeconds(20));
                        var after = shell.Pro.Rows.FirstOrDefault(r => r.Tweak.Id == single.Tweak.Id);
                        proFlow["statusAfterApply"] = after?.Status.ToString();
                        proFlow["canRestoreAfterApply"] = after?.CanRestore;
                        pages.Add(await Visit(shell, window, dir, "flow-pro-single", () => { }, scrollShots: 1));
                        await shell.Pro.RestoreCategoryCommand.ExecuteAsync(single.Tweak.Category);
                        await WaitUntil(() => shell.Pro.Rows.FirstOrDefault(r => r.Tweak.Id == single.Tweak.Id)?.Status == Core.Models.TweakStatus.NotApplied, TimeSpan.FromSeconds(20));
                        proFlow["statusAfterCategoryRestore"] = shell.Pro.Rows.FirstOrDefault(r => r.Tweak.Id == single.Tweak.Id)?.Status.ToString();
                        proFlow["activeAfterCategoryRestore"] = shell.Services.Engine.ActiveChangeSets(single.Tweak.Id).Count();
                    }
                    report["flowProSingle"] = proFlow;
                }

                // Graphics adapter per application: set for a real executable, check it is listed, give it back to Windows.
                var exe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                var gpuFlow = new Dictionary<string, object?> { ["exe"] = exe };
                shell.CurrentKey = "pro"; shell.Pro.SelectedCategory = "Gpu";
                gpuFlow["set"] = await shell.Pro.SetGpuPrefAsync(exe, GpuManager.GpuPreference.HighPerformance);
                gpuFlow["listed"] = shell.Pro.GpuPrefs.Any(p => string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase) && p.Preference == GpuManager.GpuPreference.HighPerformance);
                pages.Add(await Visit(shell, window, dir, "flow-gpu-preference", () => { }, scrollShots: 1));
                var entryPref = shell.Pro.GpuPrefs.FirstOrDefault(p => string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase));
                if (entryPref != null) await shell.Pro.ResetGpuPrefCommand.ExecuteAsync(entryPref);
                gpuFlow["removedAfterReset"] = !shell.Pro.GpuPrefs.Any(p => string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase));
                report["flowGpuPreference"] = gpuFlow;

                // Startup manager: disable then re-enable one entry that the user is allowed to toggle.
                await WaitUntil(() => shell.Diagnostic!.StartupTask.IsCompleted, TimeSpan.FromSeconds(60));
                await Settle();
                var entry = shell.Pro.StartupRows.FirstOrDefault(r => r.CanToggle && r.Enabled);
                var startupFlow = new Dictionary<string, object?> { ["entries"] = shell.Pro.StartupRows.Count, ["toggleable"] = shell.Pro.StartupRows.Count(r => r.CanToggle) };
                if (entry != null)
                {
                    startupFlow["name"] = entry.Name;
                    await entry.DisableCommand.ExecuteAsync(null);
                    startupFlow["enabledAfterDisable"] = entry.Enabled;
                    await entry.EnableCommand.ExecuteAsync(null);
                    startupFlow["enabledAfterEnable"] = entry.Enabled;
                }
                report["flowStartup"] = startupFlow;

                pages.Add(await Visit(shell, window, dir, "flow-restore-before", () => shell.CurrentKey = "restore", scrollShots: 3));
                await shell.Restore.VerifyNowCommand.ExecuteAsync(null);
                await shell.Pro.RestoreAllCommand.ExecuteAsync(null);
                pages.Add(await Visit(shell, window, dir, "flow-restore-after", () => { shell.CurrentKey = "home"; shell.CurrentKey = "restore"; }, scrollShots: 3));
                report["restoreStatus"] = shell.Pro.BackupStatus;
                report["activeAfterRestore"] = shell.Services.Journal.ChangeSets.Count(c => c.Status == Core.Models.ChangeSetStatus.Applied);

                // Complete benchmark: the real combined stress wiring (checked CPU load + GPU workload when a GPU exists),
                // shortened to 20 s here; the full 12-minute run is only started by the user.
                var completeOptions = Services.QuickBenchFactory.Options(shell.Services, shell.Monitoring, shell.Diagnostic?.Profile, "complete");
                var stress = await Task.Run(() => BenchmarkManager.QuickBench.QuickBenchRunner.RunCombinedStress(completeOptions, 20, null, CancellationToken.None));
                report["combinedStress"] = new Dictionary<string, object?>
                {
                    ["seconds"] = stress.Seconds, ["cpuErrors"] = stress.CpuErrors, ["gpuTested"] = stress.GpuTested, ["gpuErrors"] = stress.GpuErrors,
                    ["sensors"] = stress.SensorsAvailable, ["stopReason"] = stress.StopReason, ["passed"] = stress.Passed,
                };
                shell.Benchmark.Quick.Mode = "complete";
                pages.Add(await Visit(shell, window, dir, "bench-quick-complete-mode", () => { shell.CurrentKey = "benchmark"; shell.Benchmark.Section = "quick"; }, scrollShots: 1));
                shell.Benchmark.Quick.Mode = "express";

                foreach (var lab in new[] { "system", "inference" })
                {
                    shell.CurrentKey = "benchmark"; shell.Benchmark.Section = "lab";
                    await shell.Benchmark.Quick.LabCommand.ExecuteAsync(lab);
                    pages.Add(await Visit(shell, window, dir, "flow-lab-" + lab, () => { }, scrollShots: 1));
                    report["lab-" + lab] = shell.Benchmark.Quick.LabResults.Select(m => $"{m.Name}: {m.Value} {m.Unit}").Append(shell.Benchmark.Quick.LabStatus).ToList();
                }
                Dialogs.AutoConfirm = false;
            }

            // Games page with data: CI machines have no identifiable GPU, so the layout is also checked with the
            // estimates of a stated reference machine (screenshots named "games-reference-machine").
            shell.Games.UseMachineForLayoutCheck(new BenchmarkManager.Games.EstimatorMachine
            {
                GpuName = "NVIDIA GeForce RTX 4070", CpuName = "AMD Ryzen 7 7800X3D 8-Core Processor", GpuVramGb = 12, RamGb = 32,
                Channels = Core.Hardware.ChannelMode.Dual, Xmp = Core.Hardware.XmpState.LikelyEnabled,
            });
            shell.Games.ShowExplorer = false; shell.Games.Selected = null;
            shell.CurrentKey = "home"; shell.CurrentKey = "games";
            await WaitUntil(() => shell.Games.Ready, TimeSpan.FromSeconds(60));
            pages.Add(await Visit(shell, window, dir, "games-reference-machine", () => { }, scrollShots: 2));
            shell.Games.ShowExplorer = true;
            shell.Games.Selected = shell.Games.Rows.FirstOrDefault(r => r.Estimate.Fps != null);
            pages.Add(await Visit(shell, window, dir, "games-reference-machine-explorer", () => { }, scrollShots: 3));
            report["gamesReferenceMachine"] = shell.Games.Showcase.Select(r => $"{r.Name}: {r.FpsText} ({r.RangeText}) {r.LimiterText} / {r.ConfidenceText} / {r.BasisText}")
                .Append($"estimated: {shell.Games.Rows.Count(r => r.Estimate.Fps != null)}/{shell.Games.Rows.Count}").ToList();
            shell.Games.ShowExplorer = false; shell.Games.Selected = null;
            if (shell.Diagnostic != null) shell.Games.OnDiagnostic(shell.Diagnostic);

            // Display scaling: the window gets fewer layout units on scaled screens. 1366×768 at 125 % leaves about
            // 1093×582 (the window then opens maximised); 1920×1080 at 150 % leaves 1280×680. Every main page is
            // rendered at those sizes and densities, and anything cut off on the right is reported.
            var overflow = new List<string>();
            foreach (var (label, w, h, scale) in new[] { ("dpi125-1366x768", 1093.0, 582.0, 1.25), ("dpi150-1920x1080", 1280.0, 680.0, 1.5) })
            {
                window.Width = w; window.Height = h;
                foreach (var key in new[] { "home", "optimization", "games", "benchmark", "hardware", "drivers", "overclock", "restore", "pro", "settings" })
                {
                    if (key == "optimization") { shell.CurrentKey = "optimization"; shell.Optimization.PrepareCommand.Execute("Extreme"); }
                    else shell.CurrentKey = key;
                    await Settle(); await Task.Delay(500); await Settle();
                    Save(window, Path.Combine(dir, $"{label}-{key}.png"), scale);
                    overflow.AddRange(HorizontalOverflow(window).Select(o => $"{label}/{key}: {o}"));
                }
            }
            report["layoutOverflow"] = overflow.Distinct().Take(60).ToList();

            // Responsiveness of the layout at a small window size, light theme and English.
            window.Width = 1100; window.Height = 700;
            pages.Add(await Visit(shell, window, dir, "small-home", () => shell.CurrentKey = "home", 1));
            pages.Add(await Visit(shell, window, dir, "small-optimization", () => shell.CurrentKey = "optimization", 1));
            window.Width = 1440; window.Height = 900;
            App.ApplyTheme("Dark");
            pages.Add(await Visit(shell, window, dir, "dark-home", () => shell.CurrentKey = "home", 1));
            pages.Add(await Visit(shell, window, dir, "dark-optimization", () => shell.CurrentKey = "optimization", 1));
            pages.Add(await Visit(shell, window, dir, "dark-cities2", () => shell.CurrentKey = "cities2", 1));
            App.ApplyTheme("Light");
            Loc.Instance.SetLanguage("en");
            pages.Add(await Visit(shell, window, dir, "en-home", () => shell.CurrentKey = "home", 1));
            Loc.Instance.SetLanguage("fr");

            // Idle cost of the application on the home page (monitoring running).
            shell.CurrentKey = "home";
            await Task.Delay(2000);
            var proc = Process.GetCurrentProcess();
            var cpu0 = proc.TotalProcessorTime; var t0 = Stopwatch.StartNew();
            await Task.Delay(10000);
            proc.Refresh();
            report["idleCpuPercent"] = Math.Round((proc.TotalProcessorTime - cpu0).TotalMilliseconds / t0.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100, 3);
            // Same, with animations on as for a real user (gliding charts in the top bar), then on the Command centre.
            Motion.ForceOn = true;
            foreach (var (page, key) in new[] { ("home", "idleCpuAnimatedHome"), ("hardware", "idleCpuAnimatedCommandCentre") })
            {
                shell.CurrentKey = page;
                if (page == "hardware") shell.Hardware.Section = "overview";
                await Task.Delay(3000);
                proc.Refresh();
                var c0 = proc.TotalProcessorTime; var t1 = Stopwatch.StartNew();
                await Task.Delay(10000);
                proc.Refresh();
                report[key] = Math.Round((proc.TotalProcessorTime - c0).TotalMilliseconds / t1.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100, 3);
            }
            Motion.ForceOn = false;
            shell.CurrentKey = "home";
            report["workingSetMB"] = Math.Round(proc.WorkingSet64 / 1048576.0, 1);
            report["privateMB"] = Math.Round(proc.PrivateMemorySize64 / 1048576.0, 1);
            report["managedHeapMB"] = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1);
            // Native memory that only waits for a collection (bitmaps, render targets) versus memory really held.
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            await Task.Delay(1500);
            proc.Refresh();
            report["privateMBAfterGC"] = Math.Round(proc.PrivateMemorySize64 / 1048576.0, 1);
        }
        catch (Exception ex)
        {
            report["tourError"] = ex.ToString();
            Log.Error("UiTour", "Tour failed", ex);
        }
        report["uiExceptions"] = App.UiExceptionCount;
        report["pages"] = pages;
        lock (_listener?.Errors ?? new List<string>())
            report["bindingErrors"] = _listener?.Errors.Distinct().ToList() ?? new List<string>();
        DumpJson(Path.Combine(dir, "report.json"), report);
        try
        {
            foreach (var f in Directory.GetFiles(AppPaths.Logs))
                File.Copy(f, Path.Combine(dir, "log-" + Path.GetFileName(f)), true);
        }
        catch { /* best effort */ }
        Application.Current.Shutdown(0);
    }

    /// <summary>
    /// The path every non-administrator user takes: each change that needs rights goes through the elevated worker
    /// (named pipe, request validation against the catalog, JSON round trip of actions and snapshots). The CI
    /// process is already elevated, so this forces that path with a dedicated broker and a throw-away journal,
    /// applies and restores every compatible elevated tweak, and compares the final state with the original.
    /// </summary>
    private static Dictionary<string, object?> WorkerRoundTrip(ShellViewModel shell)
    {
        var result = new Dictionary<string, object?>();
        var sw = Stopwatch.StartNew();
        var journalDir = Path.Combine(Path.GetTempPath(), "framecore-worker-test-" + Guid.NewGuid().ToString("N"));
        var problems = new List<string>();
        int tried = 0, applied = 0, verified = 0, notApplicable = 0, exact = 0, inPlace = 0;
        try
        {
            using var broker = new Core.Elevation.ElevationBroker();
            var s = shell.Services;
            var remote = new Core.Engine.RoutingDispatcher(s.Executors, () => broker, processIsElevated: false);
            var local = new Core.Engine.LocalDispatcher(s.Executors);
            var engine = new Core.Engine.TweakEngine(remote, new BackupManager.JsonChangeJournal(journalDir));
            broker.EnsureStarted();
            result["connectMs"] = sw.ElapsedMilliseconds;
            result["ping"] = broker.Send<bool>("ping", new { });
            var facts = shell.Diagnostic?.Facts ?? throw new InvalidOperationException("no diagnostic");
            foreach (var t in s.Catalog.Tweaks.Where(t => t.Reversible && NeedsRights(remote, t)))
            {
                if (t.Actions.Any(a => a.Type == "optionalFeature" || a is { Type: "handler", Name: "display.maxRefresh" })) continue;
                if (!engine.Evaluate(t, facts).Compatible) continue;
                tried++;
                var ctx = new Core.Engine.ActionContext(t.Id, "worker-test");
                string Snap(Core.Models.ActionDefinition a)
                {
                    try { return JsonSerializer.Serialize(local.Capture(a, ctx), Json.Canonical); }
                    catch (Exception ex) { return "unreadable:" + ex.GetType().Name; }
                }
                var before = t.Actions.Select(Snap).ToList();
                try
                {
                    var r = engine.Apply(t, facts);
                    if (r.AlreadyInPlace) inPlace++;
                    else if (r.Success) applied++;
                    else if (r.NotApplicable) notApplicable++;
                    else problems.Add($"{t.Id}: apply failed: {r.Error}");
                    if (r.Verified == true) verified++;
                    else if (r.Verified == false) problems.Add($"{t.Id}: not effective after apply");
                    if (r.ChangeSet != null)
                    {
                        var rr = engine.Restore(r.ChangeSet);
                        if (!rr.Success) problems.Add($"{t.Id}: restore failed: {string.Join("; ", rr.Errors)}");
                    }
                }
                catch (Exception ex) { problems.Add($"{t.Id}: {ex.GetType().Name}: {ex.Message}"); }
                if (before.SequenceEqual(t.Actions.Select(Snap))) exact++;
                else problems.Add($"{t.Id}: original state NOT restored");
            }
            result["ok"] = problems.Count == 0 && tried > 0;
        }
        catch (Exception ex) { result["ok"] = false; problems.Add(ex.ToString()); }
        finally { try { Directory.Delete(journalDir, true); } catch { } }
        result["tried"] = tried; result["applied"] = applied; result["verified"] = verified;
        result["notApplicable"] = notApplicable; result["alreadyInPlace"] = inPlace; result["exactlyRestored"] = exact; result["problems"] = problems;
        result["ms"] = sw.ElapsedMilliseconds;
        return result;

        static bool NeedsRights(Core.Engine.RoutingDispatcher d, Core.Models.TweakDefinition t) => t.Actions.Any(d.NeedsElevation);
    }

    private static async Task<Dictionary<string, object?>> Visit(ShellViewModel shell, Window window, string dir, string name, Action go, int scrollShots)
    {
        var entry = new Dictionary<string, object?> { ["page"] = name };
        try
        {
            var sw = Stopwatch.StartNew();
            go();
            await Settle();
            entry["renderMs"] = sw.ElapsedMilliseconds;
            using (var me = Process.GetCurrentProcess()) entry["privateMB"] = Math.Round(me.PrivateMemorySize64 / 1048576.0);
            await Task.Delay(700); // let entrance animations finish
            await Settle();
            var scroller = FindPageScroller(window);
            var shots = 0;
            for (var i = 0; i < scrollShots; i++)
            {
                if (scroller != null) { scroller.ScrollToVerticalOffset(i * scroller.ViewportHeight * 0.9); await Settle(); }
                Save(window, Path.Combine(dir, $"{name}{(i == 0 ? "" : "-" + i)}.png"));
                shots++;
                if (scroller == null || scroller.ScrollableHeight <= (i + 1) * scroller.ViewportHeight * 0.9) break;
            }
            scroller?.ScrollToTop();
            entry["shots"] = shots;
            entry["scrollableHeight"] = scroller?.ScrollableHeight;
        }
        catch (Exception ex) { entry["error"] = ex.Message; }
        return entry;
    }

    /// <summary>Visible text or controls whose right edge goes past the window (cut off when the window is narrow).</summary>
    private static IEnumerable<string> HorizontalOverflow(Window window)
    {
        var limit = (window.Content as FrameworkElement)?.ActualWidth ?? window.ActualWidth;
        var stack = new Stack<DependencyObject>();
        stack.Push(window);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            // Content that scrolls horizontally on purpose (tables) is not cut off.
            if (d is DataGrid || d is ScrollViewer { ComputedHorizontalScrollBarVisibility: Visibility.Visible }) continue;
            if (d is FrameworkElement fe && fe.IsVisible && fe.ActualWidth > 0 && (d is TextBlock || d is System.Windows.Controls.Primitives.ButtonBase))
            {
                double right;
                try { right = fe.TransformToAncestor(window).Transform(new Point(fe.ActualWidth, 0)).X; }
                catch (InvalidOperationException) { right = 0; }
                if (right > limit + 1)
                    yield return $"{fe.GetType().Name} '{(fe as TextBlock)?.Text ?? FindText(fe) ?? ""}' ends at {right:0} > {limit:0}";
                if (d is TextBlock) continue;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }

    /// <summary>Buttons and toggles must have an accessible name and a usable size.</summary>
    private static IEnumerable<string> AccessibilityAudit(Window window, string page)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(window);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            // Only what a keyboard or screen-reader user can reach (template parts such as a combo box arrow are not).
            if (d is System.Windows.Controls.Primitives.ButtonBase b && b.IsVisible && b.Focusable)
            {
                var name = System.Windows.Automation.AutomationProperties.GetName(b);
                var text = b.Content as string ?? FindText(b);
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(text) && b.ToolTip == null)
                    yield return $"{page}: {b.GetType().Name} without accessible name";
                if (b.ActualHeight is > 0 and < 22 && b is not CheckBox && b is not RadioButton { Style: null })
                    yield return $"{page}: {b.GetType().Name} '{text ?? name}' smaller than 22 px ({b.ActualHeight:0})";
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }

    private static string? FindText(DependencyObject d)
    {
        if (d is TextBlock t && !string.IsNullOrWhiteSpace(t.Text)) return t.Text;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindText(VisualTreeHelper.GetChild(d, i)) is { } s) return s;
        return null;
    }

    /// <summary>Walks the page with Tab (MoveFocus) and counts distinct focus stops (keyboard reachability).</summary>
    private static async Task<int> KeyboardWalk(Window window)
    {
        window.Activate();
        System.Windows.Input.Keyboard.Focus(window);
        var seen = new HashSet<object>();
        for (var i = 0; i < 80; i++)
        {
            if (System.Windows.Input.Keyboard.FocusedElement is UIElement el)
            {
                if (!seen.Add(el) && i > 5) break;
                el.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            }
            else window.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
            await Task.Delay(5);
        }
        return seen.Count;
    }

    private static async Task WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.Elapsed < timeout) await Task.Delay(250);
    }

    private static async Task Settle()
    {
        await Task.Delay(150);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static ScrollViewer? FindPageScroller(DependencyObject root)
    {
        // The largest visible vertical ScrollViewer hosts the page content.
        ScrollViewer? best = null;
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is ScrollViewer sv && sv.IsVisible && sv.ViewportHeight > 200 && (best == null || sv.ActualWidth * sv.ActualHeight > best.ActualWidth * best.ActualHeight)) best = sv;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
        return best;
    }

    /// <summary>PNG of the window; <paramref name="scale"/> renders it as a screen with that display scaling would (1.25, 1.5).</summary>
    private static void Save(Window window, string path, double scale = 0)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var sx = scale > 0 ? scale : dpi.DpiScaleX;
        var sy = scale > 0 ? scale : dpi.DpiScaleY;
        var w = (int)Math.Ceiling(window.ActualWidth * sx);
        var h = (int)Math.Ceiling(window.ActualHeight * sy);
        var rtb = new RenderTargetBitmap(w, h, 96 * sx, 96 * sy, PixelFormats.Pbgra32);
        rtb.Render(window);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>"Not rated" scores are NaN in the UI; JSON has no NaN, so they are written as null.</summary>
    private static double? Finite(double d) => double.IsFinite(d) ? d : null;

    private static void DumpJson(string path, object? value)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(value, Json.Options)); }
        catch (Exception ex) { File.WriteAllText(path, "{\"error\":" + JsonSerializer.Serialize(ex.Message) + "}"); }
    }
}
