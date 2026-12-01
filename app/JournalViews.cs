using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Chron;

internal sealed partial class MainWindow
{
    private void ImportReport(Report? pending = null)
    {
        var picker = new OpenFileDialog
        {
            Title = "Elegir un informe",
            Filter = "Informes (*.pdf;*.jpg;*.jpeg;*.png)|*.pdf;*.jpg;*.jpeg;*.png",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) == true) EditReport(pending, picker.FileName);
    }

    private void EditReport(Report? previous, string? source = null, IReadOnlyList<PhotoDraft>? photos = null, bool newPending = false)
    {
        if (demo) return;
        var fields = new StackPanel();
        var name = Input(previous?.Title ?? (photos is null ? Path.GetFileNameWithoutExtension(source ?? "") : "Informe fotografiado"), "Título");
        var date = DateChoice(previous?.Date ?? DateOnly.FromDateTime(DateTime.Today));
        var kinds = Choice(Area.ReportKinds, "Tipo de prueba");
        kinds.SelectedItem = previous?.Kind ?? Area.ReportKinds[0];
        var notes = Input(previous?.Notes ?? "", "Apuntes", true);
        var laboratory = Input(previous?.Laboratory ?? "", "Laboratorio o centro");
        var expected = new DatePicker { SelectedDate = previous?.ExpectedDate?.ToDateTime(TimeOnly.MinValue), MinHeight = 34 };
        var topics = personal.Topics.ToArray();
        var related = Choice(new[] { "Sin vínculo" }.Concat(topics.Select(t => t.Title)), "Investigación relacionada");
        related.SelectedIndex = Array.FindIndex(topics, t => t.Id == previous?.TopicId) + 1;
        Add(fields, Field("Título", name), 10);
        Add(fields, Field("Fecha en que se realizó la prueba", date), 10);
        Add(fields, Field("Tipo de prueba", kinds), 10);
        Add(fields, Field("Laboratorio o centro (opcional)", laboratory), 10);
        Add(fields, Field("Apuntes", notes), 10);
        if (newPending || previous?.Stage == PendingResult)
            Add(fields, Field("Fecha prevista del resultado (opcional)", expected), 10);
        Add(fields, Field("Investigación relacionada", related), 10);
        var id = previous?.Id ?? Guid.NewGuid();
        var newPhotos = photos?.Select(photo => new ScanPage(Guid.NewGuid(), photo.Rotation)).ToArray();
        var imports = new List<(Guid Id, string Path)>();
        if (source is not null) imports.Add((id, source));
        if (photos is not null)
            for (var i = 0; i < photos.Count; i++) imports.Add((newPhotos![i].Id, photos[i].Path));
        if (!EditDialog(newPending ? "Registrar prueba pendiente" : previous is null ? "Importar informe" : "Editar ficha", fields, () =>
        {
            if (name.Text.Trim().Length == 0 || date.SelectedDate is not DateTime day || kinds.SelectedItem is not string kind)
                return "Indica un título, una fecha y un tipo de prueba.";
            var extension = source is null ? previous?.Extension ?? "" : Path.GetExtension(source).ToLowerInvariant();
            var topicId = related.SelectedIndex > 0 ? topics[related.SelectedIndex - 1].Id : (Guid?)null;
            var stage = imports.Count > 0 ? PendingReview : newPending ? PendingResult : previous?.Status;
            var due = expected.SelectedDate is DateTime expectedDay ? DateOnly.FromDateTime(expectedDay) : previous?.ExpectedDate;
            if (stage == PendingResult && expected.SelectedDate is null) due = null;
            var updated = new Report(id, DateOnly.FromDateTime(day), name.Text.Trim(), kind, extension, notes.Text.Trim(), topicId,
                newPhotos ?? previous?.Photos, stage, due, laboratory.Text.Trim(), previous?.SourceUrl);
            var written = new List<Guid>();
            try
            {
                foreach (var file in imports)
                {
                    store.Import(file.Id, file.Path);
                    written.Add(file.Id);
                }
            }
            catch (Exception ex)
            {
                Discard(written);
                return $"No se pudo importar. {ex.Message}";
            }
            if (Commit(() =>
            {
                if (previous is not null) personal.Reports.RemoveAll(r => r.Id == id);
                personal.Reports.Add(updated);
            })) return null;
            Discard(written);
            return "No se guardó el informe.";
        })) return;
        ShowReport(personal.Reports.Single(r => r.Id == id));
    }

    private void Discard(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            try { store.RemoveDocument(id); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void ShowReport(Report report)
    {
        content.Children.Clear();
        scroller.ScrollToTop();
        Add(content, Action("Volver a Mis informes", () => Navigate("Mis informes")), 13);
        Heading(report.Title, ReportSubtitle(report));
        if (!string.IsNullOrWhiteSpace(report.Laboratory)) Add(content, Text(report.Laboratory, 14, Muted), 13);
        if (!demo)
        {
            var actions = new WrapPanel();
            if (report.Stage == PendingResult)
            {
                Add(actions, Action("Adjuntar archivo", () => ImportReport(report), true), 8);
                Add(actions, Action("Adjuntar fotos", () => ShowPhotoTray(report)), 8);
            }
            else
            {
                if (report.HasDocument) Add(actions, Action("Leer resultados", () => ReviewDocument(report), true), 8);
                Add(actions, Action("Añadir resultado", () => EditReading(null, report)), 8);
                Add(actions, Action("Pegar tabla", () => PasteTable(report)), 8);
                var reviewState = report.Stage == PendingReview ? "Revisado" : PendingReview;
                Add(actions, Action(report.Stage == PendingReview ? "Marcar revisado" : "Dejar pendiente", () =>
                {
                    var updated = report with { Status = reviewState };
                    if (Commit(() => personal.Reports[personal.Reports.FindIndex(r => r.Id == report.Id)] = updated))
                        ShowReport(updated);
                }), 8);
            }
            Add(content, actions, 8);
            actions = new WrapPanel();
            Add(actions, Action("Editar ficha", () => EditReport(report)), 8);
            Add(actions, Action("Eliminar informe", () => DeleteReport(report)));
            Add(content, actions, 16);
        }
        if (report.Notes.Length > 0)
            Add(content, Card(Text(report.Notes)), 14);
        if (report.HasDocument)
        {
            Add(content, Text("Documento original", 18, Ink, true), 8);
            Add(content, Card(DocumentView(report)), 15);
        }
        if (Current.Topics.Find(t => t.Id == report.TopicId) is { } topic)
        {
            var evidence = new StackPanel();
            Add(evidence, Text("Investigación relacionada", 13, Accent, true), 5);
            Add(evidence, Text(topic.Title, 17, Ink, true), 5);
            Add(evidence, Text(topic.Question), 5);
            if (topic.Findings.Length > 0) Add(evidence, Text(topic.Findings, 13, Muted), 10);
            if (topic.Source.Length > 0) Add(evidence, Action("Leer fuente", () => OpenSource(topic.Source)));
            if (topic.AdvanceLinks is { Length: > 0 }) Add(evidence, Action("Avances vinculados", () => OpenTopicAdvances(topic)), 5);
            Add(content, Card(evidence), 15);
        }
        Add(content, Text("Resultados vinculados", 18, Ink, true), 8);
        var readings = Current.Readings.Where(r => r.ReportId == report.Id).ToArray();
        if (readings.Length == 0) Add(content, Text("Todavía no hay resultados vinculados.", 14, Muted), 12);
        foreach (var reading in readings)
            Add(content, Entry($"{reading.Marker} · {ValueLabel(reading)} {reading.Unit}",
                $"{Format(reading.Date)}{(reading.Page is int page ? $" · página {page}" : "")}",
                () => EditReading(reading, report)), 8);
    }

    private void DeleteReport(Report report)
    {
        if (MessageBox.Show(this, "El informe dejará de estar en el cuaderno. Las mediciones vinculadas se conservarán como resultados independientes.",
            "Eliminar informe", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (!Commit(() =>
        {
            personal.Reports.RemoveAll(r => r.Id == report.Id);
            for (var i = 0; i < personal.Readings.Count; i++)
                if (personal.Readings[i].ReportId == report.Id)
                    personal.Readings[i] = personal.Readings[i] with { ReportId = null, Page = null };
        })) return;
        try
        {
            store.RemoveDocument(report.Id);
            foreach (var page in report.Photos ?? []) store.RemoveDocument(page.Id);
        }
        catch (Exception ex) { Error($"La ficha se eliminó. No se pudo borrar el archivo cifrado. {ex.Message}"); }
        Navigate("Mis informes");
    }

    private void EditReading(Reading? previous, Report? report = null)
    {
        var fields = new StackPanel();
        var name = Input(previous?.Marker ?? "", "Marcador");
        var value = Input(previous is null ? "" : ValueLabel(previous), "Valor");
        var unit = Input(previous?.Unit ?? "", "Unidad");
        var range = Input(previous?.Range ?? "", "Rango de referencia");
        var method = Input(previous?.Method ?? "", "Método");
        var date = DateChoice(previous?.Date ?? report?.Date ?? DateOnly.FromDateTime(DateTime.Today));
        var page = Input(previous?.Page?.ToString() ?? "", "Página");
        Add(fields, Field("Marcador", name), 9);
        var row = Columns();
        Place(row, Field("Valor", value), 0);
        Place(row, Field("Unidad", unit), 2);
        Add(fields, row, 9);
        Add(fields, Field("Fecha en que se realizó la prueba", date), 9);
        Add(fields, Field("Rango tal como aparece en el informe (opcional)", range), 9);
        Add(fields, Field("Método tal como aparece en el informe (opcional)", method), 9);
        if (report is not null) Add(fields, Field("Página del informe (opcional)", page), 9);
        if (demo)
        {
            fields.IsEnabled = false;
            EditDialog("Resultado de ejemplo", fields, null);
            return;
        }
        var deleted = false;
        var saved = EditDialog(previous is null ? "Añadir resultado" : "Editar resultado", fields, () =>
        {
            if (name.Text.Trim().Length == 0 || unit.Text.Trim().Length == 0 || date.SelectedDate is not DateTime day)
                return "Indica el marcador, la unidad y la fecha.";
            if (!ReadingImport.ParseValue(value.Text, out var amount, out var qualifier))
                return "Escribe un número sin separador de miles, por ejemplo 12,5 o <5.";
            int? pageNumber = null;
            if (report is not null && page.Text.Trim().Length > 0)
            {
                if (!int.TryParse(page.Text, out var parsed) || parsed < 1) return "La página debe ser un entero a partir de 1.";
                pageNumber = parsed;
            }
            var reading = new Reading(previous?.Id ?? Guid.NewGuid(), DateOnly.FromDateTime(day),
                name.Text.Trim(), amount, unit.Text.Trim().Replace('μ', 'µ'), range.Text.Trim(), report?.Id, pageNumber,
                qualifier.Length > 0 ? qualifier : null, value.Text.Trim(), method.Text.Trim());
            return Commit(() =>
            {
                if (previous is not null) personal.Readings.RemoveAll(r => r.Id == previous.Id);
                personal.Readings.Add(reading);
            }) ? null : "No se guardó el resultado.";
        }, previous is null ? null : () =>
        {
            if (MessageBox.Show(this, "¿Eliminar este resultado del historial?", "Eliminar resultado",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return false;
            deleted = Commit(() => personal.Readings.RemoveAll(r => r.Id == previous.Id));
            return deleted;
        });
        if (!saved && !deleted) return;
        if (report is not null) ShowReport(report);
        else Navigate(section);
    }

    private FrameworkElement DocumentView(Report report)
    {
        if (report.Photos is { Length: > 0 } photos) return PhotoDocument(photos);
        var box = new StackPanel();
        var view = new Image { MaxHeight = 570, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(view, $"Vista de {report.Title}");
        var status = Text("Abre la vista previa para leer el original.", 13, Muted);
        var controls = new WrapPanel();
        var open = Action("Ver original", () => { });
        Add(controls, open, 7);
        Add(box, controls, 7);
        Add(box, status, 7);
        Add(box, view);
        PdfDocument? pdf = null;
        InMemoryRandomAccessStream? sourceBuffer = null;
        var currentPage = 0u;
        var previous = Action("Anterior", () => { });
        var next = Action("Siguiente", () => { });
        var busy = false;
        var unloaded = false;
        async Task Display(int offset)
        {
            if (busy) return;
            busy = true;
            open.IsEnabled = previous.IsEnabled = next.IsEnabled = false;
            status.Text = "Cargando documento…";
            try
            {
                if (report.Extension == ".pdf")
                {
                    if (pdf is null)
                    {
                        (pdf, sourceBuffer) = await OpenPdf(store.GetDocument(report.Id));
                    }
                    currentPage = (uint)Math.Clamp((long)currentPage + offset, 0, pdf.PageCount - 1L);
                    view.Source = await RenderPdfPage(pdf, currentPage);
                    status.Text = $"Página {currentPage + 1} de {pdf.PageCount}";
                    if (!controls.Children.Contains(previous))
                    {
                        Add(controls, previous, 7);
                        Add(controls, next);
                    }
                    previous.IsEnabled = currentPage > 0;
                    next.IsEnabled = currentPage + 1 < pdf.PageCount;
                }
                else
                {
                    using var stream = new MemoryStream(store.GetDocument(report.Id));
                    view.Source = LoadImage(stream);
                    status.Text = "Imagen original";
                }
                open.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                status.Text = $"No se pudo mostrar el documento. {ex.Message}";
                open.IsEnabled = true;
                open.Visibility = Visibility.Visible;
            }
            finally
            {
                busy = false;
                if (unloaded) sourceBuffer?.Dispose();
            }
        }
        open.Click += async (_, _) => await Display(0);
        previous.Click += async (_, _) => await Display(-1);
        next.Click += async (_, _) => await Display(1);
        box.Unloaded += (_, _) =>
        {
            unloaded = true;
            if (!busy) sourceBuffer?.Dispose();
        };
        return box;
    }

    internal static async Task<(PdfDocument Pdf, InMemoryRandomAccessStream Buffer)> OpenPdf(byte[] content)
    {
        var buffer = new InMemoryRandomAccessStream();
        try
        {
            using (var writer = new DataWriter(buffer.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(content);
                await writer.StoreAsync();
                await writer.FlushAsync();
            }
            buffer.Seek(0);
            var pdf = await PdfDocument.LoadFromStreamAsync(buffer);
            if (pdf.PageCount == 0) throw new InvalidDataException("El PDF no contiene páginas.");
            return (pdf, buffer);
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    internal static async Task<BitmapImage> RenderPdfPage(PdfDocument document, uint number, uint width = 1300)
    {
        using var page = document.GetPage(number);
        using var rendered = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(rendered, new PdfPageRenderOptions { DestinationWidth = width });
        rendered.Seek(0);
        using var stream = rendered.AsStreamForRead();
        return LoadImage(stream, (int)width);
    }

    private static BitmapImage LoadImage(Stream source, int width = 1560)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = source;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static DatePicker DateChoice(DateOnly date)
    {
        var picker = new DatePicker { SelectedDate = date.ToDateTime(TimeOnly.MinValue), MinHeight = 34 };
        AutomationProperties.SetName(picker, "Fecha");
        return picker;
    }

    private bool EditDialog(string title, StackPanel fields, Func<string?>? save, Func<bool>? remove = null, string saveLabel = "Guardar")
    {
        var popup = new Window
        {
            Title = title, Owner = IsVisible ? this : null, Width = 505, MaxHeight = SystemParameters.WorkArea.Height - 35,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = BackgroundPaint,
            FontFamily = FontFamily, FontSize = FontSize, Language = Language
        };
        var body = new StackPanel { Margin = new Thickness(19) };
        var inputScroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        popup.Content = inputScroll;
        Add(body, Text(title, 23, Ink, true), 15);
        Add(body, fields, 8);
        var feedback = Text("", 13, Paint("#A03226"));
        Add(body, feedback, 9);
        var actions = new WrapPanel();
        if (save is not null)
            Add(actions, Action(saveLabel, () =>
            {
                var error = save();
                if (error is null) popup.DialogResult = true;
                else feedback.Text = error;
            }, true), 7);
        Add(actions, Action(save is null ? "Cerrar" : "Cancelar", () => popup.DialogResult = false), 7);
        if (remove is not null) Add(actions, Action("Eliminar", () => { if (remove()) popup.DialogResult = false; }));
        Add(body, actions);
        return popup.ShowDialog() == true;
    }
}
