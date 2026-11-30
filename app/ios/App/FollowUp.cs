using Foundation;
using UIKit;

namespace Chron.Mobile;

internal sealed partial class MobileApp
{
    private static readonly string[] TimelineKinds = ["Cita", "Síntomas", "Tratamiento", "Nota"];

    private void Timeline(Notebook notebook)
    {
        var limit = 40;
        OpenPage("Línea de tiempo", page =>
        {
            var events = notebook.Book.Reports.Select(item => (item.Date, Row: new MenuItem(item.Title, $"Informe · {item.Kind}", () => ReportDetail(notebook, item.Id))))
                .Concat(notebook.Book.Readings.Select(item => (item.Date, Row: new MenuItem(item.Marker,
                    $"{Value(item)} {item.Unit}", () => EditReading(notebook, item, notebook.Book.Reports.Find(r => r.Id == item.ReportId))))))
                .Concat(notebook.Book.Timeline.Select(item => (item.Date, Row: new MenuItem(item.Title,
                    item.Kind + (item.Notes.Length == 0 ? "" : "\n" + item.Notes), () => EditTimeline(notebook, item)))))
                .OrderByDescending(item => item.Date).ToArray();
            return
            [
                new(null, [new("Añadir anotación", null, () => EditTimeline(notebook, null))]),
                .. events.Take(limit).GroupBy(item => item.Date).Select(group => new MenuGroup(Format(group.Key), group.Select(item => item.Row).ToArray())),
                new(null, More(events.Length, limit, () => { limit += 40; page.Refresh(); }).ToArray())
            ];
        });
    }

    private void EditTimeline(Notebook notebook, TimelineEntry? old) => Form("Anotación",
    [
        new("Título", old?.Title ?? ""), new("Fecha", DisplayDay(old?.Date ?? Today)),
        new("Tipo: Cita, Síntomas, Tratamiento o Nota", old?.Kind ?? "Nota"), new("Notas", old?.Notes ?? "", true)
    ], values =>
    {
        var kind = TimelineKinds.FirstOrDefault(type => string.Equals(type, values[2], StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Elige Cita, Síntomas, Tratamiento o Nota.");
        var item = new TimelineEntry(old?.Id ?? Guid.NewGuid(), RequiredDate(values[1]), kind, Required(values[0], "Indica un título."), values[3]);
        notebook.Save(book => { book.Timeline.RemoveAll(entry => entry.Id == item.Id); book.Timeline.Add(item); });
    });

    private void ChooseComparison(Notebook notebook)
    {
        var days = notebook.Book.Readings.Select(r => r.Date).Distinct().OrderByDescending(d => d).ToArray();
        if (days.Length < 2)
        {
            OpenPage("Comparar dos fechas", _ => [new(null, [new("Añade resultados de al menos dos fechas.")])]);
            return;
        }
        OpenPage("Primera fecha", _ =>
        [
            new("Fecha inicial", days.Skip(1).Select(start => new MenuItem(Format(start), null, () =>
                OpenPage("Segunda fecha", _ => [new("Fecha final", days.Where(end => end > start).Select(end =>
                    new MenuItem(Format(end), null, () => Compare(notebook, start, end))).ToArray())]))).ToArray())
        ]);
    }

    private void Compare(Notebook notebook, DateOnly start, DateOnly end)
    {
        OpenPage("Comparativa", _ =>
        {
            var groups = notebook.Book.Readings.Where(r => r.Date == start || r.Date == end)
                .GroupBy(r => r.Marker, StringComparer.Create(Spanish, true)).OrderBy(r => r.Key);
            return groups.Select(group =>
            {
                var before = group.Where(item => item.Date == start).ToArray();
                var after = group.Where(item => item.Date == end).ToArray();
                var change = DateComparison.Difference(before, after);
                var detail = change.Change is decimal value
                    ? $"{(value > 0 ? "+" : "")}{value.ToString("G", Spanish)} {before[0].Unit}"
                    : change.Reason;
                return new MenuGroup(group.Key, [.. Side(start, before), .. Side(end, after), new("Cambio numérico", detail)]);
            }).ToArray();
        });

        IEnumerable<MenuItem> Side(DateOnly day, Reading[] items) => items.Length == 0 ? [new(Format(day), "Sin resultado")] :
            items.Select(item =>
            {
                var report = notebook.Book.Reports.Find(r => r.Id == item.ReportId);
                var detail = new[] { item.Range, item.Method, report?.Laboratory }.Where(text => !string.IsNullOrWhiteSpace(text));
                return new MenuItem($"{Format(day)} · {Value(item)} {item.Unit}", string.Join(" · ", detail),
                    report is null ? null : () => ReportDetail(notebook, report.Id));
            });
    }

    private void Advances(HealthArea area) => OpenPage("Avances", page =>
    [
        new(area.Name, area.Advances.Length == 0 ? [new("Todavía no hay publicaciones en este cuaderno.")] :
            area.Advances.Select(advance => new MenuItem(advance.Title,
                $"{advance.Date} · {advance.Type}\n{advance.Summary}\n{advance.Limit}", () => Source(page, advance.Link))).ToArray())
    ]);

    private void Research(Notebook notebook) => OpenPage("I+D", page =>
    [
        new(null, [new("Nueva pregunta", null, () => EditTopic(notebook, null))]),
        new("Fichas", notebook.Book.Topics.Select(topic =>
            new MenuItem(topic.Title, $"{topic.Status} · {topic.Question}", () => TopicDetail(notebook, topic.Id))).ToArray())
    ]);

    private void TopicDetail(Notebook notebook, Guid id) => OpenPage("Investigación", page =>
    {
        var topic = notebook.Book.Topics.Single(item => item.Id == id);
        var details = new List<MenuItem> { new(topic.Title, topic.Question) };
        if (topic.ReviewedOn is DateOnly date) details.Add(new("Última revisión", Format(date)));
        if (!string.IsNullOrWhiteSpace(topic.Findings)) details.Add(new("Resultado y límites", topic.Findings));
        if (!string.IsNullOrWhiteSpace(topic.Population)) details.Add(new("Población estudiada", topic.Population));
        if (!string.IsNullOrWhiteSpace(topic.OpenQuestions)) details.Add(new("Dudas abiertas", topic.OpenQuestions));
        if (topic.Source.Length > 0) details.Add(new("Leer fuente", null, () => Source(page, topic.Source)));
        details.Add(new("Editar ficha", null, () => EditTopic(notebook, topic)));
        var advances = notebook.Area.Advances.Where(item => topic.AdvanceLinks?.Contains(item.Link) == true).Select(item =>
            new MenuItem(item.Title, item.Summary, () => Source(page, item.Link))).ToArray();
        return [new(topic.Status, details.ToArray()), new("Avances vinculados", advances)];
    });

    private void EditTopic(Notebook notebook, Topic? old) => Form("Ficha de I+D",
    [
        new("Título", old?.Title ?? ""), new("Pregunta", old?.Question ?? "", true),
        new("Estado: Pendiente, En revisión o Resumida", old?.Status ?? "Pendiente"),
        new("Hallazgos y límites", old?.Findings ?? "", true),
        new("Población estudiada", old?.Population ?? ""),
        new("Dudas abiertas", old?.OpenQuestions ?? "", true),
        new("Fecha de revisión", old?.ReviewedOn is DateOnly date ? DisplayDay(date) : ""),
        new("Enlace HTTPS de la fuente", old?.Source ?? "")
    ], values =>
    {
        var state = ReferenceMaterial.States.FirstOrDefault(item => string.Equals(item, values[2], StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Indica un estado válido para la ficha.");
        if (values[7].Length > 0 && (!Uri.TryCreate(values[7], UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps))
            throw new InvalidDataException("Escribe un enlace HTTPS válido.");
        var item = new Topic(old?.Id ?? Guid.NewGuid(), Required(values[0], "Indica un título."), state,
            Required(values[1], "Escribe la pregunta."), values[3], values[7], values[6].Length == 0 ? null : RequiredDate(values[6]),
            values[4], values[5], old?.AdvanceLinks);
        notebook.Save(book => { book.Topics.RemoveAll(topic => topic.Id == item.Id); book.Topics.Add(item); });
    });

    private void Consultation(Notebook notebook)
    {
        var selected = new HashSet<Guid>();
        var count = 30;
        OpenPage("Mi consulta", page =>
        [
            new("Preguntas", [new("Editar notas", notebook.Book.Consultation, () => Form("Notas de consulta",
                [new("Preguntas y notas", notebook.Book.Consultation, true)], values => notebook.Save(book => book.Consultation = values[0])))]),
            new("Selecciona resultados", notebook.Book.Readings.OrderByDescending(item => item.Date).Take(count)
                .Select(item => new MenuItem((selected.Contains(item.Id) ? "✓ " : "") + item.Marker,
                    $"{Format(item.Date)} · {Value(item)} {item.Unit}", () =>
                    {
                        if (!selected.Add(item.Id)) selected.Remove(item.Id);
                        page.Refresh();
                    })).Concat(More(notebook.Book.Readings.Count, count, () => { count += 30; page.Refresh(); })).ToArray()),
            new(null, [new("Compartir resumen", $"{selected.Count} resultados seleccionados", () =>
            {
                var lines = notebook.Book.Readings.Where(item => selected.Contains(item.Id)).OrderByDescending(item => item.Date)
                    .Select(item =>
                    {
                        var report = notebook.Book.Reports.Find(r => r.Id == item.ReportId);
                        var reference = report is null ? "" : $" · Informe: {report.Title}" + (item.Page is int p ? $" · Pág. {p}" : "");
                        return $"{Format(item.Date)} · {item.Marker} · {Value(item)} {item.Unit}{reference}";
                    });
                var body = $"{notebook.Area.Name} · Resumen para consulta\n\n{notebook.Book.Consultation}\n\n{string.Join("\n", lines)}";
                page.PresentViewController(new UIActivityViewController([new NSString(body)], null), true, null);
            })])
        ]);
    }

    private static void Source(MenuPage page, string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            page.Notice("Enlace inválido", "Usa una dirección HTTPS.");
            return;
        }
        UIApplication.SharedApplication.OpenUrl(NSUrl.FromString(url.AbsoluteUri)!, new UIApplicationOpenUrlOptions(), null);
    }
}
