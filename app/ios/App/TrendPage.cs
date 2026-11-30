using CoreGraphics;
using UIKit;

namespace Chron.Mobile;

internal sealed class TrendPage(string title, string subtitle, Reading[] readings, string range,
    string detail, bool connect) : UIViewController
{
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = title;
        View!.BackgroundColor = UIColor.SystemGroupedBackground;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        var plot = new Plot(readings, connect)
        {
            BackgroundColor = UIColor.SecondarySystemGroupedBackground,
            ContentMode = UIViewContentMode.Redraw,
            IsAccessibilityElement = true,
            AccessibilityLabel = $"Gráfica de {title}. {subtitle}. {range}."
        };
        plot.Layer.CornerRadius = 16;
        plot.HeightAnchor.ConstraintEqualTo(245).Active = true;
        var stack = new UIStackView { Axis = UILayoutConstraintAxis.Vertical, Spacing = 12, TranslatesAutoresizingMaskIntoConstraints = false };
        stack.AddArrangedSubview(Label(subtitle));
        stack.AddArrangedSubview(plot);
        stack.AddArrangedSubview(Label(range));
        if (detail.Length > 0) stack.AddArrangedSubview(Label(detail));
        View.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints([
            stack.TopAnchor.ConstraintEqualTo(View.SafeAreaLayoutGuide.TopAnchor, 20),
            stack.LeadingAnchor.ConstraintEqualTo(View.SafeAreaLayoutGuide.LeadingAnchor, 20),
            stack.TrailingAnchor.ConstraintEqualTo(View.SafeAreaLayoutGuide.TrailingAnchor, -20)
        ]);
    }

    private static UILabel Label(string text) => new()
    {
        Text = text, Lines = 0, Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Body),
        AdjustsFontForContentSizeCategory = true, TextColor = UIColor.SecondaryLabel
    };

    private sealed class Plot(Reading[] samples, bool connect) : UIView
    {
        public override void Draw(CGRect rect)
        {
            if (samples.Length == 0) return;
            const double margin = 18;
            var width = Math.Max(1, (double)Bounds.Width - 2 * margin);
            var height = Math.Max(1, (double)Bounds.Height - 2 * margin);
            var low = (double)samples.Min(r => r.Value);
            var high = (double)samples.Max(r => r.Value);
            var begin = samples[0].Date.DayNumber;
            var duration = samples[^1].Date.DayNumber - begin;
            UIColor.Separator.SetStroke();
            using var grid = new UIBezierPath();
            grid.LineWidth = 1;
            for (var step = 0; step < 4; step++)
            {
                var y = margin + height * step / 3;
                grid.MoveTo(new CGPoint(margin, y));
                grid.AddLineTo(new CGPoint(margin + width, y));
            }
            grid.Stroke();
            var points = samples.Select(r => new CGPoint(margin + width * (duration == 0 ? .5 : (double)(r.Date.DayNumber - begin) / duration),
                margin + height * (.1 + .8 * (high == low ? .5 : (high - (double)r.Value) / (high - low))))).ToArray();
            var accent = UIColor.FromRGB(23, 103, 79);
            accent.SetStroke();
            accent.SetFill();
            if (connect && points.Length > 1)
            {
                using var stroke = new UIBezierPath { LineWidth = 2.5f };
                stroke.MoveTo(points[0]);
                foreach (var point in points.Skip(1)) stroke.AddLineTo(point);
                stroke.Stroke();
            }
            foreach (var point in points)
            {
                using var dot = UIBezierPath.FromOval(new CGRect((double)point.X - 3, (double)point.Y - 3, 6, 6));
                dot.Fill();
            }
        }
    }
}

internal sealed partial class MobileApp
{
    private void Trends(Notebook notebook) => OpenPage("Evolución", _ =>
    [
        new("Series por marcador, unidad y método", notebook.Book.Readings
            .Where(item => string.IsNullOrEmpty(item.Qualifier))
            .GroupBy(item => (Marker: item.Marker.ToUpperInvariant(), item.Unit, Method: item.Method?.Trim().ToUpperInvariant() ?? ""))
            .OrderBy(group => group.Key.Marker).Select(group =>
            {
                var samples = group.OrderBy(item => item.Date).ToArray();
                var first = samples[0];
                var method = string.IsNullOrWhiteSpace(first.Method) ? "Método sin registrar" : first.Method;
                return new MenuItem(first.Marker, $"{first.Unit} · {method} · {samples.Length} resultados", () =>
                {
                    var dates = $"{Format(first.Date)} – {Format(samples[^1].Date)}";
                    var range = $"Valores registrados de {samples.Min(r => r.Value).ToString("G", Spanish)} a {samples.Max(r => r.Value).ToString("G", Spanish)} {first.Unit}";
                    var detail = string.IsNullOrWhiteSpace(first.Method) ? "Los puntos se muestran por separado hasta registrar el método." : "";
                    navigation.PushViewController(new TrendPage(first.Marker, dates, samples, range, detail, detail.Length == 0), true);
                });
            }).DefaultIfEmpty(new MenuItem("Añade resultados exactos para ver su evolución.")).ToArray(), "Los valores con un límite, como <5, se conservan en Analíticas.")
    ]);
}
