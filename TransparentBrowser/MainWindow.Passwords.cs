using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// De sleutelknop: invullen en bewaren op de open pagina. FreeW3 vult nooit iets in zonder dat je klikt.
public partial class MainWindow
{
    private PasswordBook? _passwords;

    private PasswordBook? Passwords
    {
        get
        {
            if (_passwords is not null) return _passwords;
            try { return _passwords = PasswordBook.Load(Path.Combine(DataFolder, "wachtwoorden.dat")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException) { StatusText.Text = $"De wachtwoordkluis is niet te lezen: {ex.Message}"; return null; }
        }
    }

    private void Key_Click(object sender, RoutedEventArgs e)
    {
        if (Passwords is not { } book) return;
        var menu = new ContextMenu { PlacementTarget = KeyButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FontFamily = SystemFonts.MessageFontFamily, FontSize = 14 };
        void Add(string text, Func<Task> action, bool enabled = true) { var item = new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = enabled }; item.Click += async (_, _) => await action(); System.Windows.Automation.AutomationProperties.SetName(item, text); menu.Items.Add(item); }
        if (VisiblePage is { } core)
        {
            var page = core.Source;
            var here = SavedLogin.HostOf(page);
            foreach (var login in book.For(page).Take(12))
                Add($"{(login.User.Length > 0 ? login.User : "(zonder naam)")}{(login.Host == here ? "" : $"   van {login.Host}")}", () => FillAsync(page, login.User, login.Password, fresh: false));
            if (menu.Items.Count == 0) Add($"Niets bewaard voor {here}", () => Task.CompletedTask, enabled: false);
            menu.Items.Add(new Separator());
            Add("Bewaren wat hier ingevuld is", () => TakeAsync(page));
            Add("Sterk wachtwoord maken en invullen", () => FillAsync(page, "", PasswordBook.Generate(), fresh: true));
            menu.Items.Add(new Separator());
        }
        Add("Alle wachtwoorden", ShowPasswordsAsync);
        menu.IsOpen = true;
    }

    private async Task FillAsync(string page, string user, string password, bool fresh)
    {
        // De pagina kan intussen een andere zijn; het script kijkt het adres zelf ook nog eens na.
        if (VisiblePage is not { } core || core.Source != page) { StatusText.Text = "De pagina is veranderd. Er is niets ingevuld."; return; }
        try
        {
            StatusText.Text = await core.ExecuteScriptAsync(LoginScript.Fill(new Uri(page).Authority, user, password, fresh)) switch
            {
                "\"ok\"" => fresh ? "Ingevuld. Verstuur het formulier en kies daarna 'Bewaren wat hier ingevuld is', of doe dat nu." : "Ingevuld. Kijk het na en meld je aan.",
                "\"naam\"" => "De gebruiker is ingevuld. Ga verder en klik daarna opnieuw op de sleutel voor het wachtwoord.",
                _ => "Hier staat geen aanmeldformulier dat FreeW3 herkent. Kopieer het wachtwoord bij 'Alle wachtwoorden'."
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { StatusText.Text = "Invullen lukte niet."; }
    }

    private async Task TakeAsync(string page)
    {
        if (Passwords is not { } book || VisiblePage is not { } core || core.Source != page) return;
        try
        {
            using var answer = JsonDocument.Parse(await core.ExecuteScriptAsync(LoginScript.Take(new Uri(page).Authority)));
            if (answer.RootElement.ValueKind != JsonValueKind.Object) { StatusText.Text = "Er staat geen ingevuld wachtwoord op deze pagina."; return; }
            string user = answer.RootElement.GetProperty("user").GetString() ?? "", password = answer.RootElement.GetProperty("password").GetString() ?? "";
            var host = SavedLogin.HostOf(page);
            if (MessageBox.Show(this, $"Bewaren in de kluis?\n\nSite: {host}\nGebruiker: {(user.Length > 0 ? user : "(leeg)")}", "Wachtwoord bewaren", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            StatusText.Text = book.Put(page, user, password, host) ? "Bewaard in de kluis." : "Dit stond al zo in de kluis.";
            AllTabs.Select(t => t.Inner).OfType<PasswordPage>().FirstOrDefault()?.ShowList();
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Bewaren lukte niet: {ex.Message}"; }
    }

    private async Task ShowPasswordsAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is PasswordPage) is { } open) { await ShowTabAsync(open); return; }
        if (Passwords is { } book) await OpenInnerAsync(new PasswordPage(book), "Wachtwoorden");
    }
}
