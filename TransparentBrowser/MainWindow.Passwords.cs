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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException) { StatusText.Text = $"The password vault cannot be read: {ex.Message}"; return null; }
        }
    }

    /// <summary>Wachtwoorden komen er alleen in met een slot erop: anders kan elk programma onder je Windows-account ze lezen.</summary>
    private bool EnsureLock()
    {
        if (Secrets.Vault is not null) return true;
        if (MessageBox.Show(this, "FreeW3 only stores passwords behind a lock. Without one, anyone using your Windows account, and any program running under it, could read them.\n\nSet a lock now?", "Set a lock first", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes) ChangeLock();
        return Secrets.Vault is not null;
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
                Add($"{(login.User.Length > 0 ? login.User : "(no name)")}{(login.Host == here ? "" : $"   from {login.Host}")}", () => FillAsync(page, login.User, login.Password, fresh: false));
            if (menu.Items.Count == 0) Add($"Nothing saved for {here}", () => Task.CompletedTask, enabled: false);
            menu.Items.Add(new Separator());
            Add("Save what is filled in here", () => TakeAsync(page));
            Add("Make and fill in a strong password", () => FillAsync(page, "", PasswordBook.Generate(), fresh: true));
            menu.Items.Add(new Separator());
        }
        Add("All passwords", ShowPasswordsAsync);
        menu.IsOpen = true;
    }

    private async Task FillAsync(string page, string user, string password, bool fresh)
    {
        // De pagina kan intussen een andere zijn; het script kijkt het adres zelf ook nog eens na.
        if (VisiblePage is not { } core || core.Source != page) { StatusText.Text = "The page has changed. Nothing was filled in."; return; }
        try
        {
            StatusText.Text = await core.ExecuteScriptAsync(LoginScript.Fill(new Uri(page).Authority, user, password, fresh)) switch
            {
                "\"ok\"" => fresh ? "Filled in. Submit the form and then choose 'Save what is filled in here', or do so now." : "Filled in. Check it and sign in.",
                "\"naam\"" => "The user name is filled in. Continue and then click the key again for the password.",
                _ => "There is no sign-in form here that FreeW3 recognizes. Copy the password in 'All passwords'."
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { StatusText.Text = "Could not fill in."; }
    }

    private async Task TakeAsync(string page)
    {
        if (Passwords is not { } book || VisiblePage is not { } core || core.Source != page) return;
        try
        {
            using var answer = JsonDocument.Parse(await core.ExecuteScriptAsync(LoginScript.Take(new Uri(page).Authority)));
            if (answer.RootElement.ValueKind != JsonValueKind.Object) { StatusText.Text = "There is no filled-in password on this page."; return; }
            string user = answer.RootElement.GetProperty("user").GetString() ?? "", password = answer.RootElement.GetProperty("password").GetString() ?? "";
            var host = SavedLogin.HostOf(page);
            if (!EnsureLock()) { StatusText.Text = "Not saved: FreeW3 has no lock yet."; return; }
            if (MessageBox.Show(this, $"Save in the vault?\n\nSite: {host}\nUser: {(user.Length > 0 ? user : "(empty)")}", "Save password", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            StatusText.Text = book.Put(page, user, password, host) ? "Saved in the vault." : "This was already in the vault.";
            AllTabs.Select(t => t.Inner).OfType<PasswordPage>().FirstOrDefault()?.ShowList();
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Could not save: {ex.Message}"; }
    }

    private async Task ShowPasswordsAsync()
    {
        if (OnlyMain("Passwords")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is PasswordPage) is { } open) { await ShowTabAsync(open); return; }
        if (Passwords is { } book) await OpenInnerAsync(new PasswordPage(book, EnsureLock), "Passwords");
    }
}
