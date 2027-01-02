using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace TransparentBrowser;

/// <summary>Eén tabblad. De WebView wordt pas gemaakt als het tabblad voor het eerst getoond wordt.</summary>
public sealed class BrowserTab(string? url) : INotifyPropertyChanged
{
    private string _title = "New tab";
    private ImageSource? _icon;

    public string? StartUrl { get; } = url;
    public WebView2? View { get; set; }

    /// <summary>Een hulpmiddel of de geschiedenis in plaats van een website; dat overleeft een herstart van de motor.</summary>
    public System.Windows.FrameworkElement? Inner { get; init; }
    public ToolPage? Page => Inner as ToolPage;
    public string Glyph => Page?.Tool.Icon ?? (Inner switch { HistoryPage => "\uE81C", CookiePage => "\uE8EC", FavoritesPage => "\uE728", FirewallPage => "\uEA18", ComponentsPage => "\uE74C", FilesPage => "\uE8B7", PlayerPage => "\uE768", TorrentPage => "\uE896", IrcPage => "\uE8BD", PasswordPage => "\uE8D7", SshPage => "\uE756", ConfigPage => "\uE9E9", FiltersPage => "\uE71C", RightsPage => "\uE8D7", ScanPage => "\uE9D9", ConnectionsPage => "\uE753", AiPage or AiChatPage => "\uE99A", _ => "" });

    /// <summary>Het eigen venster, als dit tabblad losgemaakt is.</summary>
    public TabWindow? Float { get; set; }

    /// <summary>De pagina zelf heeft volledig scherm gevraagd.</summary>
    public bool PageIsFull { get; set; }

    /// <summary>De laatste regel van dit tabblad in de geschiedenis.</summary>
    public HistoryEntry? Visit { get; set; }
    public CoreWebView2? Core => View?.CoreWebView2;
    public Task? Ready { get; set; }
    public string MainNavigation { get; set; } = "";
    public int Blocked { get; set; }
    /// <summary>Video's die deze pagina ophaalde, de laatste achteraan.</summary>
    public List<FoundVideo> Videos { get; } = [];

    /// <summary>Wat de server op de pagina zelf antwoordde, en hoe de verbinding beveiligd is (alleen bekend in Pro Mode).</summary>
    public SiteAnswer? Answer { get; set; }
    public string Security { get; set; } = "";

    /// <summary>Door de firewall geweigerd op deze pagina, en de code van de uitlegpagina als de pagina zelf geweigerd is.</summary>
    public int Refused { get; set; }
    /// <summary>Het geweigerde doel van een doorverwijzing; wordt opnieuw geopend zodra de afgebroken navigatie klaar is.</summary>
    public string? RefusedRedirect { get; set; }

    /// <summary>Het script dat open verbindingen naar het thuisnetwerk weigert.</summary>
    public string SocketScript { get; set; } = "";
    public string? SocketScriptId { get; set; }
    /// <summary>Het script tegen herkenning.</summary>
    public string ShieldScript { get; set; } = "";
    public string? ShieldScriptId { get; set; }
    /// <summary>In de pdf-lezer gewijzigd en nog niet bewaard.</summary>
    public bool Unsaved { get; set; }
    /// <summary>De navigatie is afgebroken omdat onze eigen lezer het bestand opent.</summary>
    public bool TakenOver { get; set; }
    /// <summary>Deze ene download doet de motor zelf.</summary>
    public string LeaveDownload { get; set; } = "";
    /// <summary>Per site het script tegen reclame dat klaarstaat, de laatst gebruikte achteraan.</summary>
    public Dictionary<string, AdScript> AdScripts { get; } = [];
    public sealed record AdScript(string Text) { public List<(string Session, Task<string> Added)> Places { get; } = []; }
    /// <summary>De lijnen naar ingebedde kaders van andere sites.</summary>
    public HashSet<string> Frames { get; } = [];
    /// <summary>De vertaling die op deze pagina loopt.</summary>
    public PageTranslation? Translation { get; set; }
    /// <summary>De navigatie werd een download: geen fout dus, en de pagina bleef staan.</summary>
    public bool Caught { get; set; }
    /// <summary>De browser kan de video in dit tabblad niet of niet helemaal afspelen.</summary>
    public bool NeedsVlc { get; set; }
    public string LoggedFailure { get; set; } = "";
    public string FirewallCode { get; set; } = "";
    public FirewallReason FirewallReason { get; set; }

    /// <summary>Gesloten of door een herstart vervangen: nog wachtende events worden genegeerd.</summary>
    public bool IsClosed { get; set; }

    /// <summary>Verzoeken die nog op toestemming wachten; elke actie blokkeert er één.</summary>
    public List<Action> Waiting { get; } = [];

    /// <summary>
    /// Sluit het tabblad af voor verdere events. Moet vóór het opruimen van de WebView: een verzoek dat dan nog wacht,
    /// laat de motor anders soms toch vertrekken.
    /// </summary>
    public void Shut()
    {
        IsClosed = true;
        Translation?.Stop.Cancel();
        foreach (var block in Waiting.ToArray()) block();
        Waiting.Clear();
    }

    /// <summary>De pagina staat stil tot je ze weer bekijkt.</summary>
    public bool Sleeping { get => _sleeping; set { _sleeping = value; Changed(); Changed(nameof(Tip)); } }
    private bool _sleeping;
    public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    public string Tip => Sleeping ? $"{Title}\nAsleep to save memory. Click to go on." : Title;

    /// <summary>Geopend voor een vraag aan deze AI.</summary>
    public AiMaker? Ai { get; set; }

    /// <summary>De laatste vraag voor dit tabblad; een nieuwere vervangt een die nog wacht.</summary>
    public int Question { get; set; }

    /// <summary>Onzichtbare pagina van een hulpmiddel.</summary>
    public bool ForTool { get; init; }

    public string Title { get => _title; set { _title = value; Changed(); Changed(nameof(Tip)); } }
    public ImageSource? Icon { get => _icon; set { _icon = value; Changed(); } }

    /// <summary>Het adres om het tabblad na een herstart van de motor te heropenen.</summary>
    public string? CurrentUrl => Core?.Source is { } source && source.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? source : StartUrl;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public override string ToString() => Title; // Ook wat een schermlezer voorleest.
}
