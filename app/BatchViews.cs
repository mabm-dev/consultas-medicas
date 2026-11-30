using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chron;

internal sealed partial class MainWindow
{
    private void PasteTable(Report? report)
    {
        var form = new StackPanel();
        var table = Input("", "Tabla de resultados", true);
        table.MinHeight = 185;
        table.MaxHeight = 320;
        table.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Add(form, Text("Pega una tabla de Excel, una tabla Markdown o texto separado por punto y coma.", 14, Muted), 8);
        Add(form, Text("Cabecera: Fecha | Marcador | Valor | Unidad | Rango | Página | Método. Las tres últimas columnas son opcionales.", 13, Muted), 8);
        if (report is not null) Add(form, Text("Si falta la fecha en la tabla, se usará la fecha del informe.", 13, Muted), 8);
        Add(form, Field("Tabla", table), 8);
        List<ReviewRow> rows = [];
        if (!EditDialog("Pegar resultados", form, () =>
        {
            try { rows = ReadingImport.FromTable(table.Text, report?.Date); return null; }
            catch (FormatException ex) { return ex.Message; }
        }, saveLabel: "Revisar tabla")) return;
        ShowBatchReview(rows, report, false);
    }

    private void ReviewDocument(Report report)
    {
        using var cancel = new CancellationTokenSource();
        var popup = new Window
        {
            Title = "Leer resultados", Owner = this, Width = 470, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Background = BackgroundPaint, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new StackPanel { Margin = new Thickness(20) };
        var status = Text("Preparando la lectura en este equipo…", 14, Muted);
        var cancelButton = Action("Cancelar lectura", RequestCancel);
        Add(body, Text("Leyendo el informe", 22, Ink, true), 10);
        Add(body, status, 12);
        Add(body, cancelButton);
        popup.Content = body;
        Exception? error = null;
        List<ReviewRow> rows = [];
        var finished = false;
        popup.Closing += (_, e) =>
        {
            if (finished) return;
            RequestCancel();
            e.Cancel = true;
        };
        void RequestCancel()
        {
            cancel.Cancel();
            status.Text = "Cancelando después de la página actual…";
        }
        popup.Loaded += async (_, _) =>
        {
            try
            {
                rows = await ReadReport(report, (page, total) =>
                {
                    status.Text = $"Leyendo página {page} de {total}…";
                }, cancel.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally
            {
                finished = true;
                popup.Close();
            }
        };
        popup.ShowDialog();
        if (cancel.IsCancellationRequested) return;
        if (error is not null)
        {
            Error($"No se pudo leer el documento. {error.Message}");
            return;
        }
        if (rows.Count == 0)
        {
            Error("No se detectaron filas con números. Puedes probar con una foto más nítida o pegar una tabla transcrita.");
            return;
        }
        ShowBatchReview(rows, report, true);
    }

    private async Task<List<ReviewRow>> ReadReport(Report report, Action<int, int> progress, CancellationToken cancel)
    {
        using var ocr = await Task.Run(() => new PhotoOcr(), cancel);
        var result = new List<ReviewRow>();
        async Task ReadPage(BitmapSource image, int page)
        {
            cancel.ThrowIfCancellationRequested();
            result.AddRange(await Task.Run(() => ocr.Read(image, page, report.Date), cancel));
        }
        if (report.Photos is { Length: > 0 } photos)
        {
            for (var i = 0; i < photos.Length; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress(i + 1, photos.Length);
                await ReadPage(StoredPhoto(photos[i], 2400), i + 1);
            }
        }
        else if (report.Extension == ".pdf")
        {
            var (pdf, buffer) = await OpenPdf(store.GetDocument(report.Id));
            using (buffer)
            {
                for (var i = 0u; i < pdf.PageCount; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress((int)i + 1, (int)pdf.PageCount);
                    await ReadPage(await RenderPdfPage(pdf, i, 2000), (int)i + 1);
                }
            }
        }
        else
        {
            progress(1, 1);
            using var stream = new MemoryStream(store.GetDocument(report.Id));
            await ReadPage(LoadImage(stream, 2400), 1);
        }
        cancel.ThrowIfCancellationRequested();
        return result;
    }

    private void ShowBatchReview(List<ReviewRow> rows, Report? report, bool fromPhoto)
    {
        var popup = new Window
        {
            Title = "Revisar resultados", Owner = this, Width = 1150, Height = 630,
            MinWidth = 720, MinHeight = 485, Background = BackgroundPaint, FontFamily = FontFamily,
            FontSize = FontSize, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var layout = new DockPanel { Margin = new Thickness(21) };
        popup.Content = layout;
        var heading = new StackPanel();
        Add(heading, Text("Revisar resultados", 26, Ink, true), 4);
        Add(heading, Text(fromPhoto
            ? "Selecciona una fila para ver su recorte. Corrige los datos y marca las filas que quieras guardar."
            : "Revisa los valores y las unidades. Puedes editar cada fila o desmarcarla antes de guardar.", 14, Muted), 13);
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);

        var grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            SelectionUnit = DataGridSelectionUnit.FullRow, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, Background = Surface, BorderBrush = Line,
            RowBackground = Surface, AlternatingRowBackground = Rail, AlternationCount = 2,
            CanUserSortColumns = false, IsReadOnly = false,
            HorizontalGridLinesBrush = Line, VerticalGridLinesBrush = Line
        };
        var column = new FrameworkElementFactory(typeof(CheckBox));
        column.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        column.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        column.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding(nameof(ReviewRow.Include)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        grid.Columns.Add(new DataGridTemplateColumn { Header = "Guardar", CellTemplate = new DataTemplate { VisualTree = column }, Width = 69 });
        AddColumn("Fecha", nameof(ReviewRow.Date), 104);
        AddColumn("Marcador", nameof(ReviewRow.Marker), 154);
        AddColumn("Valor", nameof(ReviewRow.Value), 76);
        AddColumn("Unidad", nameof(ReviewRow.Unit), 82);
        AddColumn("Rango", nameof(ReviewRow.Range), 124);
        AddColumn("Página", nameof(ReviewRow.Page), 59);
        AddColumn("Método", nameof(ReviewRow.Method), 105);
        void AddColumn(string title, string property, double width) =>
            grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = new Binding(property), Width = width });

        var footer = new StackPanel { Margin = new Thickness(0, 11, 0, 0) };
        var feedback = Text("", 13, Paint("#A03226"));
        Add(footer, feedback, 7);
        var actions = new WrapPanel();
        Add(actions, Action("Guardar filas marcadas", () =>
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                feedback.Text = "Termina de editar la celda antes de guardar.";
                return;
            }
            var accepted = new List<Reading>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Include) continue;
                if (!ReadingImport.TryReading(rows[i], report?.Id, out var item, out var message))
                {
                    feedback.Text = $"Fila {i + 1}: {message}.";
                    grid.SelectedItem = rows[i];
                    grid.ScrollIntoView(rows[i]);
                    return;
                }
                accepted.Add(item!);
            }
            if (accepted.Count == 0)
            {
                feedback.Text = "Marca al menos una fila.";
                return;
            }
            if (Commit(() =>
            {
                foreach (var reading in accepted)
                    if (!personal.Readings.Any(existing => SameObservation(existing, reading))) personal.Readings.Add(reading);
            })) popup.DialogResult = true;
        }, true), 8);
        Add(actions, Action("Cancelar", () => popup.DialogResult = false));
        Add(footer, actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var sections = new Grid();
        sections.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72, GridUnitType.Star) });
        sections.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        sections.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28, GridUnitType.Star) });
        Place(sections, grid, 0);
        var reference = new StackPanel();
        Add(reference, Text(fromPhoto ? "Zona del documento" : "Fila pegada", 15, Ink, true), 8);
        var original = Text("", 14, Muted);
        var snippet = new Image { Stretch = Stretch.Uniform, MaxHeight = 150, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (fromPhoto) Add(reference, snippet, 8);
        Add(reference, original);
        Place(sections, Card(reference), 2);
        grid.SelectionChanged += (_, _) =>
        {
            var selected = grid.SelectedItem as ReviewRow;
            original.Text = selected?.Original ?? "";
            var preview = selected?.Source;
            snippet.Source = null;
            if (preview is null) return;
            using var image = new MemoryStream(preview);
            snippet.Source = LoadImage(image, 840);
        };
        grid.SelectedIndex = 0;
        layout.Children.Add(sections);
        if (popup.ShowDialog() == true)
        {
            if (report is not null) ShowReport(report);
            else Navigate("Mis informes");
        }
    }

    private static bool SameObservation(Reading first, Reading second) =>
        first.Date == second.Date && first.Value == second.Value && first.Qualifier == second.Qualifier &&
        first.Unit == second.Unit && first.Range == second.Range && first.ReportId == second.ReportId &&
        first.Page == second.Page && string.Equals(first.Method ?? "", second.Method ?? "", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Marker, second.Marker, StringComparison.OrdinalIgnoreCase);
}
