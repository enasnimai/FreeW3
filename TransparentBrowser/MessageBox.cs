using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TransparentBrowser;

/// <summary>
/// Een melding of vraag in het uiterlijk van FreeW3. Heet zoals die van Windows en neemt binnen FreeW3 haar plaats in.
/// De knoppen hebben dezelfde nummers als bij Windows: 1 of 2 voor OK, 2 Cancel, 6 Yes, 7 No.
/// </summary>
public static class MessageBox
{
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint kind);

    public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult preferred = MessageBoxResult.None) =>
        Show(null, text, title, buttons, image, preferred);

    public static MessageBoxResult Show(Window? owner, string text, string title, MessageBoxButton buttons, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult preferred = MessageBoxResult.None)
    {
        // Het hulpprogramma met beheerdersrechten en een afsluitend FreeW3 hebben geen eigen vensters: dan die van Windows.
        if (Application.Current is not { } app || !app.CheckAccess() || app.Dispatcher.HasShutdownStarted) return System.Windows.MessageBox.Show(text, title, buttons, image, preferred);

        MessageBoxResult[] choices = buttons switch
        {
            MessageBoxButton.YesNo => [MessageBoxResult.Yes, MessageBoxResult.No],
            MessageBoxButton.YesNoCancel => [MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel],
            MessageBoxButton.OKCancel => [MessageBoxResult.OK, MessageBoxResult.Cancel],
            _ => [MessageBoxResult.OK]
        };
        // Weggeklikt of Esc: altijd de voorzichtige keuze, dus nooit Yes.
        var answer = choices[^1];
        if (!choices.Contains(preferred)) preferred = choices[0];

        var window = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 380, MaxWidth = 600, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner is null, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        if (owner is { IsVisible: true }) (window.Owner, window.Icon, window.WindowStartupLocation) = (owner, owner.Icon, WindowStartupLocation.CenterOwner);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        Button? first = null;
        foreach (var choice in choices)
        {
            var button = new Button { Content = choice.ToString(), MinWidth = 92, Margin = new Thickness(8, 0, 0, 0), IsDefault = choice == preferred, IsCancel = choice == choices[^1] };
            AutomationProperties.SetAutomationId(button, choices.Length == 1 ? "2" : $"{(int)choice}");
            if (choice == preferred) { first = button; button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle"); }
            button.Click += (_, _) => { answer = choice; window.Close(); };
            row.Children.Add(button);
        }

        var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(words, "65535");
        var body = new DockPanel { Margin = new Thickness(22, 20, 22, 20) };
        DockPanel.SetDock(row, Dock.Bottom);
        body.Children.Add(row);
        if (Sign(image) is { } sign) { DockPanel.SetDock(sign, Dock.Left); body.Children.Add(sign); }
        // Een lange lijst schuift, zodat de knoppen altijd in beeld blijven.
        body.Children.Add(new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height * 0.6), Focusable = false });
        window.Content = body;
        window.PreviewKeyDown += (_, e) =>
        {
            // Zoals bij Windows: Ctrl+C neemt de tekst mee, Y en N antwoorden.
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                try { Clipboard.SetText($"{title}\n\n{text}"); } catch (ExternalException) { }
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Y or Key.N && !e.IsRepeat && (e.Key == Key.Y ? MessageBoxResult.Yes : MessageBoxResult.No) is var typed && choices.Contains(typed))
            {
                answer = typed;
                e.Handled = true;
                window.Close();
            }
        };
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() => first?.Focus(), DispatcherPriority.Input);
        Theme.Paint(window);
        if (image is MessageBoxImage.Error or MessageBoxImage.Warning or MessageBoxImage.Information) MessageBeep((uint)image); // Het geluid dat Windows er ook bij maakt.
        window.ShowDialog();
        return answer;
    }

    private static TextBlock? Sign(MessageBoxImage image)
    {
        var (glyph, color, name) = image switch
        {
            MessageBoxImage.Error => ("\uEA39", "SystemFillColorCriticalBrush", "Error"),
            MessageBoxImage.Warning => ("\uE7BA", "SystemFillColorCautionBrush", "Warning"),
            MessageBoxImage.Information => ("\uE946", "AccentTextFillColorPrimaryBrush", "Information"),
            MessageBoxImage.Question => ("\uE9CE", "AccentTextFillColorPrimaryBrush", "Question"),
            _ => ("", "", "")
        };
        if (glyph.Length == 0) return null;
        var sign = new TextBlock { Text = glyph, FontSize = 28, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        sign.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        sign.SetResourceReference(TextBlock.ForegroundProperty, color);
        AutomationProperties.SetName(sign, name);
        return sign;
    }
}
