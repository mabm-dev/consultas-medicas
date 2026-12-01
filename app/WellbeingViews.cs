using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Chron;

/// <summary>Diario de síntomas y medicación en Windows: los mismos datos que se apuntan en el iPhone.</summary>
internal sealed partial class MainWindow
{
    private static readonly string[] ScaleChoices = ["—", .. Enumerable.Range(0, 11).Select(n => n.ToString(CultureInfo.InvariantCulture))];

    private void ShowDiary()
    {
        Heading("Diario de síntomas", "Cómo te has encontrado cada día: dolor, deposiciones, sangre, cansancio y ánimo.");
        if (!demo) Add(content, Action("Apuntar un día", () => EditDaily(null), true, "\uE710"), 13);
        var days = (Current.Daily ?? []).OrderBy(d => d.Date).ToArray();
        if (days.Length == 0)
        {
            Add(content, Card(Text("Todavía no hay días apuntados. También se pueden apuntar desde el iPhone, en Cuaderno → Diario.", 14, Muted)));
            return;
        }
        var since = DateOnly.FromDateTime(DateTime.Today).AddDays(-60);
        var recent = days.Where(d => d.Date >= since).ToArray();
        var charts = new StackPanel();
        foreach (var (name, value, unit) in new (string, Func<DailyEntry, int?>, string)[]
                 { ("Dolor", d => d.Pain, "/10"), ("Deposiciones", d => d.Stools, "al día"), ("Cansancio", d => d.Fatigue, "/10"), ("Ánimo", d => d.Mood, "/10") })
        {
            var points = recent.Where(d => value(d) is not null)
                .Select(d => new Reading(d.Id, d.Date, name, value(d)!.Value, unit, "", null, null)).ToArray();
            if (points.Length < 2) continue;
            Add(charts, Text($"{name} · últimos 60 días", 15, Ink, true), 2);
            Add(charts, new TrendPlot(points), 12);
        }
        if (charts.Children.Count > 0) Add(content, Card(charts), 14);
        Add(content, Text("Días apuntados", 17, Ink, true), 8);
        foreach (var day in days.Reverse())
            Add(content, Entry(Format(day.Date), DailyLine(day), () => EditDaily(day)), 7);
    }

    internal static string DailyLine(DailyEntry d) => string.Join(" · ", new[]
    {
        d.Pain is int pain ? $"dolor {pain}" : null, d.Stools is int stools ? $"{stools} deposiciones" : null,
        d.Blood switch { true => "con sangre", false => "sin sangre", _ => null },
        d.Fatigue is int fatigue ? $"cansancio {fatigue}" : null, d.Mood is int mood ? $"ánimo {mood}" : null,
        string.IsNullOrWhiteSpace(d.Notes) ? null : d.Notes
    }.Where(part => part is not null));

    private void EditDaily(DailyEntry? previous)
    {
        var fields = new StackPanel();
        var date = DateChoice(previous?.Date ?? DateOnly.FromDateTime(DateTime.Today));
        ComboBox Scale(string name, int? value)
        {
            var box = Choice(ScaleChoices, name);
            box.SelectedIndex = value is int number ? number + 1 : 0;
            return box;
        }
        var pain = Scale("Dolor de tripa (0 nada, 10 muchísimo)", previous?.Pain);
        var stools = Input(previous?.Stools?.ToString(CultureInfo.InvariantCulture) ?? "", "Deposiciones");
        var blood = Choice(["—", "No", "Sí"], "Sangre en las heces");
        blood.SelectedIndex = previous?.Blood switch { false => 1, true => 2, _ => 0 };
        var fatigue = Scale("Cansancio (0 nada, 10 sin fuerzas)", previous?.Fatigue);
        var mood = Scale("Ánimo (0 muy mal, 10 muy bien)", previous?.Mood);
        var notes = Input(previous?.Notes ?? "", "Notas", true);
        Add(fields, Field("Día", date), 8);
        Add(fields, Field("Dolor de tripa (0 nada, 10 muchísimo)", pain), 8);
        Add(fields, Field("Deposiciones", stools), 8);
        Add(fields, Field("Sangre en las heces", blood), 8);
        Add(fields, Field("Cansancio (0 nada, 10 sin fuerzas)", fatigue), 8);
        Add(fields, Field("Ánimo (0 muy mal, 10 muy bien)", mood), 8);
        Add(fields, Field("Notas", notes), 8);
        if (demo)
        {
            fields.IsEnabled = false;
            EditDialog("Día de ejemplo", fields, null);
            return;
        }
        int? Value(ComboBox box) => box.SelectedIndex > 0 ? box.SelectedIndex - 1 : null;
        var deleted = false;
        var saved = EditDialog(previous is null ? "Apuntar un día" : "Editar el día", fields, () =>
        {
            if (date.SelectedDate is not DateTime when) return "Elige el día.";
            int? count = null;
            if (stools.Text.Trim().Length > 0)
            {
                if (!int.TryParse(stools.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed > 50)
                    return "Las deposiciones tienen que ser un número entre 0 y 50.";
                count = parsed;
            }
            var day = DateOnly.FromDateTime(when);
            var entry = new DailyEntry(previous?.Id ?? Guid.NewGuid(), day, Value(pain), count,
                blood.SelectedIndex switch { 1 => false, 2 => true, _ => null }, Value(fatigue), Value(mood), notes.Text.Trim());
            if (entry is { Pain: null, Stools: null, Blood: null, Fatigue: null, Mood: null } && entry.Notes!.Length == 0)
                return "Marca al menos una cosa.";
            if ((Current.Daily ?? []).Any(d => d.Date == day && d.Id != entry.Id))
                return "Ese día ya está apuntado. Ábrelo en la lista para cambiarlo.";
            return Commit(() =>
            {
                personal.Daily.RemoveAll(d => d.Id == entry.Id);
                personal.Daily.Add(entry);
            }) ? null : "No se guardó el día.";
        }, previous is null ? null : () =>
        {
            if (MessageBox.Show(this, "¿Borrar este día del diario?", "Borrar día", MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return false;
            deleted = Commit(() => personal.Daily.RemoveAll(d => d.Id == previous.Id));
            return deleted;
        });
        if (saved || deleted) Navigate("Diario");
    }

    private void ShowMedication()
    {
        Heading("Medicación", "Lo que tomas, la dosis y a qué horas. Los avisos de cada toma llegan al iPhone.");
        if (!demo) Add(content, Action("Añadir medicamento", () => EditMedication(null), true, "\uE710"), 13);
        var all = Current.Medications ?? [];
        if (all.Count == 0)
        {
            Add(content, Card(Text("Todavía no hay medicamentos. También se pueden apuntar desde el iPhone, en Cuaderno → Medicación.", 14, Muted)));
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var (title, list) in new[] { ("Lo que tomo ahora", all.Where(m => m.ActiveOn(today))), ("Lo que tomé antes", all.Where(m => !m.ActiveOn(today))) })
        {
            var items = list.OrderBy(m => m.Name, StringComparer.Create(Spanish, true)).ToArray();
            if (items.Length == 0) continue;
            Add(content, Text(title, 17, Ink, true), 8);
            foreach (var m in items) Add(content, Entry(m.Name, MedicationLine(m), () => EditMedication(m)), 7);
            Add(content, new Border { Height = 8 });
        }
    }

    internal static string MedicationLine(Medication m) => string.Join(" · ", new[]
    {
        m.Dose, m.Schedule, m.Times is { Length: > 0 } times ? (m.Remind ? "aviso " : "") + string.Join(", ", times) : null,
        m.Start is DateOnly start ? $"desde {Format(start)}" : null, m.End is DateOnly end ? $"hasta {Format(end)}" : null
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    internal static string[]? ParseTimes(string text)
    {
        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Regex.IsMatch(p, @"^\d:\d\d$") ? "0" + p : p).ToArray();
        return parts.All(p => Regex.IsMatch(p, @"^([01]\d|2[0-3]):[0-5]\d$")) && parts.Length <= 8
            ? parts.Distinct().Order(StringComparer.Ordinal).ToArray() : null;
    }

    private void EditMedication(Medication? previous)
    {
        var fields = new StackPanel();
        var name = Input(previous?.Name ?? "", "Medicamento");
        var dose = Input(previous?.Dose ?? "", "Dosis");
        var schedule = Input(previous?.Schedule ?? "", "Cómo se toma");
        var times = Input(string.Join(", ", previous?.Times ?? ["09:00"]), "Horas de las tomas");
        var remind = new CheckBox { Content = Text("Avisar en el iPhone a esas horas"), IsChecked = previous?.Remind ?? true, Foreground = Ink };
        var start = new DatePicker { SelectedDate = (previous is null ? DateOnly.FromDateTime(DateTime.Today) : previous.Start)?.ToDateTime(TimeOnly.MinValue), MinHeight = 34 };
        var end = new DatePicker { SelectedDate = previous?.End?.ToDateTime(TimeOnly.MinValue), MinHeight = 34 };
        var notes = Input(previous?.Notes ?? "", "Notas", true);
        Add(fields, Field("Medicamento", name), 8);
        Add(fields, Field("Dosis", dose), 8);
        Add(fields, Field("Cómo se toma", schedule), 8);
        Add(fields, Field("Horas de las tomas (por ejemplo 08:00, 20:00)", times), 6);
        Add(fields, remind, 8);
        Add(fields, Field("Desde", start), 8);
        Add(fields, Field("Hasta (si ya sabes cuándo acaba; para dejarlo, pon hoy)", end), 8);
        Add(fields, Field("Notas", notes), 8);
        if (demo)
        {
            fields.IsEnabled = false;
            EditDialog("Medicamento de ejemplo", fields, null);
            return;
        }
        var deleted = false;
        var saved = EditDialog(previous is null ? "Añadir medicamento" : "Editar medicamento", fields, () =>
        {
            if (name.Text.Trim().Length == 0) return "Escribe el nombre del medicamento.";
            if (ParseTimes(times.Text) is not { } hours) return "Escribe las horas como 08:00, 20:00.";
            DateOnly? from = start.SelectedDate is DateTime s ? DateOnly.FromDateTime(s) : null;
            DateOnly? until = end.SelectedDate is DateTime e ? DateOnly.FromDateTime(e) : null;
            if (from is DateOnly a && until is DateOnly b && b < a) return "La fecha de fin es anterior a la de inicio.";
            var medication = new Medication(previous?.Id ?? Guid.NewGuid(), name.Text.Trim(), dose.Text.Trim(), schedule.Text.Trim(), hours,
                from, until, remind.IsChecked == true && hours.Length > 0, notes.Text.Trim());
            return Commit(() =>
            {
                var index = personal.Medications.FindIndex(m => m.Id == medication.Id);
                if (index >= 0)
                {
                    // Si se pone fecha de fin a partir de hoy, queda apuntado en la línea de tiempo.
                    if (personal.Medications[index].End is null && medication.End is DateOnly stop)
                        personal.Timeline.Add(new(Guid.NewGuid(), stop, "Tratamiento", $"Deja {medication.Name}", medication.Dose ?? ""));
                    personal.Medications[index] = medication;
                }
                else
                {
                    personal.Medications.Add(medication);
                    personal.Timeline.Add(new(Guid.NewGuid(), medication.Start ?? DateOnly.FromDateTime(DateTime.Today), "Tratamiento",
                        $"Empieza {medication.Name}", string.Join(" · ", new[] { medication.Dose, medication.Schedule }.Where(x => !string.IsNullOrWhiteSpace(x)))));
                }
            }) ? null : "No se guardó el medicamento.";
        }, previous is null ? null : () =>
        {
            if (MessageBox.Show(this, $"¿Borrar {previous.Name} de la lista? Si solo lo has dejado, mejor pon la fecha de fin.",
                    "Borrar medicamento", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return false;
            deleted = Commit(() => personal.Medications.RemoveAll(m => m.Id == previous.Id));
            return deleted;
        });
        if (saved || deleted) Navigate("Medicación");
    }
}
