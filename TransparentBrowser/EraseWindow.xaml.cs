using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class EraseWindow : Window
{
    public bool WithDownloads => DownloadsBox.IsChecked == true;

    public EraseWindow(int downloads)
    {
        InitializeComponent();
        PhraseRun.Text = Eraser.Phrase;
        var folders = Eraser.Folders().Where(Directory.Exists).ToList();
        ListText.Text = string.Join("\n", new[]
        {
            "•  het programma zelf, de snelkoppelingen en de registersleutels",
            "•  geschiedenis, favorieten, instellingen, cookies, cache, aanmeldingen, extensies en VPN-instellingen",
            "•  logbestanden en het logboek FreeW3 in Windows",
            "•  de opstarttaak voor het MAC-adres; een aangepast adres wordt eerst hersteld"
        }.Concat(folders.Select(f => $"•  de map {f}")));
        DownloadsBox.Content = downloads == 0 ? "Ook gedownloade bestanden (geen gevonden)" : $"Ook de {downloads} bestanden die je met FreeW3 downloadde";
        DownloadsBox.IsEnabled = downloads > 0;
    }

    private void Phrase_Changed(object sender, TextChangedEventArgs e) => EraseButton.IsEnabled = Eraser.Confirmed(PhraseBox.Text);

    private void Erase_Click(object sender, RoutedEventArgs e)
    {
        if (Eraser.Confirmed(PhraseBox.Text)) DialogResult = true;
    }
}
