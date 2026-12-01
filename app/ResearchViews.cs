using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Chron;

internal sealed partial class MainWindow
{
    private Guid? selectedAdvanceTopic;

    private void OpenTopicAdvances(Topic topic)
    {
        selectedAdvanceTopic = topic.Id;
        Navigate("Avances");
    }

    private void ShowAdvances()
    {
        var title = Area.Key == HealthArea.Crohn.Key ? "Avances en Crohn" : $"Avances · {Area.Name}";
        var advancesInArea = Area.Advances;
        if (advancesInArea.Length == 0)
        {
            Heading(title, "Las fuentes seleccionadas para este tema aparecerán aquí.");
            var empty = new StackPanel();
            Add(empty, Text("Aún no hay publicaciones en este cuaderno. En I+D puedes guardar tus preguntas y enlaces a fuentes.", 14, Muted), 12);
            Add(empty, Action("Ir a I+D", () => Navigate("I+D")));
            Add(content, Card(empty));
            return;
        }
        Heading(title, "Selección de guías y estudios revisada el 29 de noviembre de 2026.");
        var filter = Choice(new[] { "Todos" }.Concat(advancesInArea.Select(a => a.Type).Distinct()), "Tipo de publicación");
        var topics = Current.Topics.ToArray();
        var topicFilter = Choice(new[] { "Todas las preguntas" }.Concat(topics.Select(t => t.Title)), "Pregunta de I+D");
        var columns = Columns();
        Place(columns, Field("Tipo de publicación", filter), 0);
        Place(columns, Field("Pregunta de I+D", topicFilter), 2);
        Add(content, columns, 14);
        var results = new StackPanel();
        Add(content, results);
        void Populate()
        {
            results.Children.Clear();
            var topic = topicFilter.SelectedIndex > 0 ? topics[topicFilter.SelectedIndex - 1] : null;
            selectedAdvanceTopic = topic?.Id;
            if (!demo && topic is not null)
                Add(results, Action("Editar vínculos de la pregunta", () => EditTopic(topic)), 10);
            var advances = advancesInArea.Where(a => (filter.SelectedIndex == 0 || a.Type == filter.SelectedItem as string)
                && (topic is null || topic.AdvanceLinks?.Contains(a.Link) == true)).ToArray();
            foreach (var advance in advances)
            {
                var card = new StackPanel();
                Add(card, Text($"{advance.Type} · {FormatPublication(advance.Date)}", 13, Accent, true), 4);
                Add(card, Text(advance.Title, 19, Ink, true), 6);
                Add(card, Text(advance.Summary), 5);
                Add(card, Text(advance.Limit, 13, Muted), 12);
                var links = new WrapPanel();
                Add(links, Action("Leer fuente", () => OpenSource(advance.Link)), 8);
                Add(links, Action("Preguntar a la IA", () => AskAboutAdvance(advance)));
                Add(card, links);
                Add(results, Card(card), 10);
            }
            if (advances.Length == 0) Add(results, Card(Text("No hay publicaciones vinculadas con estos filtros.", 14, Muted)));
        }
        topicFilter.SelectedIndex = Array.FindIndex(topics, t => t.Id == selectedAdvanceTopic) + 1;
        filter.SelectionChanged += (_, _) => Populate();
        topicFilter.SelectionChanged += (_, _) => Populate();
        filter.SelectedIndex = 0;
    }

    private static string FormatPublication(string text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", out var date) ? Format(date) : text;

    private void ShowResearch()
    {
        Heading("I+D", "Organiza preguntas, guarda fuentes y resume lo que se sabe.");
        if (!demo) Add(content, Action("Nueva pregunta", () => EditTopic(null), true, "\uE710"), 16);
        Add(content, StudySearch(), 15);

        var status = Choice(new[] { "Todas" }.Concat(ReferenceMaterial.States), "Estado");
        Add(content, Field("Estado", status), 12);
        var list = new StackPanel();
        Add(content, list);
        void Populate()
        {
            list.Children.Clear();
            foreach (var topic in Current.Topics.Where(t => status.SelectedIndex == 0 || t.Status == status.SelectedItem as string))
            {
                var card = new StackPanel();
                var reviewed = topic.ReviewedOn is DateOnly date ? $" · Revisada el {Format(date)}" : "";
                Add(card, Text($"{topic.Status}{reviewed}", 13, Accent, true), 3);
                Add(card, Text(topic.Title, 19, Ink, true), 5);
                Add(card, Text(topic.Question), 7);
                if (topic.Findings.Length > 0) Add(card, Text(topic.Findings, 14, Muted), 8);
                if (!string.IsNullOrWhiteSpace(topic.Population)) Add(card, Text($"Población · {topic.Population}", 13, Muted), 5);
                if (!string.IsNullOrWhiteSpace(topic.OpenQuestions)) Add(card, Text($"Dudas abiertas · {topic.OpenQuestions}", 13, Muted), 8);
                var actions = new WrapPanel();
                if (!demo) Add(actions, Action("Editar ficha", () => EditTopic(topic)), 8);
                if (topic.Source.Length > 0) Add(actions, Action("Leer fuente", () => OpenSource(topic.Source)), 8);
                if (Area.Advances.Length > 0) Add(actions, Action("Avances vinculados", () => OpenTopicAdvances(topic)), 8);
                if (actions.Children.Count > 0) Add(card, actions);
                Add(list, Card(card), 10);
            }
            if (list.Children.Count == 0) Add(list, Card(Text("No hay preguntas en este estado.", 14, Muted)));
        }
        status.SelectionChanged += (_, _) => Populate();
        status.SelectedIndex = 0;
    }

    // La última búsqueda se conserva al cambiar de sección.
    private string studyTerms = "";
    private int studyFilter;
    private bool studyNewest;
    private (int Total, List<Study> Studies)? studyResults;
    private string? studySearchedAs;
    private CancellationTokenSource? studySearch;

    private Border StudySearch()
    {
        var search = new StackPanel();
        var query = Input(studyTerms, "Términos de búsqueda");
        query.MaxLength = EuropePmcClient.MaxQuery;
        var find = Action("Buscar estudios", () => { }, true, "");
        find.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(find, Dock.Right);
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(find);
        row.Children.Add(query);
        Add(search, Field("Buscar estudios (Europe PMC, incluye PubMed)", row), 8);

        var filter = Choice(["Todos los estudios", "Revisiones y metaanálisis", "Ensayos clínicos"], "Tipo de estudio");
        filter.SelectedIndex = studyFilter;
        var order = Choice(["Más relevantes", "Más recientes"], "Orden");
        order.SelectedIndex = studyNewest ? 1 : 0;
        var columns = Columns();
        Place(columns, Field("Tipo de estudio", filter), 0);
        Place(columns, Field("Orden", order), 2);
        Add(search, columns, 6);
        var translate = new CheckBox
        {
            Content = Text("Traducir al inglés con la IA (encuentra muchos más estudios)", 13), Foreground = Ink,
            IsChecked = preferences.TranslateSearch
        };
        translate.Click += (_, _) => SavePreferences(preferences with { TranslateSearch = translate.IsChecked == true });
        Add(search, translate, 6);
        Add(search, Text("Puedes escribir en español, por ejemplo «cansancio y anemia». Los términos se envían a la IA para traducirlos " +
            "y a Europe PMC (EMBL-EBI) para buscar. No se envía nada de tu cuaderno.", 12, Muted), 6);
        var external = new WrapPanel();
        Add(external, Action("Abrir en PubMed", () =>
        {
            var value = query.Text.Trim();
            OpenSource(value.Length == 0 ? "https://pubmed.ncbi.nlm.nih.gov/" :
                $"https://pubmed.ncbi.nlm.nih.gov/?term={Uri.EscapeDataString(value)}");
        }), 8);
        Add(search, external, 8);
        var status = Text("", 13, Accent);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Add(search, status, 6);
        var results = new StackPanel();
        Add(search, results);

        void Show()
        {
            results.Children.Clear();
            if (studyResults is not { } found) return;
            status.Text = (found.Studies.Count == 0 ? "No hay estudios con resumen para esa búsqueda."
                : $"{found.Studies.Count} de {found.Total:N0} estudios con resumen.") +
                (studySearchedAs is { } used ? $" Buscado en inglés como «{used}»." : "");
            foreach (var study in found.Studies)
            {
                var card = new StackPanel();
                Add(card, Text($"{study.Kind} · {study.Year}", 13, Accent, true), 3);
                Add(card, Text(study.Title, 16, Ink, true), 4);
                if (study.Citation.Length > 0) Add(card, Text(study.Citation, 12, Muted), 6);
                var excerpt = study.Abstract.Length > 420 ? study.Abstract[..420].TrimEnd() + "…" : study.Abstract;
                Add(card, Text(excerpt, 13), 8);
                var actions = new WrapPanel();
                Add(actions, Action("Leer fuente", () => OpenSource(study.Link)), 8);
                Add(actions, Action("Preguntar a la IA", () => AskAboutStudy(study)), 8);
                if (!demo)
                {
                    var keep = Action("Guardar en I+D", () => { }, false, "\uE74E");
                    keep.Click += (_, _) => keep.Content = SaveStudy(study) ? "Guardado en I+D" : keep.Content;
                    Add(actions, keep, 8);
                }
                Add(card, actions);
                var item = Card(card);
                item.Background = Rail;
                Add(results, item, 8);
            }
        }

        async void Run()
        {
            var terms = query.Text.Trim();
            if (terms.Length == 0) { status.Text = "Escribe qué quieres buscar."; return; }
            studySearch?.Cancel();
            using var request = new CancellationTokenSource();
            studySearch = request;
            studyTerms = terms;
            studyFilter = Math.Max(0, filter.SelectedIndex);
            studyNewest = order.SelectedIndex == 1;
            find.IsEnabled = false;
            status.Text = "Buscando…";
            try
            {
                var searchTerms = terms;
                studySearchedAs = null;
                var key = aiSettings.EffectiveKey;
                if (translate.IsChecked == true && !string.IsNullOrWhiteSpace(key) && OpenRouterClient.ValidKey(key))
                {
                    status.Text = "Traduciendo la búsqueda…";
                    try
                    {
                        if (await OpenRouterClient.Default.SearchTermsAsync(key, aiSettings.Model, terms, BriefFor(Area), request.Token) is { } english)
                        {
                            searchTerms = english;
                            if (!string.Equals(english, terms, StringComparison.OrdinalIgnoreCase)) studySearchedAs = english;
                        }
                    }
                    catch (Exception) when (!request.IsCancellationRequested) { /* Sin traducción: se busca tal cual. */ }
                    status.Text = "Buscando…";
                }
                studyResults = await EuropePmcClient.Default.SearchAsync(searchTerms, (StudyFilter)studyFilter, studyNewest, request.Token);
                Show();
            }
            catch (OperationCanceledException) { if (!request.IsCancellationRequested) status.Text = "Europe PMC tardó demasiado."; }
            catch (HttpRequestException) { status.Text = "No se pudo conectar con Europe PMC. Revisa tu conexión."; }
            catch (InvalidOperationException ex) { status.Text = ex.Message; }
            finally
            {
                if (ReferenceEquals(studySearch, request)) studySearch = null;
                find.IsEnabled = true;
            }
        }

        find.Click += (_, _) => Run();
        query.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            if (find.IsEnabled) Run();
        };
        Show();
        return Card(search);
    }

    /// <summary>El diario de las últimas 4 semanas en un elemento del resumen (como en el iPhone).</summary>
    internal static ConsultationItem? DailySummary(IEnumerable<DailyEntry> entries, DateOnly today)
    {
        var recent = entries.Where(d => d.Date > today.AddDays(-29) && d.Date <= today).ToArray();
        if (recent.Length == 0) return null;
        string? Average(Func<DailyEntry, int?> value)
        {
            var values = recent.Select(value).OfType<int>().ToArray();
            return values.Length == 0 ? null : (values.Average()).ToString("0.#", Spanish);
        }
        int? Max(Func<DailyEntry, int?> value) => recent.Select(value).OfType<int>().DefaultIfEmpty().Max() is var m && recent.Any(d => value(d) is not null) ? m : null;
        var parts = new List<string>();
        if (Average(d => d.Pain) is { } pain) parts.Add($"dolor medio {pain}/10 (máximo {Max(d => d.Pain)})");
        if (Average(d => d.Stools) is { } stools) parts.Add($"{stools} deposiciones al día de media (máximo {Max(d => d.Stools)})");
        parts.Add($"{recent.Count(d => d.Blood == true)} días con sangre");
        if (Average(d => d.Fatigue) is { } fatigue) parts.Add($"cansancio medio {fatigue}/10");
        if (Average(d => d.Mood) is { } mood) parts.Add($"ánimo medio {mood}/10");
        var notes = recent.Where(d => !string.IsNullOrWhiteSpace(d.Notes)).OrderBy(d => d.Date).TakeLast(5)
            .Select(d => $"{Format(d.Date)}: {d.Notes}");
        return new ConsultationItem("Diario de síntomas", $"Últimas 4 semanas · {recent.Length} días apuntados",
            string.Join("\n", new[] { string.Join(" · ", parts) }.Concat(notes)));
    }

    /// <summary>Lo guardado de una lectura, en texto llano para el resumen de consulta (sin marcas de formato y acotado).</summary>
    internal static string ConsultationFindings(Topic topic)
    {
        var lines = topic.Findings.Replace("\r", "").Split('\n')
            .Select(l => l.Trim().TrimStart('#', '>', ' ').Replace("**", "").Replace("`", ""))
            .Where(l => l.Length > 0 && !l.StartsWith("[Respuesta cortada", StringComparison.Ordinal));
        var text = string.Join("\n", lines);
        if (text.Length > 900) text = text[..900].TrimEnd() + "…";
        return topic.Source.Length > 0 ? $"{text}\nFuente: {topic.Source}" : text;
    }

    /// <summary>Guarda un estudio encontrado como ficha de I+D, para volver a él. No duplica el mismo enlace.</summary>
    private bool SaveStudy(Study study)
    {
        if (demo) return false;
        if (personal.Topics.Any(t => t.Source == study.Link))
        {
            Error("Este estudio ya está guardado en I+D.");
            return false;
        }
        var topic = new Topic(Guid.NewGuid(), study.Title, ReferenceMaterial.States[0], "¿Qué aporta este estudio?",
            $"{study.Kind} · {study.Citation}", study.Link, null);
        return Commit(() => personal.Topics.Add(topic));
    }

    /// <summary>Guarda una respuesta de la IA como ficha de I+D: el título del estudio si lo hay, la explicación y el enlace.</summary>
    private void SaveAnswer(AiTurn turn)
    {
        if (demo || chat.Area.Key != Area.Key || turn.Answer is null)
        {
            chat.Messages[chat.Selected] = "Abre tus datos de este cuaderno para guardar la respuesta.";
            updateAiPanel?.Invoke(false);
            return;
        }
        var answer = turn.Answer.Replace(OpenRouterClient.CutNote, "").Trim();
        if (personal.Topics.Any(t => t.Findings == answer))
        {
            chat.Messages[chat.Selected] = "Esta respuesta ya está guardada en I+D.";
            updateAiPanel?.Invoke(false);
            return;
        }
        var (title, question) = AnswerTitle(turn.Question);
        var link = System.Text.RegularExpressions.Regex.Match(turn.Question, @"https://[^\s]+").Value;
        var topic = new Topic(Guid.NewGuid(), title, "Resumida", question, answer, link, DateOnly.FromDateTime(DateTime.Today));
        chat.Messages[chat.Selected] = Commit(() => personal.Topics.Add(topic))
            ? "Respuesta guardada en I+D." : "No se pudo guardar la respuesta.";
        updateAiPanel?.Invoke(false);
        if (section == "I+D") Navigate("I+D");
    }

    /// <summary>Si la pregunta es la de un estudio, su título; si no, la propia pregunta acortada.</summary>
    internal static (string Title, string Question) AnswerTitle(string question)
    {
        var lines = question.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length > 1 && lines[0].StartsWith("Explícame este estudio", StringComparison.Ordinal))
            return (AiThreadContext.Title(lines[1]), "¿Qué aporta este estudio?");
        var text = AiThreadContext.Title(question);
        return (text, question.Length > 600 ? text : question.Trim());
    }

    private void EditTopic(Topic? previous)
    {
        var fields = new StackPanel();
        var title = Input(previous?.Title ?? "", "Título");
        var question = Input(previous?.Question ?? "", "Pregunta", true);
        var status = Choice(ReferenceMaterial.States, "Estado");
        status.SelectedItem = previous?.Status ?? ReferenceMaterial.States[0];
        var findings = Input(previous?.Findings ?? "", "Hallazgo y límites", true);
        var source = Input(previous?.Source ?? "", "Fuente");
        var date = new DatePicker { SelectedDate = previous?.ReviewedOn?.ToDateTime(TimeOnly.MinValue), MinHeight = 34 };
        var population = Input(previous?.Population ?? "", "Población estudiada", true);
        var openQuestions = Input(previous?.OpenQuestions ?? "", "Dudas abiertas", true);
        Add(fields, Field("Título", title), 8);
        Add(fields, Field("Pregunta", question), 8);
        Add(fields, Field("Estado", status), 8);
        Add(fields, Field("Hallazgo y límites", findings), 8);
        Add(fields, Field("Población estudiada", population), 8);
        Add(fields, Field("Dudas abiertas", openQuestions), 8);
        Add(fields, Field("Fecha de revisión (opcional)", date), 8);
        Add(fields, Field("Enlace a la fuente (opcional)", source), 8);
        if (Area.Advances.Length > 0) Add(fields, Text("Vincular publicaciones de Avances", 13, Ink, true), 6);
        var advanceChoices = Area.Advances.Select(a =>
        {
            var box = new CheckBox
            {
                IsChecked = previous?.AdvanceLinks?.Contains(a.Link) == true,
                Content = Text(a.Title), Foreground = Ink
            };
            AutomationProperties.SetName(box, a.Title);
            Add(fields, box, 6);
            return (a.Link, Box: box);
        }).ToArray();
        var deleted = false;
        var saved = EditDialog(previous is null ? "Nueva pregunta" : "Editar investigación", fields, () =>
        {
            if (title.Text.Trim().Length == 0 || question.Text.Trim().Length == 0 || status.SelectedItem is not string state)
                return "Indica un título, una pregunta y su estado.";
            var url = source.Text.Trim();
            if (url.Length > 0 && (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps))
                return "Introduce un enlace HTTPS a la fuente.";
            var topic = new Topic(previous?.Id ?? Guid.NewGuid(), title.Text.Trim(), state, question.Text.Trim(), findings.Text.Trim(), url,
                date.SelectedDate is DateTime day ? DateOnly.FromDateTime(day) : null, population.Text.Trim(), openQuestions.Text.Trim(),
                advanceChoices.Where(a => a.Box.IsChecked == true).Select(a => a.Link).ToArray());
            return Commit(() =>
            {
                var index = personal.Topics.FindIndex(t => t.Id == topic.Id);
                if (index >= 0) personal.Topics[index] = topic;
                else personal.Topics.Add(topic);
            }) ? null : "No se guardó la ficha.";
        }, previous is null ? null : () =>
        {
            if (MessageBox.Show(this, "¿Eliminar esta ficha de investigación?", "Eliminar ficha",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return false;
            deleted = Commit(() =>
            {
                personal.Topics.RemoveAll(t => t.Id == previous.Id);
                for (var i = 0; i < personal.Reports.Count; i++)
                    if (personal.Reports[i].TopicId == previous.Id)
                        personal.Reports[i] = personal.Reports[i] with { TopicId = null };
            });
            return deleted;
        });
        if (saved || deleted) Navigate(section);
    }

    private void ShowConsultation()
    {
        Heading("Mi consulta", "Reúne preguntas y elige los resultados que quieres llevar a la visita.");
        var notes = Input(Current.Consultation, "Preguntas y notas", true);
        notes.IsReadOnly = demo;
        Add(content, Card(Field("Preguntas y notas", notes)), 13);
        if (!demo)
        {
            var status = Text("", 13, Muted);
            var noteActions = new WrapPanel();
            Add(noteActions, Action("Guardar notas", () =>
            {
                if (Commit(() => personal.Consultation = notes.Text)) status.Text = "Notas guardadas.";
            }, true), 8);
            Add(noteActions, DictateButton(notes), 8);
            Add(content, noteActions, 7);
            Add(content, status, 13);
        }
        var items = Current.Readings.OrderByDescending(r => r.Date).Select(r =>
        {
            var report = Current.Reports.Find(item => item.Id == r.ReportId);
            var details = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.Range)) details.Add($"Rango del informe: {r.Range}");
            if (report is not null)
            {
                details.Add($"Informe: {report.Title}{(r.Page is int page ? $", pág. {page}" : "")}");
                if (!string.IsNullOrWhiteSpace(report.Laboratory)) details.Add(report.Laboratory);
            }
            return (Item: new ConsultationItem("Resultados", $"{Format(r.Date)} · {r.Marker} · {ValueLabel(r)} {r.Unit}", string.Join(" · ", details)),
                Date: (DateOnly?)r.Date);
        }).Concat(Current.Reports.OrderByDescending(r => r.Date)
            .Select(r => (Item: new ConsultationItem("Informes", $"{Format(r.Date)} · {r.Title} · {r.Kind}", r.Laboratory ?? ""), Date: (DateOnly?)r.Date)))
        .Concat(Current.Timeline.OrderByDescending(e => e.Date)
            .Select(e => (Item: new ConsultationItem("Síntomas, citas y cambios", $"{Format(e.Date)} · {e.Kind} · {e.Title}", e.Notes), Date: (DateOnly?)e.Date)))
        .Concat(Current.Topics.Where(t => t.Findings.Trim().Length > 0)
            .Select(t => (Item: new ConsultationItem("Lo que he leído", t.Title, ConsultationFindings(t)), Date: t.ReviewedOn)))
        .Concat((Current.Medications ?? []).Where(m => m.ActiveOn(DateOnly.FromDateTime(DateTime.Today)))
            .Select(m => (Item: new ConsultationItem("Medicación actual", string.Join(" · ", new[] { m.Name, m.Dose }.Where(x => !string.IsNullOrWhiteSpace(x))),
                string.Join(" · ", new[] { m.Schedule, m.Start is DateOnly start ? $"desde {Format(start)}" : null }.Where(x => !string.IsNullOrWhiteSpace(x)))),
                Date: (DateOnly?)DateOnly.FromDateTime(DateTime.Today))))
        .Concat(DailySummary(Current.Daily ?? [], DateOnly.FromDateTime(DateTime.Today)) is { } diary
            ? [(Item: diary, Date: (DateOnly?)DateOnly.FromDateTime(DateTime.Today))] : []).ToArray();
        var choices = new List<(ConsultationItem Item, DateOnly? Date, CheckBox Box)>();
        if (!demo && items.Length > 0)
        {
            var since = DateOnly.FromDateTime(DateTime.Today.AddMonths(-3));
            var quick = Action("Marcar lo de los últimos 3 meses", () =>
            {
                foreach (var choice in choices)
                    if (choice.Date is DateOnly day && day >= since) choice.Box.IsChecked = true;
            });
            quick.ToolTip = "Marca resultados, informes, anotaciones y lecturas desde " + Format(since);
            Add(content, quick, 12);
        }
        foreach (var category in items.GroupBy(i => i.Item.Kind))
        {
            Add(content, Text(category.Key, 17, Ink, true), 8);
            foreach (var (item, date) in category)
            {
                var box = new CheckBox { Content = Text(item.Label), Foreground = Ink };
                AutomationProperties.SetName(box, item.Label);
                Add(content, Card(box), 6);
                choices.Add((item, date, box));
            }
        }
        if (demo) return;
        var export = new WrapPanel();
        Add(export, Action("Exportar PDF", () => Export(true), true), 8);
        Add(export, Action("Exportar texto", () => Export(false)), 8);
        Add(content, export, 8);

        void Export(bool asPdf)
        {
            var selected = choices.Where(c => c.Box.IsChecked == true).Select(c => c.Item).ToArray();
            if (selected.Length == 0 && string.IsNullOrWhiteSpace(notes.Text))
            {
                Error("Selecciona al menos un elemento o escribe una pregunta para el resumen.");
                return;
            }
            var picker = asPdf
                ? new SaveFileDialog { Filter = "Documento PDF (*.pdf)|*.pdf", FileName = "Resumen-consulta.pdf" }
                : new SaveFileDialog { Filter = "Documento de texto (*.txt)|*.txt", FileName = "Resumen-consulta.txt" };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                if (asPdf) ConsultationPdf.Save(picker.FileName, Format(DateOnly.FromDateTime(DateTime.Today)), notes.Text, selected, Area.Name);
                else
                {
                    var report = new StringBuilder($"{Area.Name} · Resumen para consulta").AppendLine().AppendLine().AppendLine(notes.Text);
                    foreach (var group in selected.GroupBy(c => c.Kind))
                    {
                        report.AppendLine().AppendLine(group.Key);
                        foreach (var item in group)
                        {
                            report.AppendLine(item.Label);
                            if (item.Detail.Length > 0) report.AppendLine(item.Detail);
                        }
                    }
                    File.WriteAllText(picker.FileName, report.ToString());
                }
                Error("Resumen exportado.");
            }
            catch (Exception ex) { Error($"No se pudo exportar. {ex.Message}"); }
        }
    }
}
