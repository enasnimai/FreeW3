using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

public enum UpdateAnswer { Later, Now, Skip }

/// <summary>De vraag of een nieuwe FreeW3 geïnstalleerd mag worden.</summary>
public static class UpdateWindow
{
    /// <param name="byItself">FreeW3 vraagt het uit zichzelf: dan kan je deze versie ook overslaan.</param>
    public static UpdateAnswer Ask(Window owner, UpdateOffer offer, Version current, bool byItself)
    {
        var answer = UpdateAnswer.Later;
        var window = new Window { Title = "New version of FreeW3", Owner = owner, Icon = owner.Icon, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        // Geen knop die op Enter reageert: het venster kan verschijnen terwijl je aan het typen bent.
        Button Make(string id, string name, UpdateAnswer value)
        {
            var button = new Button { Content = name, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => { answer = value; window.DialogResult = true; };
            return button;
        }
        TextBlock Text(string id, string text, double size = 0, double top = 8)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            if (size > 0) (block.FontSize, block.FontWeight) = (size, FontWeights.SemiBold);
            AutomationProperties.SetAutomationId(block, id);
            return block;
        }
        var notes = new TextBox { Text = offer.Notes.Trim(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 0, 0), Visibility = string.IsNullOrWhiteSpace(offer.Notes) ? Visibility.Collapsed : Visibility.Visible };
        AutomationProperties.SetAutomationId(notes, "UpdateNotes");
        AutomationProperties.SetName(notes, "What is new");
        var later = Make("UpdateLater", "Later", UpdateAnswer.Later);
        later.IsCancel = true;
        var now = Make("UpdateNow", "Update now", UpdateAnswer.Now);
        now.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        if (byItself) buttons.Children.Add(Make("UpdateSkip", "Skip this version", UpdateAnswer.Skip));
        buttons.Children.Add(later);
        buttons.Children.Add(now);
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                Text("UpdateTitle", $"FreeW3 {offer.Version} is here", 18, 0),
                Text("UpdateText", $"You now have {current}. Do you want to update? Windows asks for your permission. FreeW3 then closes and starts again. Your data stays."),
                notes, buttons
            }
        };
        Theme.Paint(window);
        window.ShowDialog();
        return answer;
    }
}
