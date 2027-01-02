using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TransparentBrowser;

// Tabbladen die je lang niet bekijkt, slapen: minder geheugen en processor, en de pagina blijft staan waar je was.
public partial class MainWindow
{
    private readonly DispatcherTimer _sleepTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    private void StartSleeping()
    {
        _sleepTimer.Tick += async (_, _) =>
        {
            foreach (var tab in _tabs.ToList())
            {
                if (tab.Core is not { } core || tab.IsClosed) continue;
                if (tab == _tab || tab.Float is not null || Sound(core)) { tab.LastUsed = DateTime.UtcNow; continue; } // Ook na geluid telt de tijd opnieuw.
                if (!tab.Sleeping && TabSleep.May(FactsOf(tab, core), DateTime.UtcNow - tab.LastUsed, _settings.SleepAfterMinutes, _settings.AwakeSites, Rights)) await SleepAsync(tab, core);
            }
        };
        _sleepTimer.Start();
    }

    private static bool Sound(CoreWebView2 core) { try { return core.IsDocumentPlayingAudio; } catch (Exception ex) when (ex is InvalidOperationException or COMException) { return true; } }

    private TabSleep.Facts FactsOf(BrowserTab tab, CoreWebView2 core) => new(tab == _tab || tab.Float is not null, Sound(core),
        tab.ForTool || tab.Unsaved || tab.Waiting.Count > 0 || tab.Translation is not null || tab == _toolChat || DocPage.Is(core.Source) || _active.Any(a => a.Owner == tab) || _resetting, core.Source);

    private async Task<bool> SleepAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            if (!await core.TrySuspendAsync()) return false;
            if (tab == _tab || tab.Float is not null) { Wake(tab); return false; } // Net aangeklikt.
            return tab.Sleeping = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { return false; } // Nu even niet; straks opnieuw.
    }

    private static void Wake(BrowserTab tab)
    {
        tab.LastUsed = DateTime.UtcNow;
        if (!tab.Sleeping && tab.Core?.IsSuspended != true) return;
        tab.Sleeping = false;
        try { tab.Core?.Resume(); } catch (Exception ex) when (ex is InvalidOperationException or COMException) { } // Zichtbaar worden volstaat ook.
    }

    private void TabMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.Items.Clear();
        if ((menu.PlacementTarget as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        MenuItem Add(string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        var core = tab.Core;
        Add("Put to sleep now", async () => { if (tab.Core is { } now) StatusText.Text = await SleepAsync(tab, now) ? $"{tab.Title} is asleep. Click the tab to go on." : "This tab cannot sleep right now."; },
            core is not null && !tab.Sleeping && TabSleep.Can(FactsOf(tab, core)));
        if (TabSleep.SiteOf(core?.Source ?? "") is { } site && !StartPage.Is(core!.Source))
        {
            var keep = Add($"Keep {site} awake", () => { if (!_settings.AwakeSites.Remove(site)) { _settings.AwakeSites.Add(site); foreach (var other in _tabs.Where(t => TabSleep.SiteOf(t.Core?.Source ?? "") == site)) Wake(other); } _settings.Save(); });
            keep.IsChecked = _settings.AwakeSites.Contains(site);
        }
        menu.Items.Add(new Separator());
        Add("Close tab", async () => await CloseTabAsync(tab));
    }
}
