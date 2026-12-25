using Microsoft.Win32;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TransparentBrowser;

public sealed record LoginRow(SavedLogin Login, string Advice)
{
    public string Date => Login.Changed.ToString("dd/MM/yyyy");
    public override string ToString() => Login.ToString();
}

public partial class PasswordPage : UserControl
{
    private readonly PasswordBook _book;
    private SavedLogin? _now;

    public PasswordPage(PasswordBook book)
    {
        InitializeComponent();
        _book = book;
        Loaded += (_, _) => ShowList();
    }

    private Window Owner => Window.GetWindow(this)!;

    public void ShowList()
    {
        IntroText.Text = "Versleuteld bewaard, alleen op deze pc. Invullen doe je op de site zelf met de sleutelknop naast het adres."
            + (Secrets.Vault is null ? " Let op: er staat nog geen slot op FreeW3. Wie met jouw Windows-account werkt, kan er dus bij. Zet een slot bij Instellingen." : "");
        var text = SearchBox.Text.Trim();
        List.ItemsSource = _book.Logins.Where(l => text.Length == 0 || $"{l.Host} {l.User} {l.Name}".Contains(text, StringComparison.CurrentCultureIgnoreCase)).Select(l => new LoginRow(l, _book.Advice(l))).ToList();
        ExportButton.IsEnabled = _book.Logins.Count > 0;
        if (_until < DateTime.UtcNow) StateText.Text = _book.Logins.Count switch { 0 => "Nog geen wachtwoorden.", 1 => "1 aanmelding.", var n => $"{n} aanmeldingen." };
    }

    private DateTime _until;
    private void Say(string text) => (StateText.Text, _until) = (text, DateTime.UtcNow.AddSeconds(10));

    // ---- Eén aanmelding ----

    private void Edit(SavedLogin? login)
    {
        _now = login;
        EditPanel.IsEnabled = login is not null;
        ShowBox.IsChecked = false;
        (UrlBox.Text, UserBox.Text, NoteBox.Text) = (login?.Url ?? "", login?.User ?? "", login?.Note ?? "");
        Password = login?.Password ?? "";
        Show_Click(this, new());
    }

    private string Password
    {
        get => ShownBox.Visibility == Visibility.Visible ? ShownBox.Text : HiddenBox.Password;
        set { HiddenBox.Password = value; ShownBox.Text = ShownBox.Visibility == Visibility.Visible ? value : ""; }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        var password = Password;
        bool show = ShowBox.IsChecked == true;
        (ShownBox.Visibility, HiddenBox.Visibility) = show ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        Password = password;
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => Edit(List.SelectedItems.Count == 1 ? ((LoginRow)List.SelectedItem).Login : null);
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (_book is not null) ShowList(); }
    private void New_Click(object sender, RoutedEventArgs e) { List.SelectedItem = null; Edit(new SavedLogin { Url = "https://" }); UrlBox.Focus(); UrlBox.CaretIndex = UrlBox.Text.Length; }
    private void Make_Click(object sender, RoutedEventArgs e) { ShowBox.IsChecked = true; Show_Click(sender, e); Password = PasswordBook.Generate(); Say("Nog niet bewaard. Wijzig het ook op de site zelf."); }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_now is not { } login) return;
        var url = UrlBox.Text.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        if (SavedLogin.HostOf(url).Length == 0 || Password.Length == 0) { Say("Vul een adres en een wachtwoord in."); return; }
        var fresh = new SavedLogin { Url = url, User = UserBox.Text.Trim() };
        if (_book.Logins.Any(l => l != login && l.Key == fresh.Key)) { Say("Voor deze site en gebruiker bestaat al een aanmelding."); return; }
        if (login.Password != Password) login.Changed = DateTime.Now;
        (login.Url, login.User, login.Password, login.Note) = (url, fresh.User, Password, NoteBox.Text);
        if (!_book.Logins.Contains(login)) _book.Logins.Add(login);
        if (Keep()) Say("Bewaard.");
    }

    private bool Keep()
    {
        try { _book.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { Say($"Bewaren lukte niet: {ex.Message}"); return false; }
        ShowList();
        return true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var chosen = List.SelectedItems.OfType<LoginRow>().Select(r => r.Login).ToList();
        if (chosen.Count == 0 || MessageBox.Show(Owner, $"{(chosen.Count == 1 ? chosen[0].ToString() : $"{chosen.Count} aanmeldingen")} verwijderen?", "Wachtwoord verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _book.Logins.RemoveAll(chosen.Contains);
        Keep();
    }

    private void CopyUser_Click(object sender, RoutedEventArgs e) => Copy(UserBox.Text, "De gebruiker");
    private void CopyPassword_Click(object sender, RoutedEventArgs e) => Copy(Password, "Het wachtwoord");

    /// <summary>Buiten de klembordgeschiedenis en de cloud van Windows, en na een halve minuut weer weg.</summary>
    private void Copy(string text, string what)
    {
        if (text.Length == 0) return;
        try
        {
            var data = new DataObject(DataFormats.UnicodeText, text);
            foreach (var format in (string[])["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard"]) data.SetData(format, new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(data, false);
            Say($"{what} staat 30 seconden op het klembord.");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (_, _) => { timer.Stop(); try { if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear(); } catch (System.Runtime.InteropServices.COMException) { } };
            timer.Start();
        }
        catch (System.Runtime.InteropServices.COMException) { Say("Een ander programma houdt het klembord bezet. Probeer opnieuw."); }
    }

    // ---- Vergelijken, in twee richtingen ----

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Owner, "Maak eerst een lijst in de andere browser:\n\nChrome: chrome://password-manager/settings, Wachtwoorden exporteren\nEdge: edge://wallet/passwords, de drie puntjes, Wachtwoorden exporteren\n\nDat bestand is leesbaar voor iedereen. FreeW3 stelt voor om het na afloop te wissen.\n\nKies nu het bestand.",
                "Vergelijken", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        var dialog = new OpenFileDialog { Title = "Wachtwoordenlijst", Filter = "Lijsten|*.csv" };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            var theirs = PasswordBook.Read(File.ReadAllText(dialog.FileName), out int skipped);
            var compare = _book.Compare(theirs, skipped);
            var result = AskCompare(compare);
            if (result is not { } r) return;
            foreach (var login in r.Add) _book.Logins.Add(login);
            foreach (var (mine, other) in r.Take) (mine.Password, mine.Changed) = (other.Password, DateTime.Now);
            if (!Keep()) return;
            var back = compare.OnlyMine.Concat(compare.Different.Where(d => !r.Take.Contains(d)).Select(d => d.Mine)).ToList();
            Say($"{r.Add.Count} toegevoegd, {r.Take.Count} vervangen.");
            Wipe(dialog.FileName);
            if (back.Count > 0 && MessageBox.Show(Owner, $"{back.Count} aanmeldingen staan alleen in FreeW3 of zijn hier anders. Een lijst maken om in de andere browser in te lezen?", "Andere richting", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Export(back);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Say($"Inlezen lukte niet: {ex.Message}"); }
    }

    private (List<SavedLogin> Add, List<(SavedLogin Mine, SavedLogin Theirs)> Take)? AskCompare(LoginCompare c)
    {
        var fresh = new CheckBox { Content = $"{c.New.Count} nieuwe aanmeldingen toevoegen", IsChecked = c.New.Count > 0, IsEnabled = c.New.Count > 0 };
        var show = new CheckBox { Content = "Wachtwoorden tonen" };
        var boxes = c.Different.Select(d => new CheckBox { Tag = d, Margin = new(0, 2, 0, 2) }).ToList();
        void Texts() { foreach (var b in boxes) { var (mine, other) = ((SavedLogin, SavedLogin))b.Tag; b.Content = $"{mine.Host}   {mine.User}" + (show.IsChecked == true ? $"\nhier: {mine.Password}   bestand: {other.Password}" : ""); } }
        Texts();
        show.Click += (_, _) => Texts();
        var list = new StackPanel();
        foreach (var b in boxes) list.Children.Add(b);
        bool ok = false;
        Window? window = null;
        var go = new Button { Content = "Overnemen", IsDefault = true, Margin = new(0, 0, 8, 0) };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        go.Click += (_, _) => { ok = true; window!.Close(); };
        var panel = new StackPanel { Margin = new(20), Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 10), Text = $"{c.Same} zijn gelijk. {c.OnlyMine.Count} staan alleen in FreeW3." + (c.Skipped > 0 ? $" {c.Skipped} zonder webadres of wachtwoord, bijvoorbeeld van een app, zijn overgeslagen." : "") }, fresh } };
        if (boxes.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = $"{boxes.Count} hebben een ander wachtwoord. Vink aan waar dat uit het bestand het juiste is; de rest blijft zoals in FreeW3.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 4) });
            panel.Children.Add(show);
            panel.Children.Add(new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        }
        panel.Children.Add(new WrapPanel { Margin = new(0, 16, 0, 0), Children = { go, new Button { Content = "Annuleren", IsCancel = true } } });
        window = new Window { Title = "Verschillen", Owner = Owner, Icon = Owner.Icon, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        window.ShowDialog();
        return ok ? (fresh.IsChecked == true ? c.New : [], boxes.Where(b => b.IsChecked == true).Select(b => ((SavedLogin, SavedLogin))b.Tag).ToList()) : null;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var chosen = List.SelectedItems.OfType<LoginRow>().Select(r => r.Login).ToList();
        Export(chosen.Count > 1 ? chosen : _book.Logins);
    }

    private void Export(IReadOnlyCollection<SavedLogin> logins)
    {
        if (MessageBox.Show(Owner, $"FreeW3 zet {logins.Count} wachtwoorden LEESBAAR in een bestand. Iedereen die erbij kan, heeft ze. Lees het meteen in bij Chrome of Edge; daarna wist FreeW3 het.\n\nDoorgaan?", "Leesbaar bestand", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var dialog = new SaveFileDialog { Title = "Wachtwoorden uitvoeren", Filter = "Lijsten|*.csv", FileName = "wachtwoorden.csv" };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, PasswordBook.Write(logins), new UTF8Encoding(false));
            MessageBox.Show(Owner, "Lees het bestand nu in bij Chrome of Edge, bij de instellingen van de wachtwoorden.\n\nKlik pas op OK als dat klaar is.", "Nu inlezen", MessageBoxButton.OK, MessageBoxImage.Information);
            Wipe(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"Uitvoeren lukte niet: {ex.Message}"); }
    }

    private void Wipe(string path)
    {
        if (!File.Exists(path) || MessageBox.Show(Owner, $"{Path.GetFileName(path)} wissen? Alle wachtwoorden staan er leesbaar in.\n\nHet gaat niet naar de Prullenbak. Op een ssd kunnen er resten blijven tot de schijf die plaats hergebruikt.", "Leesbaar bestand wissen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None)) { var noise = new byte[file.Length]; RandomNumberGenerator.Fill(noise); file.Write(noise); file.Flush(true); }
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"Wissen lukte niet, doe het zelf: {ex.Message}"); }
    }
}
