using System.Windows;

namespace TransparentBrowser;

/// <summary>Op papier, of als pdf die in FreeW3 blijft.</summary>
public partial class PrintWindow : Window
{
    public bool Paper { get; private set; }
    public PrintWindow() => InitializeComponent();
    private void Paper_Click(object sender, RoutedEventArgs e) { Paper = true; DialogResult = true; }
    private void Pdf_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
