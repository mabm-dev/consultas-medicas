using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace Chron;

internal sealed class TrendPlot : FrameworkElement
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-ES");
    private static readonly Brush Axis = new SolidColorBrush(Color.FromRgb(72, 96, 86));
    private static readonly Brush Grid = new SolidColorBrush(Color.FromRgb(218, 228, 221));
    private static readonly Brush Series = new SolidColorBrush(Color.FromRgb(24, 107, 79));
    private readonly Reading[] readings;
    private readonly bool connect;

    internal TrendPlot(Reading[] readings, bool connect = true)
    {
        this.readings = readings;
        this.connect = connect;
        Height = 218;
        AutomationProperties.SetName(this, $"Gráfica de {readings[0].Marker} en {readings[0].Unit}. Los valores se detallan debajo.");
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        var low = (double)readings.Min(r => r.Value);
        var high = (double)readings.Max(r => r.Value);
        var spread = high - low;
        var padding = spread == 0 ? Math.Max(Math.Abs(low) * .08, 1) : spread * .12;
        var floor = low >= 0 ? Math.Max(0, low - padding) : low - padding;
        var ceiling = high + padding;
        var start = readings[0].Date.DayNumber;
        var end = readings[^1].Date.DayNumber;
        var chartBottom = ActualHeight - 35;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var labels = Enumerable.Range(0, 5).Select(i => Label(
            (ceiling - (ceiling - floor) * i / 4).ToString("G5", Culture), scale)).ToArray();
        var chartLeft = 10 + labels.Max(t => t.Width);
        var chartRight = ActualWidth - 24;
        if (chartRight <= chartLeft || chartBottom <= 12) return;
        var width = chartRight - chartLeft;
        var height = chartBottom - 12;
        var grid = new Pen(Grid, 1);
        for (var i = 0; i < labels.Length; i++)
        {
            var y = 12 + height * i / 4;
            drawing.DrawLine(grid, new Point(chartLeft, y), new Point(chartRight, y));
            drawing.DrawText(labels[i], new Point(chartLeft - labels[i].Width - 8, y - labels[i].Height / 2));
        }

        double DateX(int day) => chartLeft + width * (start == end ? .5 : (double)(day - start) / (end - start));
        var points = readings.Select(r => new Point(DateX(r.Date.DayNumber),
            12 + height * (ceiling - (double)r.Value) / (ceiling - floor))).ToArray();
        var dates = (end - start >= 10 && width >= 340)
            ? new[] { start, (start + end) / 2, end }
            : new[] { start, end }.Distinct().ToArray();
        foreach (var day in dates)
        {
            var x = DateX(day);
            var caption = Label(DateOnly.FromDayNumber(day).ToString("d MMM yy", Culture), scale);
            drawing.DrawLine(grid, new Point(x, chartBottom), new Point(x, chartBottom + 4));
            drawing.DrawText(caption, new Point(Math.Clamp(x - caption.Width / 2, 0, Math.Max(0, ActualWidth - caption.Width)), chartBottom + 8));
        }

        var series = new Pen(Series, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (connect)
            for (var i = 1; i < points.Length; i++)
                drawing.DrawLine(series, points[i - 1], points[i]);
        foreach (var point in points)
            drawing.DrawEllipse(Series, new Pen(Brushes.White, 1.5), point, 5, 5);
    }

    private static FormattedText Label(string content, double scale) =>
        new(content, Culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Axis, scale);
}
