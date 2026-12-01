using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FrameCore.Core.Localization;

/// <summary>
/// Makes "{0} modification(s) appliquée(s)" read like a sentence: once the numbers are in, every word written with a
/// plural mark — "(s)", "(x)", "(es)", "(aux)" — agrees with the number just before it.
/// French: 0 and 1 are singular, 2 and more plural; English: only 1 is singular. A mark with no number before it is
/// left as written.
/// </summary>
public static partial class Plural
{
    // A number (digits, optional thousands spaces, optional decimals) or a word carrying a plural mark.
    [GeneratedRegex(@"(?<num>\d+(?:[   ]\d{3})*(?:[.,]\d+)?)|(?<word>\p{L}+)\((?<mark>s|x|es|aux)\)")]
    private static partial Regex Token();

    public static string Agree(string text, string language)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('(') < 0) return text;
        double? last = null;
        var sb = new StringBuilder(text.Length);
        var pos = 0;
        foreach (Match m in Token().Matches(text))
        {
            if (m.Groups["num"].Success)
            {
                var raw = m.Value.Replace(" ", "").Replace(" ", "").Replace(" ", "").Replace(',', '.');
                last = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
                continue;
            }
            if (last is not { } n) continue;
            var plural = language == "en" ? n != 1 : n >= 2;
            var word = m.Groups["word"].Value;
            var mark = m.Groups["mark"].Value;
            var result = mark == "aux"
                ? (plural ? (word.EndsWith("al", StringComparison.Ordinal) ? word[..^2] + "aux" : word + "aux") : word)
                : plural ? word + mark : word;
            sb.Append(text, pos, m.Index - pos).Append(result);
            pos = m.Index + m.Length;
        }
        if (pos == 0) return text;
        return sb.Append(text, pos, text.Length - pos).ToString();
    }
}
