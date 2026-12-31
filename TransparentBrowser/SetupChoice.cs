using Microsoft.Win32;

namespace TransparentBrowser;

/// <summary>Wat er in het installatieprogramma gekozen is. De stand telt alleen voor wie FreeW3 voor het eerst opent, de extra onderdelen telkens als er in het installatieprogramma gekozen is.</summary>
public sealed record SetupChoice(bool Relaxed, bool Check, IReadOnlyList<string> Extras, string Picked, string Ai = "")
{
    public static SetupChoice Read()
    {
        if (!OperatingSystem.IsWindows()) return Of(null, null);
        using var key = Registry.LocalMachine.OpenSubKey(@"Software\FreeW3\Setup");
        return Of(key?.GetValue("Mode") as string, key?.GetValue("Check") as string, key?.GetValue("Extras") as string, key?.GetValue("ExtrasPicked") as string, key?.GetValue("Ai") as string);
    }

    /// <summary>Iets onbekends is altijd de veilige stand.</summary>
    public static SetupChoice Of(string? mode, string? check, string? extras = null, string? picked = null, string? ai = null) => new(mode == "relaxed", check == "yes1",
        (extras ?? "").Split(';').Where(e => e.EndsWith("=1", StringComparison.Ordinal)).Select(e => e[..^2]).ToList(), picked ?? "", ai ?? "");

    /// <summary>Wat FreeW3 nog moet ophalen: niets als deze keuze al afgehandeld is.</summary>
    public IReadOnlyList<string> Wanted(string done) => Picked.Length == 0 || Picked == done ? [] : Extras;

    /// <summary>De gekozen AI, een keer per keuze: wat je daarna in FreeW3 kiest, blijft staan.</summary>
    /// <returns>Of er iets te bewaren valt.</returns>
    public bool ApplyAi(BrowserSettings settings)
    {
        if (Ai.Length == 0 || Ai == settings.AiPicked) return false;
        settings.AiPicked = Ai;
        var id = Ai.Split('@')[0];
        if (id == AiChoice.None || AiMaker.Of(id) is { Web.Length: > 0 }) settings.AiDefault = id;
        return true;
    }

    /// <summary>Soepel: downloads gewoon op de pc, en Windows-apps mogen bestanden openen. De rest van de bescherming blijft.</summary>
    public void Apply(BrowserSettings settings)
    {
        if (Relaxed) (settings.Container, settings.WindowsApps) = (false, true);
    }
}
