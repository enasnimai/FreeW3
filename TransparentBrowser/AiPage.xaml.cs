using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Kiezen welke AI je helpt, en koppelingen met een API beheren.</summary>
public partial class AiPage : UserControl
{
    private sealed record Option(string Id, string Text) { public override string ToString() => Text; }

    private readonly AiActions _do;
    private CancellationTokenSource? _busy;
    private AiLink? _editing; // null: een nieuwe.
    private bool _filling;

    public AiPage(AiActions actions)
    {
        _do = actions;
        InitializeComponent();
        MakerBox.ItemsSource = AiMaker.All.Where(m => m.Api.Length > 0 || m.Id == AiMaker.Own).Select(m => new Option(m.Id, m.Id == AiMaker.Own ? "Own address (Ollama, LM Studio and others)" : m.Name)).ToList();
        TasksPart.IsExpanded = _do.Settings.AiTasks.Count > 0;
        IsVisibleChanged += (_, _) => { if (IsVisible && _busy is null) ShowAll(); }; // De teller loopt elders door.
        ShowAll();
    }

    public void Stop() => _busy?.Cancel();

    private List<Option> Options(bool follow)
    {
        List<Option> list = [];
        if (follow) list.Add(new("", "Same as My AI"));
        list.AddRange(_do.Book().Links.Select(l => new Option(l.Id, $"{l.Name}, in FreeW3 ({l.Model})")));
        list.AddRange(AiMaker.All.Where(m => m.Web.Length > 0).Select(m => new Option(m.Id, $"{m.Name}, on its website")));
        list.Add(new(AiChoice.None, "None"));
        return list;
    }

    private void ShowAll()
    {
        _filling = true;
        var options = Options(false);
        DefaultBox.ItemsSource = options;
        DefaultBox.SelectedItem = options.FirstOrDefault(o => o.Id == _do.Settings.AiDefault);
        TaskList.Children.Clear();
        foreach (var (id, name) in AiChoice.Tasks)
        {
            var choices = Options(true);
            var box = new ComboBox { ItemsSource = choices };
            AutomationProperties.SetName(box, name);
            AutomationProperties.SetAutomationId(box, "Task_" + id);
            box.SelectedItem = choices.FirstOrDefault(o => o.Id == _do.Settings.AiTasks.GetValueOrDefault(id, ""));
            box.SelectionChanged += (_, _) =>
            {
                if (_filling || box.SelectedItem is not Option chosen) return;
                if (chosen.Id.Length == 0) _do.Settings.AiTasks.Remove(id); else _do.Settings.AiTasks[id] = chosen.Id;
                _do.Changed();
            };
            var text = new TextBlock { Text = name, Width = 220, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(text, Dock.Left);
            TaskList.Children.Add(new DockPanel { Margin = new(0, 0, 0, 6), Children = { text, box } });
        }
        _filling = false;
        ShowCards();
    }

    private void Default_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || DefaultBox.SelectedItem is not Option chosen) return;
        _do.Settings.AiDefault = chosen.Id;
        _do.Changed();
        AiPageState.Text = chosen.Id == AiChoice.None ? "FreeW3 no longer shows buttons for an AI, except for tasks where you chose one." : "";
    }

    private void ShowCards()
    {
        Cards.Children.Clear();
        var links = _do.Book().Links;
        NoLinks.Visibility = links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var link in links)
        {
            AiMeter.Roll(link, DateTime.Now);
            var buttons = new WrapPanel { Margin = new(0, 10, 0, 0) };
            void Add(string id, string text, Action action)
            {
                var button = new Button { Content = text, Margin = new(0, 0, 8, 0), IsEnabled = _busy is null };
                AutomationProperties.SetAutomationId(button, id);
                AutomationProperties.SetName(button, $"{text}: {link.Name}");
                button.Click += (_, _) => action();
                buttons.Children.Add(button);
            }
            Add("AiEdit", "Change", () => Edit(link));
            Add("AiRemove", "Remove", () => Remove(link));
            var meter = new TextBlock { Text = AiMeter.Text(link), TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 0) };
            AutomationProperties.SetAutomationId(meter, "AiMeter");
            double part = AiMeter.Part(link);
            if (part >= 0.8) meter.SetResourceReference(TextBlock.ForegroundProperty, part >= 1 ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush");
            var panel = new StackPanel { Children = { new TextBlock { Text = $"{link.Name} · {link.Model}", FontSize = 16, FontWeight = FontWeights.SemiBold }, meter } };
            if (part > 0)
            {
                var bar = new ProgressBar { Height = 5, Maximum = 1, Value = Math.Min(1, part), Margin = new(0, 8, 0, 0) };
                AutomationProperties.SetName(bar, "Used of your limit");
                panel.Children.Add(bar);
            }
            panel.Children.Add(buttons);
            var card = new Border { Child = panel, Padding = new(16), Margin = new(0, 0, 0, 12), CornerRadius = new(8), BorderThickness = new(1) };
            card.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
            card.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
            Cards.Children.Add(card);
        }
    }

    private void Remove(AiLink link)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Remove the connection with {link.Name}? FreeW3 then erases the key. At the service itself the key stays valid until you withdraw it there.", "Remove connection", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (_editing == link) CloseForm();
        bool chosen = _do.Settings.AiDefault == link.Id;
        _do.Book().Links.Remove(link);
        if (!Keep()) { _do.Book().Links.Add(link); return; }
        AiChoice.Forget(_do.Settings, link.Id);
        _do.Changed();
        ShowAll();
        AiPageState.Text = chosen ? $"{link.Name} is removed. You have no AI now; choose another one under My AI." : $"{link.Name} is removed.";
    }

    private bool Keep()
    {
        try { _do.Book().Save(); return true; }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { AiPageState.Text = $"Could not save: {ex.Message}"; return false; }
    }

    // ---- Toevoegen en wijzigen ----

    private void Add_Click(object sender, RoutedEventArgs e) { if (_do.Allowed()) Edit(null); else AiPageState.Text = "FreeW3 keeps a key only behind a lock, and not in Privacy."; }

    private void Edit(AiLink? link)
    {
        _editing = link;
        var from = link ?? new AiLink { Maker = "claude" };
        MakerBox.SelectedItem = MakerBox.Items.Cast<Option>().First(o => o.Id == from.Maker);
        OwnAddressBox.Text = from.Address;
        KeyBox.Clear();
        ModelBox.ItemsSource = null;
        ModelBox.Text = from.Model;
        QuestionsBox.Text = from.MaxQuestions > 0 ? $"{from.MaxQuestions}" : "";
        string Money(decimal value) => value > 0 ? value.ToString("0.####", CultureInfo.CurrentCulture) : "";
        (EuroBox.Text, PriceInBox.Text, PriceOutBox.Text) = (Money(from.MaxEuro), Money(from.PriceIn), Money(from.PriceOut));
        AiPageState.Text = "";
        Form.Visibility = Visibility.Visible;
        Maker_Changed(this, null!);
        Form.BringIntoView();
        MakerBox.Focus();
    }

    private void CloseForm() { _editing = null; KeyBox.Clear(); Form.Visibility = Visibility.Collapsed; }
    private void Cancel_Click(object sender, RoutedEventArgs e) { Stop(); CloseForm(); }

    private string ChosenMaker => (MakerBox.SelectedItem as Option)?.Id ?? "";

    private void Maker_Changed(object sender, SelectionChangedEventArgs e)
    {
        bool own = ChosenMaker == AiMaker.Own;
        AddressPart.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        KeyPageButton.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
        ModelBox.ItemsSource = null;
        KeyText.Text = _editing is { Key.Length: > 0 } ? "Key. Leave this empty to keep the key you have." : own ? "Key, if that AI asks for one." : "Key (API key). FreeW3 stores it encrypted behind your lock and never shows it again.";
    }

    private void KeyPage_Click(object sender, RoutedEventArgs e) { if (AiMaker.Of(ChosenMaker) is { Keys.Length: > 0 } maker) _do.Open(maker.Keys); }

    /// <summary>Leest het formulier. De oude sleutel gaat nooit mee naar een ander adres dan waarvoor je hem gaf.</summary>
    private AiLink Read(bool complete)
    {
        var maker = ChosenMaker;
        var address = maker == AiMaker.Own ? AiClient.CleanAddress(OwnAddressBox.Text) : "";
        var key = KeyBox.Password.Trim();
        if (key.Any(c => c is < '!' or > '~')) throw new FormatException("A key has no spaces or special letters. Copy it again.");
        bool same = _editing is not null && _editing.Maker == maker && _editing.Address == address;
        if (key.Length == 0 && same) key = _editing!.Key;
        if (key.Length == 0 && maker != AiMaker.Own) throw new FormatException("Fill in the key first. You make one at the service with the button next to it.");
        var link = new AiLink { Maker = maker, Address = address, Key = key, Model = ModelBox.Text.Trim(), Name = maker == AiMaker.Own ? new Uri(address) is var place && place.Port == 11434 ? "Ollama" : place.Port == 1234 ? "LM Studio" : place.Host : AiMaker.Of(maker)!.Name };
        if (!complete) return link;
        if (link.Model.Length is 0 or > 200) throw new FormatException("Choose a model. The button next to it gets the list.");
        link.MaxQuestions = Amount(QuestionsBox, "Questions") is var n && n == Math.Floor(n) && n <= 1_000_000 ? (int)n : throw new FormatException("Questions: fill in a whole number.");
        (link.MaxEuro, link.PriceIn, link.PriceOut) = (Amount(EuroBox, "Euro"), Amount(PriceInBox, "Price in"), Amount(PriceOutBox, "Price out"));
        if (link.MaxEuro > 0 && (link.PriceIn == 0 || link.PriceOut == 0)) throw new FormatException("For a limit in euro, FreeW3 needs both prices per million tokens. You find them on the website of the service.");
        return link;
    }

    private static decimal Amount(TextBox box, string name)
    {
        var text = box.Text.Trim().TrimStart('€').Trim().Replace(',', '.');
        if (text.Length == 0) return 0;
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value <= 1_000_000 ? value : throw new FormatException($"{name}: fill in a number, such as 5 or 2,50.");
    }

    private async void Models_Click(object sender, RoutedEventArgs e)
    {
        if (_busy is not null) { Stop(); return; }
        try
        {
            var link = Read(complete: false);
            using var http = _do.Http(link);
            if (http is null) { AiPageState.Text = "The VPN is on but not connected."; return; }
            using var stop = _busy = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            (ModelsButton.Content, SaveButton.IsEnabled) = ("Stop", false);
            AiPageState.Text = $"Asking {link.Name}…";
            var models = await new AiClient(http, link).ModelsAsync(stop.Token);
            if (ChosenMaker != link.Maker) return;
            var typed = ModelBox.Text;
            ModelBox.ItemsSource = models;
            ModelBox.Text = typed;
            AiPageState.Text = models.Count == 0 ? "It works, but there are no models yet." : $"It works. Choose one of {models.Count} models.";
        }
        catch (AiRefusedException ex) { AiPageState.Text = ex.Message; }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { AiPageState.Text = ex is OperationCanceledException ? "Stopped, or no answer in time." : ex.Message; }
        finally { _busy = null; (ModelsButton.Content, SaveButton.IsEnabled) = ("Get the list", true); }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var link = Read(complete: true);
            if (_editing is null && !_do.Allowed()) { AiPageState.Text = "FreeW3 keeps a key only behind a lock, and not in Privacy."; return; }
            var links = _do.Book().Links;
            if (_editing is { } old)
            {
                if (!links.Contains(old)) old = links.FirstOrDefault(l => l.Id == old.Id) ?? throw new FormatException("This connection is no longer there.");
                // De teller blijft staan: anders kon je een grens per ongeluk op nul zetten.
                (old.Maker, old.Address, old.Key, old.Model, old.Name, old.MaxQuestions, old.MaxEuro, old.PriceIn, old.PriceOut) = (link.Maker, link.Address, link.Key, link.Model, link.Name, link.MaxQuestions, link.MaxEuro, link.PriceIn, link.PriceOut);
                if (!Keep()) return;
            }
            else
            {
                links.Add(link);
                if (!Keep()) { links.Remove(link); return; }
                if (links.Count == 1) _do.Settings.AiDefault = link.Id; // Daarvoor maak je er een.
            }
            CloseForm();
            _do.Changed();
            ShowAll();
            AiPageState.Text = $"Saved. {(_do.Settings.AiDefault == link.Id ? $"{link.Name} is now your AI." : "")}".Trim();
        }
        catch (FormatException ex) { AiPageState.Text = ex.Message; }
    }
}
