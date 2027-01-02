using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TransparentBrowser;

/// <summary>Een grijze voorbeeldtekst in een leeg tekstvak. Gebruik: local:Hint.Text="Search".</summary>
public static class Hint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Hint), new PropertyMetadata("", Changed));
    public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string value) => o.SetValue(TextProperty, value);

    private static void Changed(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBox box || e.OldValue is string { Length: > 0 }) return;
        box.Loaded += (_, _) => Show(box);
    }

    private static void Show(TextBox box)
    {
        if (AdornerLayer.GetAdornerLayer(box) is not { } layer || layer.GetAdorners(box)?.OfType<Words>().Any() == true) return;
        layer.Add(new Words(box));
    }

    private sealed class Words : Adorner
    {
        private readonly TextBox _box;

        public Words(TextBox box) : base(box)
        {
            _box = box;
            IsHitTestVisible = false; // Klikken gaat gewoon naar het tekstvak.
            box.TextChanged += (_, _) => InvalidateVisual();
            box.IsVisibleChanged += (_, _) => InvalidateVisual();
            box.SizeChanged += (_, _) => InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (_box.Text.Length > 0 || !_box.IsVisible || _box.ActualWidth < 24) return;
            var brush = _box.TryFindResource("TextFillColorTertiaryBrush") as Brush ?? Brushes.Gray;
            var text = new FormattedText(GetText(_box), System.Globalization.CultureInfo.CurrentUICulture, _box.FlowDirection,
                new Typeface(_box.FontFamily, _box.FontStyle, _box.FontWeight, _box.FontStretch), _box.FontSize, brush, VisualTreeHelper.GetDpi(_box).PixelsPerDip)
            { MaxTextWidth = Math.Max(1, _box.ActualWidth - 24), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            drawing.DrawText(text, new Point(12, (_box.ActualHeight - text.Height) / 2));
        }
    }
}
