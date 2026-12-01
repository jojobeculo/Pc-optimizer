using System.Globalization;
using FrameCore.Core.Hardware;
using FrameCore.Core.Localization;
using FrameCore.DriverManager;

namespace FrameCore.UI.ViewModels;

/// <summary>
/// A driver FrameCore cannot install itself (graphics card, AMD chipset, maker-specific audio / network):
/// what is installed, how old it is, where the official download is and the three steps to install it.
/// </summary>
public sealed class ManualDriver
{
    public string Category { get; init; } = "";
    public string Title { get; init; } = "";
    public string Device { get; init; } = "";
    public string Installed { get; init; } = "";
    /// <summary>"ok" (recent), "check" (6 to 12 months), "old" (more than a year), "generic" (Windows' own driver), "missing".</summary>
    public string State { get; init; } = "ok";
    public string StateText { get; init; } = "";
    public string Where { get; init; } = "";
    public string? Url { get; init; }
    public string OpenText { get; init; } = "";
    public IReadOnlyList<string> Steps { get; init; } = Array.Empty<string>();
    public bool NeedsAction => State is "check" or "old" or "generic" or "missing";
    /// <summary>Order on the page: what needs doing first, the graphics card first among equals.</summary>
    public int Rank { get; init; }
}

public static class DriverGuide
{
    private static readonly string[] Kept = { "Gpu", "Chipset", "Audio", "Ethernet", "WiFi", "Bluetooth" };

    public static List<ManualDriver> Build(IReadOnlyList<DriverEntry> drivers, MachineProfile? p)
    {
        var list = new List<ManualDriver>();
        var board = p?.Board;
        var boardName = board == null ? "" : string.Join(" ", new[] { board.Manufacturer ?? board.SystemManufacturer, board.Product ?? board.SystemModel }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Replace("Micro-Star International Co., Ltd.", "MSI").Trim()));
        var boardUrl = board == null ? null : BoardSupport.SupportUrl(board);
        var makerTool = board == null ? null : BoardSupport.VendorUpdateTool(board);

        foreach (var d in drivers.Where(d => Kept.Contains(d.Category))
                     .Where(d => !d.DeviceName.Contains("Basic Render", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(d => (d.Category, Vendor(d))).Select(g => g.OrderBy(x => x.AgeDays ?? 0).First()))
        {
            var vendor = Vendor(d);
            var inbox = BoardSupport.IsInboxDriver(d) || (d.Provider?.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) == true && vendor == "microsoft");
            var basic = d.Category == "Gpu" && d.DeviceName.Contains("Basic Display", StringComparison.OrdinalIgnoreCase);
            var age = d.AgeDays ?? 0;
            var state = basic ? "missing" : inbox ? "generic" : age > 365 ? "old" : age > 180 ? "check" : "ok";
            // Windows' own driver is fine for a mouse or a USB hub, not worth a card for Bluetooth; for audio and network the maker's is better.
            if (inbox && d.Category is "Bluetooth") continue;
            // A Microsoft device (virtual machine adapters, Surface parts): there is no other driver than Windows'.
            if (vendor == "microsoft" && !basic) continue;
            // The HDMI sound of a graphics card comes with the graphics driver, which has its own card.
            if (d.Category == "Audio" && vendor is "nvidia" or "amd") continue;
            var (where, url, kind) = Source(d, vendor, boardUrl, boardName, makerTool);
            var steps = Steps(kind, d, boardName, makerTool);
            list.Add(new ManualDriver
            {
                Category = d.Category,
                Title = Loc.T("drivers.cat." + d.Category),
                Device = d.DeviceName,
                Installed = d.Version is not { Length: > 0 } v ? Loc.T("drivers.manual.unknown")
                    : inbox || d.Date == null ? Loc.T("drivers.manual.installedInbox", v)
                    : Loc.T("drivers.manual.installed", v, d.Date.Value.ToString("d", CultureInfo.CurrentCulture)),
                State = state,
                StateText = state switch
                {
                    "missing" => Loc.T("drivers.state.missing"),
                    "generic" => Loc.T("drivers.state.generic"),
                    "old" => Loc.T("drivers.state.old", age / 30),
                    "check" => Loc.T("drivers.state.check", age / 30),
                    _ => Loc.T("drivers.state.ok"),
                },
                Where = where,
                Url = url,
                OpenText = kind == "board" ? Loc.T("drivers.manual.openBoard") : kind == "maker-tool" ? Loc.T("drivers.manual.openMaker") : Loc.T("drivers.manual.open", where),
                Steps = steps,
                Rank = (state switch { "missing" => 0, "old" => 1, "generic" => 2, "check" => 3, _ => 5 }) * 10 + Array.IndexOf(Kept, d.Category),
            });
        }

        // AMD processor: the chipset package is not a device driver, Windows Update never offers it.
        if (p is { Cpu.Vendor: CpuVendor.Amd, Board.IsVirtualMachine: false } && !p.Board.IsLaptop && list.All(m => m.Category != "Chipset" || !m.Where.StartsWith("AMD", StringComparison.Ordinal)))
        {
            var has = p.InstalledVendorTools.Contains("AMD Chipset Software");
            list.Add(new ManualDriver
            {
                Category = "Chipset",
                Title = Loc.T("drivers.cat.Chipset"),
                Device = "AMD Chipset Software",
                Installed = has ? Loc.T("drivers.manual.present") : Loc.T("drivers.manual.absent"),
                State = has ? "ok" : "missing",
                StateText = has ? Loc.T("drivers.state.ok") : Loc.T("drivers.state.notInstalled"),
                Where = "AMD",
                Url = "https://www.amd.com/fr/support/download/drivers.html",
                OpenText = Loc.T("drivers.manual.open", "AMD"),
                Steps = Steps("amd-chipset", null, boardName, makerTool),
                Rank = (has ? 5 : 0) * 10 + 1,
            });
        }
        return list.OrderBy(m => m.Rank).ToList();
    }

    private static string Vendor(DriverEntry d)
    {
        // The chip maker from the hardware ID first: Windows' generic "High Definition Audio Device" is usually a Realtek chip.
        var hw = (d.HardwareId ?? d.DeviceId ?? "").ToUpperInvariant();
        if (hw.Contains("VEN_10EC")) return "realtek";
        if (hw.Contains("VEN_8086")) return "intel";
        if (hw.Contains("VEN_10DE")) return "nvidia";
        if (hw.Contains("VEN_1002") || hw.Contains("VEN_1022")) return "amd";
        if (hw.Contains("VEN_14C3")) return "mediatek";
        if (hw.Contains("VEN_17CB") || hw.Contains("VEN_168C")) return "qualcomm";
        var who = ((d.Provider ?? "") + " " + (d.Manufacturer ?? "") + " " + d.DeviceName).ToUpperInvariant();
        if (who.Contains("NVIDIA")) return "nvidia";
        if (who.Contains("AMD") || who.Contains("ADVANCED MICRO")) return "amd";
        if (who.Contains("INTEL")) return "intel";
        if (who.Contains("REALTEK")) return "realtek";
        if (who.Contains("MEDIATEK")) return "mediatek";
        if (who.Contains("QUALCOMM") || who.Contains("KILLER")) return "qualcomm";
        if (who.Contains("MICROSOFT")) return "microsoft";
        return "other";
    }

    private static (string where, string? url, string kind) Source(DriverEntry d, string vendor, string? boardUrl, string boardName, string? makerTool)
    {
        if (d.Category == "Gpu")
            return vendor switch
            {
                "nvidia" => ("NVIDIA App", "https://www.nvidia.com/fr-fr/software/nvidia-app/", "nvidia"),
                "amd" => ("AMD Software: Adrenalin Edition", "https://www.amd.com/fr/support/download/drivers.html", "amd-gpu"),
                "intel" => ("Intel Driver & Support Assistant", "https://www.intel.fr/content/www/fr/fr/support/detect.html", "intel"),
                _ => ("Windows Update", "ms-settings:windowsupdate-optionalupdates", "windows"),
            };
        if (d.Category == "Chipset" && vendor == "amd") return ("AMD", "https://www.amd.com/fr/support/download/drivers.html", "amd-chipset");
        if (vendor == "intel") return ("Intel Driver & Support Assistant", "https://www.intel.fr/content/www/fr/fr/support/detect.html", "intel");
        if (makerTool != null) return (makerTool, boardUrl, "maker-tool");
        if (boardUrl != null) return (boardName.Length > 0 ? Loc.T("drivers.where.board", boardName) : Loc.T("drivers.source.board"), boardUrl, "board");
        return ("Windows Update", "ms-settings:windowsupdate-optionalupdates", "windows");
    }

    private static IReadOnlyList<string> Steps(string kind, DriverEntry? d, string boardName, string? makerTool)
    {
        var cat = d == null ? "" : Loc.T("drivers.cat." + d.Category).ToLowerInvariant();
        string[] keys = kind switch
        {
            "nvidia" => new[] { "drivers.how.nvidia.1", "drivers.how.nvidia.2", "drivers.how.nvidia.3" },
            "amd-gpu" => new[] { "drivers.how.amdgpu.1", "drivers.how.amdgpu.2", "drivers.how.amdgpu.3" },
            "intel" => new[] { "drivers.how.intel.1", "drivers.how.intel.2", "drivers.how.intel.3" },
            "amd-chipset" => new[] { "drivers.how.amdchip.1", "drivers.how.amdchip.2", "drivers.how.amdchip.3" },
            "maker-tool" => new[] { "drivers.how.tool.1", "drivers.how.tool.2", "drivers.how.tool.3" },
            "board" => new[] { "drivers.how.board.1", "drivers.how.board.2", "drivers.how.board.3" },
            _ => new[] { "drivers.how.windows.1", "drivers.how.windows.2", "drivers.how.windows.3" },
        };
        var board = boardName.Length > 0 ? boardName : Loc.T("drivers.where.yourBoard");
        return keys.Select((k, i) => $"{i + 1}. " + Loc.T(k, board, cat, makerTool ?? "")).ToList();
    }
}
