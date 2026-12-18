using System.IO;
// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// The Vodka family on the Larp Based page: Vodka (NVIDIA) and Vodka-RDNA (AMD Radeon) are two cards with the same
/// launcher panel. Which one the panel shows is _vodkaFamilyId; the warning under the card follows it.
/// </summary>
public partial class MainWindow
{
    /// <summary>VIctory - Bogdy: on the Larp Based page, not in the Launch list.</summary>
    private static bool IsBogdy(RunnerProfile? profile) => profile?.Id == "victory-bogdy";

    /// <summary>The Vodka family card the panel shows: "vodka" or "vodka-rdna".</summary>
    private string _vodkaFamilyId = "vodka";

    /// <summary>
    /// The Vodka family card the Larp Based page opens on: the card shown last, else a card that is installed (a PC
    /// with only Vodka-RDNA opens its card), else Vodka.
    /// </summary>
    private string InitialVodkaFamily()
    {
        if (_config.VodkaFamilyId is "vodka" or "vodka-rdna") return _config.VodkaFamilyId;
        var rdna = RuntimeRdnaProfile();
        var vodka = RuntimeVodkaProfile();
        return rdna != null && _runners.IsInstalled(rdna) && (vodka == null || !_runners.IsInstalled(vodka))
            ? "vodka-rdna" : "vodka";
    }

    /// <summary>Stores the Vodka family card that is shown, so the page and the next start open on it.</summary>
    private void RememberVodkaFamily(string id)
    {
        if (_config.VodkaFamilyId == id) return;
        _config.VodkaFamilyId = id;
        _configService.Save(_config);
    }

    /// <summary>
    /// Shows one Vodka family card on the Larp Based page (its panel and the runner list's selected card) and remembers
    /// it. Returns true when the runner list is on that card's runner.
    /// </summary>
    private bool ShowVodkaFamily(string id)
    {
        if (id is not ("vodka" or "vodka-rdna")) return false;
        if (!_vodkaOnCnf || _vodkaFamilyId != id)
        {
            _vodkaFamilyId = id;
            RememberVodkaFamily(id);
            if (_vodkaOnCnf)
            {
                // Already on the page: the other Vodka card takes over the panel.
                RebuildLaunchList(id);
                ApplyVodkaFamilyTexts();
                UpdateRunnerLegendAndButtons(Selected);
                UpdateCnfCards();
                _ = RefreshVersionAsync();
            }
            else SetVodkaOnCnf(true);
        }
        return SameId(Selected?.Id, id);
    }

    private const string VodkaRdnaFirstLaunchText =
        "First launch only: Vodka-RDNA compiles shaders on your AMD card. It can take about 10 to 25 minutes, and loads are slow, so don't close it. " +
        "Press A (or Enter) at the start screen. If the game closes during the first start, start it again: what was compiled is kept, and later starts take under a minute. " +
        "If the card resets during the first start, start it again. Keep your AMD Adrenalin driver up to date. Use FSR: the DLSS options need an NVIDIA card.";

    /// <summary>
    /// The data folder of a Vodka family runner under %APPDATA% (app.vglalala.vodka-rdna, app.kovak), or the folder its
    /// launch options point KOVAK_DATA_DIR / LARP_DATA_DIR to. Used by the Saves found list.
    /// </summary>
    private string FamilyDataFolder(string id)
    {
        var profile = id == "kovak" ? RuntimeKovakProfile() : RuntimeRdnaProfile();
        if (profile != null) return VodkaDataHome(profile) ?? Path.Combine(RunnerService.VodkaRootFor(profile), "data");
        return Path.Combine(id == "kovak" ? RunnerService.KovakRoot : RunnerService.VodkaRdnaRoot, "data");
    }

    /// <summary>The first-launch note is Vodka's and Vodka-RDNA's; VIctory - Bogdy has none.</summary>
    private void UpdateVodkaNoticeVisibility() =>
        VodkaFirstLaunchCard.Visibility = _vodkaFamilyId is "vodka" or "vodka-rdna" && FirstLaunchNoticeShown(_vodkaFamilyId)
            ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    /// <summary>Vodka-RDNA's warning in the first-launch note; Vodka's own text is kept (in Tag) and shown again for Vodka.</summary>
    private void ApplyVodkaFamilyTexts()
    {
        if (CnfFirstLaunchText == null) return;
        CnfFirstLaunchText.Tag ??= CnfFirstLaunchText.Text;
        CnfFirstLaunchText.Text = _vodkaFamilyId == "vodka-rdna"
            ? Localizer.T(VodkaRdnaFirstLaunchText)
            : (string)CnfFirstLaunchText.Tag;
    }
}
