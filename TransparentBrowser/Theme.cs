using System.Windows;

namespace TransparentBrowser;

/// <summary>Het uiterlijk: het donkere van FreeW3 met cyaan, dat van Windows, of licht.</summary>
public static class Theme
{
    private static ResourceDictionary? _colors;

    public static void Apply(string name)
    {
        // Met hoog contrast kiest Windows de kleuren, wat er ook ingesteld is.
        bool own = name == "freew3" && !SystemParameters.HighContrast;
        var app = Application.Current;
        app.ThemeMode = own ? ThemeMode.Dark : name == "licht" ? ThemeMode.Light : ThemeMode.System;
        if (_colors is not null) app.Resources.MergedDictionaries.Remove(_colors);
        _colors = own ? new ResourceDictionary { Source = new Uri("/FreeW3;component/Donker.xaml", UriKind.Relative) } : null;
        if (_colors is not null) app.Resources.MergedDictionaries.Add(_colors); // Achteraan: gaat voor op het thema zelf.
        foreach (Window window in app.Windows) Paint(window);
    }

    /// <summary>Een vaste achtergrond in plaats van de doorschijnende van Windows 11, anders kleurt je bureaublad mee.</summary>
    public static void Paint(Window window)
    {
        if (_colors is not null) window.SetResourceReference(Window.BackgroundProperty, "ApplicationBackgroundBrush");
        else window.ClearValue(Window.BackgroundProperty);
    }
}
