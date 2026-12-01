using FrameCore.Core.Localization;
using Xunit;

namespace FrameCore.Tests;

/// <summary>"{0} modification(s)" must read like a sentence once the number is known (2.3.1).</summary>
public class PluralTests
{
    [Theory]
    [InlineData("0 critique(s)", "fr", "0 critique")]
    [InlineData("1 modification(s) appliquée(s), 0 échec(s).", "fr", "1 modification appliquée, 0 échec.")]
    [InlineData("13 action(s) restaurée(s) et vérifiée(s).", "fr", "13 actions restaurées et vérifiées.")]
    [InlineData("2 arrêt(s) brutal(aux) sans écran bleu", "fr", "2 arrêts brutaux sans écran bleu")]
    [InlineData("1 arrêt(s) brutal(aux) sans écran bleu", "fr", "1 arrêt brutal sans écran bleu")]
    [InlineData("Commencée le 01/12/2026 · 1 réglage(s) restant(s)", "fr", "Commencée le 01/12/2026 · 1 réglage restant")]
    [InlineData("16 Go de RAM à 6 000 MT/s (2 barrette(s))", "fr", "16 Go de RAM à 6 000 MT/s (2 barrettes)")]
    [InlineData("1,5 essai(s)", "fr", "1,5 essai")]
    [InlineData("0 warning(s)", "en", "0 warnings")]
    [InlineData("1 change(s) applied", "en", "1 change applied")]
    [InlineData("suggestion(s) without number", "fr", "suggestion(s) without number")]
    public void Words_agree_with_the_number_before_them(string input, string language, string expected)
        => Assert.Equal(expected, Plural.Agree(input, language));
}
