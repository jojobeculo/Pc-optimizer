using System.Management;
using FrameCore.Core;

namespace FrameCore.StorageManager;

/// <summary>PCI Express link of one NVMe controller: what it runs at now and the best it supports.</summary>
public sealed class NvmeLink
{
    public string Name { get; set; } = "";
    public string? PnpDeviceId { get; set; }
    public int? CurrentGen { get; set; }
    public int? CurrentWidth { get; set; }
    public int? MaxGen { get; set; }
    public int? MaxWidth { get; set; }

    /// <summary>Usable bandwidth of a PCIe link, in GB/s (after 8b/10b or 128b/130b encoding).</summary>
    public static double? Bandwidth(int? gen, int? width) => gen is { } g && width is { } w && w > 0
        ? g switch { 1 => 0.25, 2 => 0.5, 3 => 0.985, 4 => 1.969, 5 => 3.938, 6 => 7.563, _ => (double?)null } * w
        : null;

    public double? CurrentGBs => Bandwidth(CurrentGen, CurrentWidth);
    public double? MaxGBs => Bandwidth(MaxGen, MaxWidth);
    /// <summary>The drive could go faster than the slot lets it (slower M.2 slot, lanes shared with another device).</summary>
    public bool Downgraded => CurrentGen is { } cg && MaxGen is { } mg && (cg < mg || (CurrentWidth is { } cw && MaxWidth is { } mw && cw < mw));
}

/// <summary>
/// Reads the PCIe link of the NVMe controllers through Win32_PnPEntity.GetDeviceProperties (DEVPKEY_PciDevice_*):
/// no administrator rights needed, nothing written. Link speed codes: 1 = PCIe 1.x … 5 = PCIe 5.0.
/// </summary>
public static class NvmeLinkReader
{
    private static readonly string[] Keys =
    {
        "DEVPKEY_PciDevice_CurrentLinkSpeed", "DEVPKEY_PciDevice_CurrentLinkWidth", "DEVPKEY_PciDevice_MaxLinkSpeed", "DEVPKEY_PciDevice_MaxLinkWidth",
    };

    public static List<NvmeLink> Read()
    {
        var list = new List<NvmeLink>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\cimv2",
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass = 'SCSIAdapter' AND (Name LIKE '%NVM%' OR Name LIKE '%NVMe%')");
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    var link = new NvmeLink { Name = mo["Name"]?.ToString() ?? "NVMe", PnpDeviceId = mo["PNPDeviceID"]?.ToString() };
                    try
                    {
                        using var inParams = mo.GetMethodParameters("GetDeviceProperties");
                        inParams["devicePropertyKeys"] = Keys;
                        using var outParams = mo.InvokeMethod("GetDeviceProperties", inParams, null);
                        if (outParams?["deviceProperties"] is ManagementBaseObject[] props)
                            foreach (var p in props)
                            {
                                var key = p["KeyName"]?.ToString();
                                var data = p["Data"];
                                int? value = data == null ? null : Convert.ToInt32(data, System.Globalization.CultureInfo.InvariantCulture);
                                switch (key)
                                {
                                    case "DEVPKEY_PciDevice_CurrentLinkSpeed": link.CurrentGen = value; break;
                                    case "DEVPKEY_PciDevice_CurrentLinkWidth": link.CurrentWidth = value; break;
                                    case "DEVPKEY_PciDevice_MaxLinkSpeed": link.MaxGen = value; break;
                                    case "DEVPKEY_PciDevice_MaxLinkWidth": link.MaxWidth = value; break;
                                }
                            }
                    }
                    catch (Exception ex) { Log.Warn("Storage", "NVMe link: " + ex.Message); }
                    list.Add(link);
                }
            }
        }
        catch (Exception ex) { Log.Warn("Storage", "NVMe controllers: " + ex.Message); }
        return list;
    }
}
