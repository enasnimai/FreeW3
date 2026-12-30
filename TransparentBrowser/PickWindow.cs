using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Een korte lijst om uit te kiezen.</summary>
public static class PickWindow
{
    /// <returns>Het nummer, -1 voor de andere knop, of null als je je bedenkt.</returns>
    public static int? Ask(Window owner, string title, string text, IReadOnlyList<string> items, string other)
    {
        int? answer = null;
        var window = new Window { Title = title, Owner = owner, Icon = owner.Icon, Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var list = new ListBox { ItemsSource = items, SelectedIndex = 0, MaxHeight = 300, Margin = new Thickness(0, 8, 0, 12) };
        AutomationProperties.SetAutomationId(list, "PickList");
        AutomationProperties.SetName(list, text);
        void Done(int? value) { answer = value; window.DialogResult = true; }
        Button Make(string id, string name, Action action, bool main = false)
        {
            var button = new Button { Content = name, IsDefault = main, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => action();
            return button;
        }
        void Choose() { if (list.SelectedIndex >= 0) Done(list.SelectedIndex); }
        list.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is not null) Choose(); };
        var cancel = Make("PickCancel", "Cancel", () => window.DialogResult = false);
        cancel.IsCancel = true;
        window.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock { Text = text }, list,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { Make("PickOther", other, () => Done(-1)), cancel, Make("PickOk", "Use", Choose, true) } }
            }
        };
        Theme.Paint(window);
        return window.ShowDialog() == true ? answer : null;
    }
}
