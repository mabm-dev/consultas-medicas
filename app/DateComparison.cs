#if !MOBILE
using System.Windows;
using System.Windows.Controls;
#endif

namespace Chron;

internal static class DateComparison
{
    internal static (decimal? Change, string Reason) Difference(Reading[] before, Reading[] after)
    {
        if (before.Length == 0 || after.Length == 0) return (null, "Solo figura en una fecha.");
        if (before.Length != 1 || after.Length != 1) return (null, "Hay varias mediciones en una fecha.");
        var first = before[0];
        var second = after[0];
        if (!string.Equals(first.Unit, second.Unit, StringComparison.Ordinal)) return (null, "Unidades distintas.");
        if (string.IsNullOrWhiteSpace(first.Method) || string.IsNullOrWhiteSpace(second.Method))
            return (null, "Falta documentar el método.");
        if (!string.Equals(first.Method.Trim(), second.Method.Trim(), StringComparison.OrdinalIgnoreCase))
            return (null, "Métodos distintos.");
        if (!string.IsNullOrEmpty(first.Qualifier) || !string.IsNullOrEmpty(second.Qualifier))
            return (null, "Uno de los valores es un límite.");
        try { return (second.Value - first.Value, ""); }
        catch (OverflowException) { return (null, "La diferencia supera el rango numérico."); }
    }
}

#if !MOBILE
internal sealed partial class MainWindow
{
    private void ShowDateComparison(StackPanel panel)
    {
        var days = Current.Readings.Select(r => r.Date).Distinct().OrderByDescending(d => d).ToArray();
        if (days.Length < 2)
        {
            Add(panel, Card(Text("Registra resultados de al menos dos fechas para compararlos.", 15, Muted)));
            return;
        }
        var from = Choice(days.Select(Format), "Fecha inicial");
        var to = Choice(days.Select(Format), "Fecha final");
        var dates = Columns();
        Place(dates, Field("Fecha inicial", from), 0);
        Place(dates, Field("Fecha final", to), 2);
        Add(panel, dates, 12);
        var body = new StackPanel();
        Add(panel, body);
        void Update()
        {
            if (from.SelectedIndex < 0 || to.SelectedIndex < 0) return;
            body.Children.Clear();
            var first = days[from.SelectedIndex];
            var last = days[to.SelectedIndex];
            if (first >= last)
            {
                Add(body, Card(Text("La fecha inicial debe ser anterior a la fecha final.", 14, Muted)));
                return;
            }
            Add(body, Text("La diferencia se calcula cuando hay un valor exacto por fecha con la misma unidad y el mismo método documentado.", 13, Muted), 9);
            var series = Current.Readings.Where(r => r.Date == first || r.Date == last)
                .GroupBy(r => r.Marker, StringComparer.Create(Spanish, true)).OrderBy(g => g.Key, StringComparer.Create(Spanish, true));
            foreach (var marker in series)
            {
                var before = marker.Where(r => r.Date == first).ToArray();
                var after = marker.Where(r => r.Date == last).ToArray();
                var difference = DateComparison.Difference(before, after);
                var group = new StackPanel();
                Add(group, Text(marker.Key, 18, Ink, true), 9);
                var columns = Columns();
                Place(columns, Measurement(first, before), 0);
                Place(columns, Measurement(last, after), 2);
                Add(group, columns, 10);
                var message = difference.Change is decimal change
                    ? $"Cambio numérico · {(change > 0 ? "+" : "")}{Number(change)} {before[0].Unit}"
                    : difference.Reason;
                Add(group, Text(message, 14, difference.Change.HasValue ? Accent : Muted, true));
                Add(body, Card(group), 8);
            }
        }
        from.SelectionChanged += (_, _) => Update();
        to.SelectionChanged += (_, _) => Update();
        from.SelectedIndex = 1;
        to.SelectedIndex = 0;
    }

    private StackPanel Measurement(DateOnly date, Reading[] readings)
    {
        var column = new StackPanel();
        Add(column, Text(Format(date), 13, Accent, true), 4);
        if (readings.Length == 0) Add(column, Text("Sin resultado", 14, Muted));
        foreach (var reading in readings)
        {
            var report = Current.Reports.Find(r => r.Id == reading.ReportId);
            Add(column, Text($"{ValueLabel(reading)} {reading.Unit}", 17, Ink, true), 2);
            Add(column, Text(string.IsNullOrWhiteSpace(reading.Range) ? "Rango sin registrar" : $"Rango del informe · {reading.Range}", 13, Muted), 2);
            Add(column, Text(string.IsNullOrWhiteSpace(reading.Method) ? "Método sin registrar" : reading.Method, 13, Muted), 2);
            if (!string.IsNullOrWhiteSpace(report?.Laboratory)) Add(column, Text(report.Laboratory, 13, Muted), 3);
            if (report is not null) Add(column, Action("Abrir informe", () => ShowReport(report)), 4);
        }
        return column;
    }
}
#endif
