using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public partial class IrcPage : UserControl
{
    /// <summary>Een kanaal, een privégesprek, of de server zelf (lege naam).</summary>
    private sealed class Room(string name) : INotifyPropertyChanged
    {
        private int _unread;
        public string Name => name;
        public StringBuilder Text { get; } = new();
        public SortedSet<string> Users { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string Topic { get; set; } = "";
        public int Unread { get => _unread; set { _unread = value; PropertyChanged?.Invoke(this, new(nameof(Shown))); } }
        public string Shown => (name.Length == 0 ? "Server" : name) + (_unread > 0 ? $" ({_unread})" : "");
        public event PropertyChangedEventHandler? PropertyChanged;
        public override string ToString() => Shown;
    }

    private readonly BrowserSettings _settings;
    private readonly Func<(bool Allowed, VpnRoute? Route)> _route;
    private readonly ObservableCollection<Room> _rooms = new();
    private IrcClient? _client;

    public IrcPage(BrowserSettings settings, Func<(bool, VpnRoute?)> route)
    {
        InitializeComponent();
        (_settings, _route) = (settings, route);
        (ServerBox.Text, PortBox.Text, NickBox.Text, ChannelsBox.Text, SecureBox.IsChecked) = (settings.IrcServer, settings.IrcPort.ToString(), settings.IrcNick, settings.IrcChannels, settings.IrcSecure);
        Rooms.ItemsSource = _rooms;
        Rooms.DisplayMemberPath = nameof(Room.Shown);
    }

    public bool Connected => _client is not null;
    public void Stop(string? why = null) { _client?.Dispose(); _client = null; Leave(why ?? ""); }

    private void Secure_Click(object sender, RoutedEventArgs e) { if (PortBox.Text is "6667" or "6697") PortBox.Text = SecureBox.IsChecked == true ? "6697" : "6667"; }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        string server = ServerBox.Text.Trim(), nick = NickBox.Text.Trim();
        if (Uri.CheckHostName(server) == UriHostNameType.Unknown) { StateText.Text = "Dit serveradres klopt niet. Gebruik bijvoorbeeld irc.libera.chat."; return; }
        if (!int.TryParse(PortBox.Text, out int port) || port is < 1 or > 65535) { StateText.Text = "De poort klopt niet; versleuteld is dat meestal 6697."; return; }
        if (!IrcClient.IsNick(nick)) { StateText.Text = "Kies een bijnaam zonder spaties die met een letter begint."; return; }
        bool secure = SecureBox.IsChecked == true;
        if (!secure && PasswordBox.Password.Length > 0) { StateText.Text = "Zonder versleutelde verbinding kan iedereen onderweg je wachtwoord lezen. Zet TLS aan."; return; }
        var (allowed, route) = _route();
        if (!allowed) { StateText.Text = "De VPN staat aan maar is niet verbonden. Er wordt niets verstuurd."; return; }
        (_settings.IrcServer, _settings.IrcPort, _settings.IrcNick, _settings.IrcChannels, _settings.IrcSecure) = (server, port, nick, ChannelsBox.Text.Trim(), secure);
        _settings.Save();
        ConnectButton.IsEnabled = false;
        StateText.Text = "Verbinden…";
        var client = new IrcClient();
        client.Received += message => { if (client == _client) Handle(message); };
        client.Closed += why => { if (client == _client) Stop(why); };
        _client = client;
        try
        {
            var login = new IrcLogin(server, port, secure, nick, PasswordBox.Password, ChannelsBox.Text);
            PasswordBox.Clear();
            await client.ConnectAsync(login, route);
            _rooms.Clear();
            _rooms.Add(new Room(""));
            Rooms.SelectedIndex = 0;
            (LoginPanel.Visibility, ChatPanel.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            StateText.Text = $"Verbonden met {server}{(secure ? ", versleuteld" : ", NIET versleuteld")}{(route is null ? "" : ", door de VPN")}.";
            InputBox.Focus();
        }
        catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException or OperationCanceledException or ObjectDisposedException)
        {
            client.Dispose();
            _client = null;
            StateText.Text = ex is OperationCanceledException ? "De server antwoordt niet." : ex is AuthenticationException ? "Het certificaat van de server klopt niet. Er is niets verstuurd." : $"Verbinden lukte niet: {ex.Message}";
        }
        finally { ConnectButton.IsEnabled = true; }
    }

    private void Leave_Click(object sender, RoutedEventArgs e) => Stop();
    private void Leave(string why)
    {
        (LoginPanel.Visibility, ChatPanel.Visibility) = (Visibility.Visible, Visibility.Collapsed);
        StateText.Text = why.Length > 0 ? $"Verbinding gesloten: {why}" : "Niet verbonden.";
    }

    private Room Find(string name)
    {
        var room = _rooms.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (room is null) _rooms.Add(room = new Room(name));
        return room;
    }

    private void Add(Room room, string line, bool counts = false)
    {
        line = $"{DateTime.Now:HH:mm}  {IrcMessage.Plain(line)}\n";
        room.Text.Append(line);
        if (room.Text.Length > 400_000) room.Text.Remove(0, 100_000); // Alleen in het geheugen; er komt geen gesprek op schijf.
        if (Rooms.SelectedItem == room) { TextBox.AppendText(line); TextBox.ScrollToEnd(); }
        else if (counts) room.Unread++;
    }

    private static string Bare(string user) => user.TrimStart('~', '&', '@', '%', '+');

    private void Handle(IrcMessage m)
    {
        var a = m.Args;
        bool me = m.Nick.Equals(_client!.Nick, StringComparison.OrdinalIgnoreCase);
        switch (m.Command)
        {
            case "PRIVMSG" or "NOTICE" when a.Length > 1:
                bool channel = a[0].StartsWith('#') || a[0].StartsWith('&');
                if (m.Last.StartsWith('\x01') && !m.Last.StartsWith("\x01" + "ACTION ")) return; // Vragen naar je versie of tijd: niet beantwoorden.
                var text = m.Last.StartsWith('\x01') ? $"* {m.Nick} {m.Last[8..].TrimEnd('\x01')}" : $"<{m.Nick}> {m.Last}";
                Add(channel ? Find(a[0]) : m.Command == "NOTICE" || !m.From.Contains('!') ? _rooms[0] : Find(m.Nick), text, counts: m.Command == "PRIVMSG");
                break;
            case "JOIN" when a.Length > 0:
                var joined = Find(a[0]);
                joined.Users.Add(m.Nick);
                Add(joined, $"→ {m.Nick} komt binnen");
                if (me) Rooms.SelectedItem = joined;
                ShowUsers(joined);
                break;
            case "PART" when a.Length > 0:
                if (me) { if (_rooms.FirstOrDefault(r => r.Name.Equals(a[0], StringComparison.OrdinalIgnoreCase)) is { } left) { _rooms.Remove(left); Rooms.SelectedIndex = 0; } }
                else Gone(Find(a[0]), m.Nick, "gaat weg");
                break;
            case "KICK" when a.Length > 1: Gone(Find(a[0]), a[1], $"is buitengezet door {m.Nick}: {m.Last}"); break;
            case "QUIT": foreach (var room in _rooms.Where(r => r.Users.Any(u => Bare(u).Equals(m.Nick, StringComparison.OrdinalIgnoreCase))).ToList()) Gone(room, m.Nick, "is weg"); break;
            case "NICK":
                foreach (var room in _rooms.Where(r => r.Users.RemoveWhere(u => Bare(u).Equals(m.Nick, StringComparison.OrdinalIgnoreCase)) > 0).ToList()) { room.Users.Add(m.Last); Add(room, $"{m.Nick} heet nu {m.Last}"); ShowUsers(room); }
                break;
            case "332" when a.Length > 2: SetTopic(Find(a[1]), m.Last); break;
            case "TOPIC" when a.Length > 1: SetTopic(Find(a[0]), m.Last); break;
            case "353" when a.Length > 3: foreach (var user in m.Last.Split(' ', StringSplitOptions.RemoveEmptyEntries)) { var names = Find(a[2]); names.Users.RemoveWhere(u => Bare(u).Equals(Bare(user), StringComparison.OrdinalIgnoreCase)); names.Users.Add(user); } break;
            case "366" when a.Length > 1: ShowUsers(Find(a[1])); break;
            case "MODE" or "CAP" or "333" or "PONG" or "AUTHENTICATE": break;
            default: Add(_rooms[0], string.Join(" ", a.Skip(a.Length > 1 ? 1 : 0))); break;
        }
    }

    private void Gone(Room room, string nick, string what)
    {
        room.Users.RemoveWhere(u => Bare(u).Equals(nick, StringComparison.OrdinalIgnoreCase));
        Add(room, $"← {nick} {what}");
        ShowUsers(room);
    }

    private void SetTopic(Room room, string text) { room.Topic = IrcMessage.Plain(text); if (Rooms.SelectedItem == room) TopicText.Text = room.Topic; }
    private void ShowUsers(Room room) { if (Rooms.SelectedItem == room) Users.ItemsSource = room.Users.ToList(); }

    private void Rooms_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Rooms.SelectedItem is not Room room) return;
        room.Unread = 0;
        TextBox.Text = room.Text.ToString();
        TextBox.ScrollToEnd();
        TopicText.Text = room.Topic;
        ShowUsers(room);
        InputBox.Focus();
    }

    private void Users_DoubleClick(object sender, MouseButtonEventArgs e) { if (Users.SelectedItem is string user) Rooms.SelectedItem = Find(Bare(user)); }

    private async void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _client is not { } client || Rooms.SelectedItem is not Room room) return;
        var text = InputBox.Text.Trim();
        InputBox.Clear();
        if (text.Length == 0) return;
        try
        {
            if (!text.StartsWith('/') || text.StartsWith("//")) { await SayAsync(client, room.Name, text.StartsWith("//") ? text[1..] : text); return; }
            var parts = text[1..].Split(' ', 2);
            var rest = parts.Length > 1 ? parts[1].Trim() : "";
            switch (parts[0].ToLowerInvariant())
            {
                case "join" or "j" when rest.Length > 0: await client.SendAsync($"JOIN {(rest[0] is '#' or '&' ? rest : "#" + rest)}"); break;
                case "part" or "leave": if (room.Name.StartsWith('#')) await client.SendAsync($"PART {(rest.StartsWith('#') ? rest : room.Name)}"); else if (room.Name.Length > 0) { _rooms.Remove(room); Rooms.SelectedIndex = 0; } break;
                case "msg" or "query" when rest.Split(' ', 2) is [var to, var words]: await SayAsync(client, to, words); break;
                case "me" when rest.Length > 0 && room.Name.Length > 0: await client.SendAsync($"PRIVMSG {room.Name} :\x01" + $"ACTION {rest}\x01"); Add(room, $"* {client.Nick} {rest}"); break;
                case "nick" when IrcClient.IsNick(rest): await client.SendAsync($"NICK {rest}"); break;
                case "quit": Stop(); break;
                default: StateText.Text = "Ken ik niet. Gebruik /join #kanaal, /msg naam tekst, /me doet iets, /nick naam, /part of /quit."; break;
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { StateText.Text = "Versturen lukte niet."; }
    }

    private async Task SayAsync(IrcClient client, string to, string text)
    {
        if (to.Length == 0 || to.Contains(' ')) { StateText.Text = "Kies eerst een kanaal of gesprek."; return; }
        foreach (var piece in IrcClient.Pieces(text))
        {
            await client.SendAsync($"PRIVMSG {to} :{piece}");
            Add(Find(to), $"<{client.Nick}> {piece}");
        }
    }
}
