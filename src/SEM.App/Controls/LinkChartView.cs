using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SEM.Calculators.Link;

namespace SEM.App.Controls;

/// <summary>
/// Izris grafa kalkulatorja linka (D39): merilo 1 : 1 v obeh oseh, mreža z okroglimi koraki, osi skozi 0,
/// legenda. Dvoklik odpre graf v večjem oknu.
/// </summary>
public sealed class LinkChartView : FrameworkElement
{
    public static readonly DependencyProperty ChartProperty = DependencyProperty.Register(nameof(Chart), typeof(LinkChart), typeof(LinkChartView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public LinkChart? Chart
    {
        get => (LinkChart?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    private static readonly Color[] Palette =
    [
        Color.FromRgb(40, 40, 40), Color.FromRgb(31, 111, 209), Color.FromRgb(224, 123, 0), Color.FromRgb(46, 158, 68),
        Color.FromRgb(142, 68, 173), Color.FromRgb(192, 57, 43), Color.FromRgb(22, 162, 184), Color.FromRgb(127, 106, 0),
        Color.FromRgb(214, 51, 132),
    ];

    private static Color ColorOf(int index) => Palette[((index % Palette.Length) + Palette.Length) % Palette.Length];

    public LinkChartView()
    {
        ToolTip = "Dvoklik: povečan prikaz";
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount != 2 || Chart is null) return;
        var window = new Window
        {
            Title = $"{Chart.Group} – {Chart.Title}",
            Width = 1100, Height = 850,
            Owner = Window.GetWindow(this),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new LinkChartView { Chart = Chart, Margin = new Thickness(8), ToolTip = null, Cursor = Cursors.Arrow },
        };
        window.Show();
    }

    private FormattedText Text(string text, double size, Color color, bool bold = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, new SolidColorBrush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Okrogel korak mreže (1, 2, 5 × 10^n) za približno <paramref name="count"/> razdelkov.</summary>
    private static double NiceStep(double span, int count)
    {
        var raw = span / Math.Max(count, 1);
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var n = raw / mag;
        return (n < 1.5 ? 1 : n < 3.5 ? 2 : n < 7.5 ? 5 : 10) * mag;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(220, 220, 220)), 1), new Rect(0, 0, w, h));
        if (Chart is not { } chart || w < 80 || h < 80) return;

        dc.DrawText(Text(chart.Title, 12.5, Colors.Black, bold: true), new Point(8, 4));
        var legendTop = 24.0;
        var x0 = 8.0;
        foreach (var s in chart.Series)
        {
            var label = Text(s.Name, 10.5, Color.FromRgb(70, 70, 70));
            if (x0 + 22 + label.Width > w - 8) { x0 = 8; legendTop += 15; }
            var pen = SeriesPen(s, 2);
            dc.DrawLine(pen, new Point(x0, legendTop + 7), new Point(x0 + 16, legendTop + 7));
            dc.DrawText(label, new Point(x0 + 20, legendTop));
            x0 += 30 + label.Width;
        }
        var top = legendTop + 20;
        if (chart.Note is { } note)
        {
            dc.DrawText(Text(note, 10.5, Color.FromRgb(180, 60, 40)), new Point(8, top));
            top += 16;
        }

        var plot = new Rect(48, top, Math.Max(w - 60, 10), Math.Max(h - top - 34, 10));
        var pts = chart.Series.SelectMany(s => s.Points).ToList();
        if (pts.Count == 0) return;
        double minX = Math.Min(pts.Min(p => p.X), 0), maxX = Math.Max(pts.Max(p => p.X), 0);
        double minY = Math.Min(pts.Min(p => p.Y), 0), maxY = Math.Max(pts.Max(p => p.Y), 0);
        double spanX = Math.Max(maxX - minX, 1e-6), spanY = Math.Max(maxY - minY, 1e-6);
        minX -= spanX * 0.06; maxX += spanX * 0.06; minY -= spanY * 0.06; maxY += spanY * 0.06;
        spanX = maxX - minX; spanY = maxY - minY;
        var scale = Math.Min(plot.Width / spanX, plot.Height / spanY);
        // enako merilo: razširi obseg v smeri, ki ima prostor
        var cx = (minX + maxX) / 2;
        var cy = (minY + maxY) / 2;
        var halfW = plot.Width / scale / 2;
        var halfH = plot.Height / scale / 2;
        minX = cx - halfW; maxX = cx + halfW; minY = cy - halfH; maxY = cy + halfH;
        Point P(double x, double y) => new(plot.Left + (x - minX) * scale, plot.Bottom - (y - minY) * scale);

        dc.PushClip(new RectangleGeometry(new Rect(plot.Left - 46, plot.Top, plot.Width + 50, plot.Height + 32)));
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(236, 236, 236)), 1);
        var axisPen = new Pen(new SolidColorBrush(Color.FromRgb(150, 150, 150)), 1) { DashStyle = DashStyles.Dash };
        var step = NiceStep(Math.Max(maxX - minX, maxY - minY), 8);
        var tickColor = Color.FromRgb(120, 120, 120);
        for (var gx = Math.Ceiling(minX / step) * step; gx <= maxX; gx += step)
        {
            dc.DrawLine(grid, P(gx, minY), P(gx, maxY));
            var t = Text(Format(gx), 9.5, tickColor);
            dc.DrawText(t, new Point(P(gx, 0).X - t.Width / 2, plot.Bottom + 2));
        }
        for (var gy = Math.Ceiling(minY / step) * step; gy <= maxY; gy += step)
        {
            dc.DrawLine(grid, P(minX, gy), P(maxX, gy));
            var t = Text(Format(gy), 9.5, tickColor);
            dc.DrawText(t, new Point(plot.Left - t.Width - 4, P(0, gy).Y - t.Height / 2));
        }
        dc.DrawLine(axisPen, P(0, minY), P(0, maxY));
        dc.DrawLine(axisPen, P(minX, 0), P(maxX, 0));
        var xl = Text(chart.XLabel, 10.5, Colors.Black);
        dc.DrawText(xl, new Point(plot.Right - xl.Width, plot.Bottom + 15));
        dc.DrawText(Text(chart.YLabel, 10.5, Colors.Black), new Point(plot.Left + 4, plot.Top + 2));
        dc.Pop();

        dc.PushClip(new RectangleGeometry(plot));
        foreach (var s in chart.Series)
        {
            var color = ColorOf(s.Color);
            if (s.Mark == ChartMark.Points)
            {
                var brush = new SolidColorBrush(color);
                foreach (var p in s.Points) dc.DrawEllipse(brush, null, P(p.X, p.Y), 3.5, 3.5);
                continue;
            }
            if (s.Points.Count < 2) continue;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(P(s.Points[0].X, s.Points[0].Y), s.Mark == ChartMark.Fill, s.Closed);
                ctx.PolyLineTo(s.Points.Skip(1).Select(p => P(p.X, p.Y)).ToList(), true, true);
            }
            geometry.Freeze();
            var fill = s.Mark == ChartMark.Fill ? new SolidColorBrush(Color.FromArgb(110, color.R, color.G, color.B)) : null;
            dc.DrawGeometry(fill, SeriesPen(s, 1.6), geometry);
        }
        dc.Pop();
    }

    private static Pen SeriesPen(ChartSeries s, double width)
    {
        var pen = new Pen(new SolidColorBrush(ColorOf(s.Color)), width);
        if (s.Mark == ChartMark.Dashed) pen.DashStyle = DashStyles.Dash;
        return pen;
    }

    private static string Format(double v) => Math.Abs(v) < 1e-9 ? "0" : v.ToString("0.###", CultureInfo.CurrentCulture);
}
