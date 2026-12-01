using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Windows;
using FrameCore.BenchmarkManager.QuickBench;
using FrameCore.Core;
using FrameCore.Core.Hardware;
using FrameCore.Core.Localization;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.ViewModels;

namespace FrameCore.UI.Services;

/// <summary>
/// Illustrated PC report (2.3): an A4 page set built as HTML with the embedded Inter font, the FrameCore logo and inline
/// SVG charts (score rings, component bars, temperature curves), then printed to PDF by Microsoft Edge in headless mode
/// (installed with every Windows 11). Without Edge, the HTML is kept and opened so it can be printed to PDF by hand.
/// Nothing is sent anywhere; with anonymisation (default) no serial number, computer or user name is written.
/// </summary>
public static class PdfReportService
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "—");
    private static string F(double v, string f = "0") => v.ToString(f, CultureInfo.CurrentCulture);

    /// <summary>Writes the report; returns the PDF path, or the HTML path when no PDF printer was available.</summary>
    public static async Task<string> ExportAsync(string pdfPath, MachineProfile p, HealthViewModel health, QuickBenchResult? bench)
    {
        var html = Build(p, health, bench);
        var htmlPath = Path.ChangeExtension(pdfPath, ".html");
        Directory.CreateDirectory(Path.GetDirectoryName(pdfPath)!);
        await File.WriteAllTextAsync(htmlPath, html, Encoding.UTF8);
        var edge = FindEdge();
        if (edge == null) return htmlPath;
        try
        {
            if (File.Exists(pdfPath)) File.Delete(pdfPath);
            var profileDir = Path.Combine(Path.GetTempPath(), "FrameCore-pdf-" + Environment.ProcessId);
            var psi = new ProcessStartInfo(edge)
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList =
                {
                    "--headless=new", "--disable-gpu", "--no-first-run", "--disable-extensions", "--no-pdf-header-footer",
                    "--user-data-dir=" + profileDir, "--print-to-pdf=" + pdfPath, new Uri(htmlPath).AbsoluteUri,
                },
            };
            if (AppInfo.IsElevated) psi.ArgumentList.Insert(0, "--do-not-de-elevate");
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                var done = await Task.Run(() => proc.WaitForExit(60000));
                if (!done) try { proc.Kill(true); } catch { }
            }
            try { Directory.Delete(profileDir, true); } catch { /* Edge may still hold a file for a moment */ }
            if (File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 1000)
            {
                try { File.Delete(htmlPath); } catch { }
                return pdfPath;
            }
        }
        catch (Exception ex) { Log.Warn("PdfReport", "Edge print failed: " + ex.Message); }
        return htmlPath;
    }

    private static string? FindEdge()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            var path = Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe");
            if (File.Exists(path)) return path;
        }
        return Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", "", null) as string;
    }

    private static string ResourceText(string relative)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/" + relative));
            if (info == null) return "";
            using var r = new StreamReader(info.Stream);
            return r.ReadToEnd();
        }
        catch { return ""; }
    }

    private static string Resource64(string relative)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/" + relative));
            if (info == null) return "";
            using var ms = new MemoryStream();
            info.Stream.CopyTo(ms);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch { return ""; }
    }

    // ------------------------------------------------------------------ SVG helpers
    private static string Ring(double value, string color, string label, int size = 130)
    {
        var v = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 100);
        var r = size / 2.0 - 10; var c = 2 * Math.PI * r; var arc = c * 0.75;
        var dash = arc * v / 100;
        var inv = CultureInfo.InvariantCulture;
        return $@"<svg width=""{size}"" height=""{size}"" viewBox=""0 0 {size} {size}"">
  <g transform=""rotate(135 {size / 2} {size / 2})"">
    <circle cx=""{size / 2}"" cy=""{size / 2}"" r=""{r.ToString(inv)}"" fill=""none"" stroke=""#EFE9E0"" stroke-width=""11"" stroke-linecap=""round"" stroke-dasharray=""{arc.ToString(inv)} {c.ToString(inv)}""/>
    <circle cx=""{size / 2}"" cy=""{size / 2}"" r=""{r.ToString(inv)}"" fill=""none"" stroke=""{color}"" stroke-width=""11"" stroke-linecap=""round"" stroke-dasharray=""{dash.ToString(inv)} {c.ToString(inv)}"" opacity=""{(v > 0 ? 1 : 0)}""/>
  </g>
  <text x=""50%"" y=""50%"" text-anchor=""middle"" dominant-baseline=""central"" font-size=""34"" font-weight=""700"" fill=""#1C1A17"">{(double.IsNaN(value) ? "—" : F(value))}</text>
  <text x=""50%"" y=""{size - 16}"" text-anchor=""middle"" font-size=""11"" fill=""#6B645B"">{E(label)}</text>
</svg>";
    }

    private static string Bar(double fraction, string color) =>
        $@"<div class=""bar""><div style=""width:{Math.Clamp(fraction * 100, 0, 100).ToString("0.#", CultureInfo.InvariantCulture)}%;background:{color}""></div></div>";

    private static string TempCurve(IReadOnlyList<double?>? series, string title)
    {
        if (series == null || series.Count(x => x.HasValue) < 2) return "";
        const double w = 330, h = 90, min = 25, max = 105;
        var inv = CultureInfo.InvariantCulture;
        var pts = new StringBuilder();
        for (var i = 0; i < series.Count; i++)
        {
            if (series[i] is not { } t) continue;
            var x = w * i / Math.Max(1, series.Count - 1);
            var y = h - (Math.Clamp(t, min, max) - min) / (max - min) * h;
            pts.Append(x.ToString("0.#", inv)).Append(',').Append(y.ToString("0.#", inv)).Append(' ');
        }
        string Stop(double t, string c) => $@"<stop offset=""{((t - min) / (max - min)).ToString("0.###", inv)}"" stop-color=""{c}""/>";
        var id = "g" + ((uint)title.GetHashCode()).ToString(CultureInfo.InvariantCulture);
        var peak = series.Where(x => x.HasValue).Max()!.Value;
        return $@"<div class=""curve""><div class=""small"">{E(title)} · max {F(peak)} °C</div>
<svg width=""{w}"" height=""{h}"" viewBox=""0 0 {w} {h}"">
  <defs><linearGradient id=""{id}"" x1=""0"" y1=""1"" x2=""0"" y2=""0"">{Stop(30, "#2F7BF6")}{Stop(50, "#22C55E")}{Stop(68, "#FFB400")}{Stop(80, "#FF6B2C")}{Stop(90, "#EF4444")}{Stop(98, "#9333EA")}</linearGradient></defs>
  <rect x=""0"" y=""0"" width=""{w}"" height=""{h}"" rx=""8"" fill=""#F6F2EC""/>
  <polyline points=""{pts}"" fill=""none"" stroke=""url(#{id})"" stroke-width=""2.4"" stroke-linejoin=""round""/>
</svg></div>";
    }

    private static string LevelColor(string key) => key switch { "Success" => "#16A34A", "Warning" => "#D97706", "Danger" => "#DC2626", _ => "#6B645B" };

    // ------------------------------------------------------------------ document
    public static string Build(MachineProfile p, HealthViewModel h, QuickBenchResult? bench)
    {
        var sb = new StringBuilder();
        var regular = Resource64("Assets/Fonts/Inter-400.ttf");
        var semibold = Resource64("Assets/Fonts/Inter-600.ttf");
        var bold = Resource64("Assets/Fonts/Inter-700.ttf");
        var mark = ResourceText("Assets/brand-mark.svg");
        sb.Append($@"<!DOCTYPE html><html lang=""{E(Loc.Instance.CurrentLanguage)}""><head><meta charset=""utf-8""><title>{E(Loc.T("pdf.title"))}</title><style>
@font-face{{font-family:Inter;src:url(data:font/ttf;base64,{regular}) format('truetype');font-weight:400}}
@font-face{{font-family:Inter;src:url(data:font/ttf;base64,{semibold}) format('truetype');font-weight:600}}
@font-face{{font-family:Inter;src:url(data:font/ttf;base64,{bold}) format('truetype');font-weight:700}}
@page{{size:A4;margin:14mm 13mm}}
*{{box-sizing:border-box}}
body{{font-family:Inter,'Segoe UI',sans-serif;color:#1C1A17;font-size:10.5pt;margin:0;-webkit-print-color-adjust:exact;print-color-adjust:exact}}
.cover{{position:relative;overflow:hidden;background:#FFFFFF;border:1px solid #EADFD0;border-radius:18px;padding:22px 28px 22px 18px;display:flex;align-items:center;gap:14px}}
.cover:before{{content:'';position:absolute;inset:0;background:radial-gradient(circle at 6% 8%,rgba(255,138,61,.30),transparent 36%),radial-gradient(circle at 97% 22%,rgba(77,148,255,.24),transparent 38%),radial-gradient(circle at 58% 130%,rgba(165,123,255,.24),transparent 46%),radial-gradient(circle at 88% 120%,rgba(18,168,154,.14),transparent 30%)}}
.cover>*{{position:relative}}
.cover .mark{{width:84px;height:84px;flex:none}} .cover .mark svg{{width:84px;height:84px}}
.cover .brand{{font-size:9pt;font-weight:700;color:#57514A;letter-spacing:.2px;margin-bottom:4px}}
.cover h1{{margin:0;font-size:22pt;font-weight:700;letter-spacing:-0.5px}}
.cover .sub{{color:#57514A;margin-top:3px}}
.grad{{height:4px;border-radius:2px;background:linear-gradient(90deg,#FF7A2C,#2F7BF6 52%,#8B5CF6);margin:14px 0 18px}}
h2{{font-size:13.5pt;margin:22px 0 10px;display:flex;align-items:center;gap:9px;page-break-after:avoid}}
h2 .tile{{width:22px;height:22px;border-radius:6px;display:inline-block}}
.rings{{display:flex;gap:26px;align-items:center}}
.card{{border:1px solid #E8E1D6;border-radius:14px;padding:12px 14px;margin-bottom:10px;page-break-inside:avoid;background:#fff}}
.grid{{display:grid;grid-template-columns:1fr 1fr;gap:10px}}
.grid3{{display:grid;grid-template-columns:1fr 1fr 1fr;gap:10px}}
.k{{color:#57514A;font-size:9pt;font-weight:600}}
.v{{font-size:15pt;font-weight:700;margin-top:2px}}
.small{{color:#57514A;font-size:8.8pt}}
.bar{{height:8px;border-radius:4px;background:#EFE9E0;overflow:hidden;margin:6px 0 3px}}
.bar>div{{height:100%;border-radius:4px}}
.pill{{display:inline-block;border-radius:999px;padding:2px 9px;font-size:8.5pt;font-weight:600;color:#fff}}
.check{{font-size:8.8pt;margin:2px 0;color:#3A352F}}
.ok{{color:#16A34A;font-weight:700}} .ko{{color:#DC2626;font-weight:700}}
table{{width:100%;border-collapse:collapse;font-size:9pt}} td,th{{padding:5px 6px;border-bottom:1px solid #ECE6DC;text-align:left;vertical-align:top}} th{{color:#6B645B;font-weight:600;font-size:8.5pt}}
.dot{{display:inline-block;width:8px;height:8px;border-radius:4px;margin-right:6px;vertical-align:middle}}
.rank{{display:inline-flex;width:26px;height:26px;border-radius:13px;background:linear-gradient(135deg,#CC4A0A,#D6336C);color:#fff;font-weight:700;align-items:center;justify-content:center;margin-right:10px;flex:none}}
.row{{display:flex;align-items:flex-start}}
.curve{{margin-top:6px}}
.foot{{margin-top:22px;color:#6B645B;font-size:8pt;border-top:1px solid #ECE6DC;padding-top:8px}}
</style></head><body>");

        // ---- cover
        sb.Append($@"<div class=""cover"">{(mark.Length > 0 ? $@"<div class=""mark"">{mark}</div>" : "")}<div><div class=""brand"">FrameCore</div><h1>{E(Loc.T("pdf.title"))}</h1>
<div class=""sub"">{E(p.Cpu.Name)} · {E(p.PrimaryGpu?.Name)} · {F(p.Memory.TotalBytes / 1073741824.0)} Go RAM</div>
<div class=""sub"">{E(Loc.T("pdf.generated", DateTime.Now.ToString("f", CultureInfo.CurrentCulture), AppInfo.Version))}</div></div></div><div class=""grad""></div>");

        // ---- scores
        sb.Append($@"<h2><span class=""tile"" style=""background:#10B981""></span>{E(Loc.T("pdf.scores"))}</h2>
<div class=""card""><div class=""rings"">{Ring(h.PowerScore, "#FF6B2C", Loc.T("health.power.title"))}{Ring(h.HealthScore, LevelColor(h.HealthKey), Loc.T("health.health.title"))}
<div><div class=""v"" style=""font-size:12.5pt"">{E(h.SummaryLine)}</div><div class=""small"" style=""margin-top:6px""><b>{E(Loc.T("health.power.title"))}</b> : {E(h.PowerText)}</div><div class=""small"" style=""margin-top:3px""><b>{E(Loc.T("health.health.title"))}</b> : {E(h.HealthText)}</div></div></div></div>");
        sb.Append(@"<div class=""grid"">");
        foreach (var c in h.Scores)
        {
            var color = ((System.Windows.Media.SolidColorBrush)c.Tint).Color;
            var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            sb.Append($@"<div class=""card""><div style=""display:flex;justify-content:space-between;align-items:flex-start""><div><div class=""k""><span class=""dot"" style=""background:{hex}""></span>{E(c.Name)}</div>
<div style=""font-weight:600;margin-top:3px"">{E(c.Model)}</div></div><div style=""text-align:right""><div class=""v"" style=""color:{LevelColor(c.HealthKey)}"">{F(c.Health)}</div><div class=""small"">{E(Loc.T("health.health.title"))}</div></div></div>");
            if (c.UnrankedText.Length > 0) sb.Append($@"<div class=""small"" style=""margin-top:6px"">{E(c.UnrankedText)}</div>");
            if (c.HasRank) sb.Append($@"<div class=""small"" style=""margin-top:6px"">{E(Loc.T("health.rank.title"))} · {E(c.TierText)}</div>{Bar(c.RankFraction, hex)}<div class=""small"">{E(c.RankText)}</div>");
            foreach (var chk in c.Checks) sb.Append($@"<div class=""check""><span class=""{(chk.Ok ? "ok" : "ko")}"">{(chk.Ok ? "✓" : "✗")}</span> {E(chk.Text)}</div>");
            sb.Append("</div>");
        }
        sb.Append("</div>");

        // ---- benchmark
        if (bench != null)
        {
            sb.Append($@"<h2><span class=""tile"" style=""background:#FF3D7F""></span>{E(Loc.T("pdf.bench", bench.StartedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)))}</h2><div class=""card""><table><tr><th>{E(Loc.T("quick.col.metric"))}</th><th>{E(Loc.T("quick.col.median"))}</th><th>{E(Loc.T("pdf.meaning"))}</th></tr>");
            foreach (var m in bench.Metrics.Where(m => m.Measured).OrderBy(m => m.Component))
            {
                var (tint, _) = Palette.For(m.Component.ToString());
                var hex = $"#{tint.Color.R:X2}{tint.Color.G:X2}{tint.Color.B:X2}";
                var what = Loc.Instance.Has("metric." + m.Key + ".what") ? Loc.T("metric." + m.Key + ".what") : "";
                sb.Append($@"<tr><td><span class=""dot"" style=""background:{hex}""></span>{E(Loc.T("metric." + m.Key))}</td><td style=""white-space:nowrap;font-weight:600"">{E(m.Median.ToString(m.Median >= 100 ? "N0" : "N1", CultureInfo.CurrentCulture))} {E(QuickBenchViewModel.FriendlyUnit(m.Unit))}</td><td class=""small"">{E(what)}</td></tr>");
            }
            sb.Append("</table>");
            var t = bench.Thermals;
            sb.Append($@"<div class=""grid"" style=""margin-top:8px"">{TempCurve(t.CpuTempSeries, Loc.T("quick.live.cpu"))}{TempCurve(t.GpuTempSeries, Loc.T("quick.live.gpu"))}</div>");
            sb.Append($@"<div class=""small"" style=""margin-top:6px"">{E(Loc.T("throttle." + bench.Throttling, bench.ThrottlingDetail ?? ""))}</div></div>");
        }

        // ---- problems
        sb.Append($@"<h2><span class=""tile"" style=""background:#EF4444""></span>{E(Loc.T("pdf.problems"))}</h2>");
        if (h.Problems.Count == 0) sb.Append($@"<div class=""card small"">{E(h.ProblemsSummary)}</div>");
        foreach (var pr in h.Problems.Take(12))
            sb.Append($@"<div class=""card""><div><span class=""pill"" style=""background:{LevelColor(pr.Level)}"">×{pr.Count}</span> <b>{E(pr.Title)}</b> <span class=""small"">· {E(pr.Time.ToString("g", CultureInfo.CurrentCulture))}</span></div>
<div class=""small"" style=""margin-top:5px""><b>{E(Loc.T("problems.cause"))} :</b> {E(pr.Cause)}</div><div class=""small"" style=""margin-top:3px""><b>{E(Loc.T("problems.fix"))} :</b> {E(pr.Fix)}</div></div>");

        // ---- storage
        sb.Append($@"<h2><span class=""tile"" style=""background:#12A89A""></span>{E(Loc.T("health.tab.storage"))}</h2><div class=""grid"">");
        foreach (var d in h.Disks)
        {
            sb.Append($@"<div class=""card""><div style=""display:flex;justify-content:space-between""><b>{E(d.Name)}</b><span class=""pill"" style=""background:{LevelColor(d.HealthKey)}"">{E(d.HealthText)}</span></div><div class=""small"">{E(d.Type)} · {E(d.Size)}</div>");
            sb.Append($@"{Bar(d.UsedFraction, "#12A89A")}<div class=""small"">{E(d.FreeText)}</div>");
            foreach (var line in new[] { d.WearText, d.WrittenText, d.LifeText, d.TempText, d.LinkText, d.SpeedText }.Where(x => !string.IsNullOrEmpty(x)))
                sb.Append($@"<div class=""check"">{E(line)}</div>");
            foreach (var al in d.Alerts) sb.Append($@"<div class=""check ko"">⚠ {E(al)}</div>");
            sb.Append("</div>");
        }
        sb.Append("</div>");

        // ---- security
        sb.Append($@"<h2><span class=""tile"" style=""background:#5B5FEF""></span>{E(Loc.T("health.tab.security"))}</h2><div class=""card""><div class=""small"" style=""margin-bottom:6px""><b>{E(h.SecuritySummary)}</b></div><table>");
        foreach (var s in h.Security)
            sb.Append($@"<tr><td style=""width:14px""><span class=""dot"" style=""background:{LevelColor(s.Level == "Info" ? "Neutral" : s.Level)}""></span></td><td><b>{E(s.Title)}</b><div class=""small"">{E(s.Advice)}</div></td><td class=""small"" style=""white-space:nowrap"">{E(s.CategoryText)}</td></tr>");
        sb.Append("</table></div>");

        // ---- upgrades
        sb.Append($@"<h2><span class=""tile"" style=""background:#FF6B2C""></span>{E(Loc.T("health.tab.upgrade"))}</h2>");
        if (h.Upgrades.Count == 0) sb.Append($@"<div class=""card small"">{E(Loc.T("upgrade.none"))}</div>");
        foreach (var u in h.Upgrades)
            sb.Append($@"<div class=""card row""><span class=""rank"">{u.Rank}</span><div><b>{E(u.Title)}</b> <span class=""pill"" style=""background:#C2410C"">{E(u.BudgetText)}</span>
<div class=""small"" style=""margin-top:4px"">{E(u.Why)}</div><div class=""small"" style=""margin-top:3px""><b>{E(Loc.T("upgrade.gain"))} :</b> {E(u.Gain)}</div></div></div>");

        sb.Append($@"<div class=""foot"">{E(Loc.T("pdf.footer"))}</div></body></html>");
        return sb.ToString();
    }
}
