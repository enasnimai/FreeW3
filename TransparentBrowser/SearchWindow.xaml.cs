using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class SearchWindow : Window
{
    private readonly BrowserSettings _settings;

    public SearchWindow(BrowserSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        NameBox.Text = settings.CustomSearchName;
        UrlBox.Text = settings.CustomSearchUrl;
        foreach (var engine in SearchEngines.Known)
        {
            var button = new Button { Content = engine.Name, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 2, 0, 2) };
            button.Click += (_, _) => Choose(engine.Id);
            Choices.Children.Add(button);
        }
    }

    private void Custom_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (NameBox.Text.Trim().Length == 0 || !SearchEngines.IsValidTemplate(url))
        {
            ErrorText.Text = "Vul een naam in en een https-adres met %s erin.";
            return;
        }
        (_settings.CustomSearchName, _settings.CustomSearchUrl) = (NameBox.Text.Trim(), url);
        Choose(SearchEngines.CustomId);
    }

    private void Choose(string id)
    {
        _settings.SearchEngine = id;
        _settings.Save();
        DialogResult = true;
    }
}
