using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Chron;

internal sealed partial class MainWindow : Window
{
    private static readonly SolidColorBrush Ink = Paint("#1B302B");
    private static readonly SolidColorBrush Muted = Paint("#4C635A");
    private static readonly SolidColorBrush Accent = Paint("#17674F");
    private static readonly SolidColorBrush Tint = Paint("#DFEFE4");
    private static readonly SolidColorBrush Line = Paint("#D6E0D8");
    private static readonly SolidColorBrush Surface = Paint("#FFFEFA");
    private static readonly SolidColorBrush BackgroundPaint = Paint("#F5F7F0");
    private static readonly SolidColorBrush Rail = Paint("#EBF0E8");
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    private readonly JournalStore rootStore;
    private JournalStore store;
    private Journal personal = new();
    private readonly Journal sample = ReferenceMaterial.Example();
    private readonly StackPanel content = new();
    private readonly StackPanel navigation = new();
    private readonly ScrollViewer scroller;
    private readonly Button modeButton;
    private readonly TextBlock modeLabel;
    private readonly Grid workspaceShell;
    private readonly DockPanel frame;
    private Border? aiSidebar;
    private readonly DockPanel sidebar;
    private readonly WrapPanel areaNavigation = new();
    private HealthArea? activeArea;
    private HealthArea Area => activeArea ?? HealthArea.Crohn;
    private string section = "Vista general";
    private bool demo;
    private Journal Current => demo ? sample : personal;

    internal MainWindow(JournalStore store)
    {
        rootStore = store;
        this.store = store;
        Title = "Mi cuaderno de salud";
        Width = 1320;
        Height = 790;
        MinWidth = 810;
        MinHeight = 610;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = BackgroundPaint;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("es-ES");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        LoadPreferences();
        frame = new DockPanel { Background = BackgroundPaint };
        Content = frame;
        var top = HeaderBar();
        DockPanel.SetDock(top, Dock.Top);
        frame.Children.Add(top);
        SizeChanged += (_, e) =>
        {
            if (aiSidebar is not null) aiSidebar.Width = e.NewSize.Width < 1020 ? 280 : 338;
        };
        workspaceShell = new Grid { Background = BackgroundPaint };
        workspaceShell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SidebarWidth) });
        workspaceShell.ColumnDefinitions.Add(new ColumnDefinition());
        frame.Children.Add(workspaceShell);

        sidebar = new DockPanel { Background = Rail, Margin = new Thickness(0), LastChildFill = true };
        workspaceShell.Children.Add(sidebar);
        var foot = new StackPanel { Margin = new Thickness(16, 8, 16, 18) };
        modeLabel = Text("Cuaderno personal", 12, Muted);
        modeButton = Action("Ver datos de ejemplo", () =>
        {
            demo = !demo;
            Navigate(section);
        });
        Add(foot, modeLabel, 7);
        Add(foot, modeButton);
        DockPanel.SetDock(foot, Dock.Bottom);
        sidebar.Children.Add(foot);
        var navScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = navigation };
        navigation.Margin = new Thickness(16, 24, 16, 10);
        sidebar.Children.Add(navScroll);

        scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        content.Margin = new Thickness(30, 27, 30, 24);
        Grid.SetColumn(scroller, 1);
        workspaceShell.Children.Add(scroller);
        ShowHome();
        ApplyLargeText();
        Loaded += async (_, _) => await RunAutoBackup();
    }

    internal void ShowDemoForVerification(string destination)
    {
        if (activeArea?.Key != HealthArea.Crohn.Key) OpenArea(HealthArea.Crohn);
        demo = true;
        Navigate(destination);
    }

    private void Navigate(string destination)
    {
        section = destination;
        navigation.Children.Clear();
        Add(navigation, Text(Area.Name, 23, Ink, true), 2);
        Add(navigation, Text(Area.Label, 12, Muted), 27);
        foreach (var name in new[] { "Vista general", "Mis informes", "Comparar", "Diario", "Medicación", "Línea de tiempo", "Avances", "I+D", "Mi consulta", "Copias de seguridad" })
        {
            var button = Action(name, () => Navigate(name), name == destination, Icons[name]);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            Add(navigation, button, 6);
        }
        modeLabel.Text = demo ? "Demostración · datos ficticios" : syncStatus ?? "Cuaderno privado · local";
        modeButton.Content = demo ? "Volver a mis datos" : "Ver datos de ejemplo";
        modeButton.Visibility = Area.Key == HealthArea.Crohn.Key ? Visibility.Visible : Visibility.Collapsed;
        content.Children.Clear();
        scroller.ScrollToTop();
        switch (destination)
        {
            case "Mis informes": ShowReports(); break;
            case "Comparar": ShowComparison(); break;
            case "Línea de tiempo": ShowTimeline(); break;
            case "Diario": ShowDiary(); break;
            case "Medicación": ShowMedication(); break;
            case "Avances": ShowAdvances(); break;
            case "I+D": ShowResearch(); break;
            case "Mi consulta": ShowConsultation(); break;
            case "Copias de seguridad": ShowBackups(); break;
            default: ShowOverview(); break;
        }
    }

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Vista general"] = "\uE80F", ["Mis informes"] = "\uE8A5", ["Comparar"] = "\uE9D9",
        ["Avances"] = "\uE734", ["I+D"] = "\uE721", ["Mi consulta"] = "\uE70B",
        ["Línea de tiempo"] = "\uE823", ["Copias de seguridad"] = "\uE74E",
        ["Diario"] = "\uE70F", ["Medicación"] = "\uEB51"
    };

    private void ShowOverview()
    {
        var title = Area.Key == HealthArea.Crohn.Key ? "Tu historial de Crohn" : $"Tu cuaderno de {Area.Name}";
        Heading(title, "Reúne tus informes, revisa lo que ha cambiado y prepara tu próxima consulta.");
        var entries = Current.Reports.Select(r => (r.Date, r.Title, Kind: $"{r.Kind} · {r.Stage}", Open: (Action)(() => ShowReport(r))))
            .Concat(Current.Readings.Where(r => r.ReportId is null)
                .Select(r => (r.Date, Title: r.Marker, Kind: "Resultado", Open: (Action)(() => EditReading(r)))))
            .OrderByDescending(e => e.Date).Take(6).ToArray();
        var shortcuts = new WrapPanel();
        if (!demo)
            Add(shortcuts, Action("Digitalizar fotos", () => ShowPhotoTray(), true, "\uE898"), 8);
        Add(shortcuts, Action("Comparar resultados", () => Navigate("Comparar"), demo), 8);
        Add(content, shortcuts, 25);
        Add(content, Text("Actividad reciente", 19, Ink, true), 12);
        if (entries.Length == 0)
        {
            Add(content, Card(Text("Importa un informe o añade un resultado en Mis informes para empezar tu historial.", 15, Muted)), 15);
            return;
        }
        foreach (var entry in entries)
            Add(content, Entry(entry.Title, $"{Format(entry.Date)} · {entry.Kind}", entry.Open), 8);
    }

    private void ShowReports()
    {
        Heading("Mis informes", "Archiva pruebas y registra los resultados que quieres seguir.");
        if (!demo)
        {
            var actions = new WrapPanel();
            Add(actions, Action("Digitalizar fotos", () => ShowPhotoTray(), true, "\uE898"), 8);
            Add(actions, Action("Importar archivo", () => ImportReport()), 8);
            Add(actions, Action("Añadir resultado", () => EditReading(null)), 8);
            Add(actions, Action("Pegar tabla", () => PasteTable(null)), 8);
            Add(actions, Action("Prueba pendiente", () => EditReport(null, newPending: true)), 8);
            Add(content, actions, 19);
        }
        var search = Input("", "Buscar informes o resultados");
        var status = Choice(new[] { "Todos", PendingResult, PendingReview, "Revisado" }, "Estado");
        var filters = Columns();
        Place(filters, Field("Buscar por título, tipo o marcador", search), 0);
        Place(filters, Field("Estado del informe", status), 2);
        Add(content, filters, 12);
        var results = new StackPanel();
        Add(content, results);
        void Populate()
        {
            results.Children.Clear();
            var query = search.Text.Trim();
            var reports = Current.Reports.Where(r => (status.SelectedIndex == 0 || r.Stage == status.SelectedItem as string)
                && Matches($"{r.Title} {r.Kind} {r.Notes}", query)).OrderByDescending(r => r.Date);
            foreach (var report in reports)
                Add(results, Entry(report.Title, ReportSubtitle(report), () => ShowReport(report)), 8);
            if (status.SelectedIndex == 0)
                foreach (var item in Current.Readings.Where(r => r.ReportId is null && Matches(r.Marker, query)).OrderByDescending(r => r.Date))
                    Add(results, Entry(item.Marker, $"{Format(item.Date)} · {ValueLabel(item)} {item.Unit}", () => EditReading(item)), 8);
            if (results.Children.Count == 0)
                Add(results, Card(Text(query.Length == 0 ? "Aún no hay informes ni resultados." : "No hay coincidencias.", 14, Muted)));
        }
        search.TextChanged += (_, _) => Populate();
        status.SelectionChanged += (_, _) => Populate();
        status.SelectedIndex = 0;
    }

    private void ShowComparison()
    {
        Heading("Comparar en el tiempo", "Revisa mediciones del mismo marcador y abre dos informes uno junto al otro.");
        var picker = new WrapPanel();
        var panel = new StackPanel();
        var trends = Action("Analíticas", () => { }, true);
        var dates = Action("Dos fechas", () => { });
        var reports = Action("Pruebas e informes", () => { });
        trends.Click += (_, _) => Draw(0);
        dates.Click += (_, _) => Draw(1);
        reports.Click += (_, _) => Draw(2);
        Add(picker, trends, 8);
        Add(picker, dates, 8);
        Add(picker, reports);
        Add(content, picker, 17);
        Add(content, panel);
        void Draw(int index)
        {
            var buttons = new[] { trends, dates, reports };
            for (var i = 0; i < buttons.Length; i++)
            {
                buttons[i].Background = index == i ? Accent : Surface;
                buttons[i].Foreground = index == i ? Brushes.White : Ink;
                buttons[i].BorderBrush = index == i ? Accent : Line;
            }
            panel.Children.Clear();
            if (index == 2) ShowReportPairs(panel);
            else if (index == 1) ShowDateComparison(panel);
            else ShowTrends(panel);
        }
        Draw(0);
    }

    private void ShowTrends(StackPanel panel)
    {
        var groups = Current.Readings.GroupBy(r => (Marker: r.Marker.ToUpper(Spanish), r.Unit, Method: r.Method?.Trim().ToUpper(Spanish) ?? ""))
            .Select(g => g.OrderBy(r => r.Date).ToArray()).OrderBy(g => g[0].Marker, StringComparer.Create(Spanish, true)).ToArray();
        if (groups.Length == 0)
        {
            Add(panel, Card(Text("Añade resultados en Mis informes. La gráfica se agrupa por marcador y unidad.", 15, Muted)));
            return;
        }
        var choose = Choice(groups.Select(g => $"{g[0].Marker} · {g[0].Unit} · {MethodLabel(g[0])}"), "Marcador, unidad y método");
        Add(panel, Field("Marcador, unidad y método", choose), 12);
        var details = new StackPanel();
        Add(panel, details);
        void Draw()
        {
            if (choose.SelectedIndex < 0) return;
            var readings = groups[choose.SelectedIndex];
            details.Children.Clear();
            var graph = new StackPanel();
            Add(graph, Text(readings[0].Marker, 19, Ink, true), 2);
            var knownMethod = !string.IsNullOrWhiteSpace(readings[0].Method);
            Add(graph, Text($"{readings.Length} mediciones · {readings[0].Unit} · {MethodLabel(readings[0])}", 13, Muted), 8);
            var exact = readings.Where(r => string.IsNullOrEmpty(r.Qualifier)).ToArray();
            if (exact.Length > 0) Add(graph, new TrendPlot(exact, knownMethod && exact.Length == readings.Length), 4);
            if (!knownMethod && exact.Length > 1)
                Add(graph, Text("Los puntos se muestran por separado hasta que se documente el método.", 13, Muted), 4);
            if (exact.Length != readings.Length)
                Add(graph, Text("Los resultados con un límite, como <5, aparecen en la lista. La gráfica muestra solo valores exactos.", 13, Muted), 4);
            Add(details, Card(graph), 15);
            Add(details, Text("Resultados registrados", 17, Ink, true), 8);
            foreach (var reading in readings.Reverse())
            {
                var origin = Current.Reports.Find(r => r.Id == reading.ReportId);
                var label = $"{Format(reading.Date)} · {ValueLabel(reading)} {reading.Unit}";
                var context = string.Join(" · ", new[] { reading.Range, origin?.Title,
                    reading.Page is int p ? $"página {p}" : "" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                Add(details, Entry(label, context, () => { if (origin is null) EditReading(reading); else ShowReport(origin); }), 7);
            }
        }
        choose.SelectionChanged += (_, _) => Draw();
        choose.SelectedIndex = 0;
    }

    private void ShowReportPairs(StackPanel panel)
    {
        var reports = Current.Reports.Where(r => r.Stage != PendingResult).OrderBy(r => r.Date).ToArray();
        if (reports.Length < 2)
        {
            Add(panel, Card(Text("Importa al menos dos informes para compararlos lado a lado.", 15, Muted)));
            return;
        }
        var labels = reports.Select(r => $"{Format(r.Date)} · {r.Title}").ToArray();
        var left = Choice(labels, "Primer informe");
        var right = Choice(labels, "Segundo informe");
        var columns = Columns();
        var first = new StackPanel();
        var second = new StackPanel();
        Place(columns, first, 0);
        Place(columns, second, 2);
        Add(first, Field("Primer informe", left), 10);
        Add(second, Field("Segundo informe", right), 10);
        var firstReport = new StackPanel();
        var secondReport = new StackPanel();
        Add(first, firstReport);
        Add(second, secondReport);
        Add(panel, columns);
        void Select(StackPanel box, ComboBox selection)
        {
            box.Children.Clear();
            if (selection.SelectedIndex < 0) return;
            var report = reports[selection.SelectedIndex];
            var card = new StackPanel();
            Add(card, Text(report.Title, 18, Ink, true), 6);
            Add(card, Text($"{Format(report.Date)} · {report.Kind}", 13, Muted), 8);
            if (!string.IsNullOrWhiteSpace(report.Notes)) Add(card, Text(report.Notes, 14), 8);
            foreach (var reading in Current.Readings.Where(r => r.ReportId == report.Id))
                Add(card, Text($"{reading.Marker} · {ValueLabel(reading)} {reading.Unit}", 14), 5);
            if (report.HasDocument) Add(card, DocumentView(report), 10);
            Add(card, Action("Abrir ficha", () => ShowReport(report)));
            Add(box, Card(card));
        }
        left.SelectionChanged += (_, _) => Select(firstReport, left);
        right.SelectionChanged += (_, _) => Select(secondReport, right);
        left.SelectedIndex = reports.Length - 2;
        right.SelectedIndex = reports.Length - 1;
    }

    private void Heading(string title, string subtitle)
    {
        var header = Text(title, 34, Ink);
        header.FontFamily = new FontFamily("Georgia");
        Add(content, header, 6);
        Add(content, Text(subtitle, 15, Muted), 22);
    }

    private static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static string Format(DateOnly date) => date.ToString("d MMM yyyy", Spanish);
    private static string Number(decimal value) => value.ToString("0.############################", Spanish);
    private static string ValueLabel(Reading reading) => reading.ReportedValue ?? $"{reading.Qualifier}{Number(reading.Value)}";
    private static string MethodLabel(Reading reading) => string.IsNullOrWhiteSpace(reading.Method) ? "Método sin registrar" : reading.Method;
    private const string PendingResult = "Esperando resultado";
    private const string PendingReview = "Pendiente de revisar";
    private static string ReportSubtitle(Report report) => $"{Format(report.Date)} · {report.Kind} · {report.Stage}" +
        (report.Stage == PendingResult && report.ExpectedDate is DateOnly due ? $" · previsto {Format(due)}" : "");
    private static bool Matches(string value, string query) =>
        Spanish.CompareInfo.IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static TextBlock Text(string value, double size = 14, Brush? foreground = null, bool strong = false)
        => new() { Text = value, FontSize = size, Foreground = foreground ?? Ink, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    private static Button Action(string label, Action invoke, bool primary = false, string? icon = null)
    {
        var design = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        design.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BorderBrushProperty, Accent));
        design.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45));
        design.Triggers.Add(disabled);
        var button = new Button
        {
            Content = label, Background = primary ? Accent : Surface,
            Foreground = primary ? Brushes.White : Ink,
            BorderBrush = primary ? Accent : Line, MinHeight = 38,
            HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12, 7, 12, 7), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand, Template = design
        };
        if (icon is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe MDL2 Assets"), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            button.Content = row;
        }
        button.Click += (_, _) => invoke();
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static Border Card(UIElement child) => new()
    {
        Child = child, Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
        Padding = new Thickness(16), CornerRadius = new CornerRadius(12)
    };

    private static Border Entry(string title, string description, Action open)
    {
        var row = new DockPanel { LastChildFill = true };
        var button = Action("Abrir", open);
        AutomationProperties.SetName(button, $"Abrir {title}");
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        Add(labels, Text(title, 15, Ink, true), 3);
        if (description.Length > 0) Add(labels, Text(description, 13, Muted));
        row.Children.Add(labels);
        return Card(row);
    }

    private static void Add(Panel panel, FrameworkElement item, double spacing = 0)
    {
        var margin = item.Margin;
        item.Margin = panel is WrapPanel
            ? new Thickness(margin.Left, margin.Top, margin.Right + spacing, margin.Bottom)
            : new Thickness(margin.Left, margin.Top, margin.Right, margin.Bottom + spacing);
        panel.Children.Add(item);
    }

    private static Grid Columns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    private static void Place(Grid grid, UIElement item, int column)
    {
        Grid.SetColumn(item, column);
        grid.Children.Add(item);
    }

    private static TextBox Input(string value, string name, bool multiline = false)
    {
        var box = new TextBox
        {
            Text = value, Padding = new Thickness(8), MinHeight = 36, BorderBrush = Line,
            Background = Surface, Foreground = Ink, AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        if (multiline) box.MinHeight = 74;
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static ComboBox Choice(IEnumerable<string> choices, string name)
    {
        var box = new ComboBox { ItemsSource = choices, MinHeight = 35, Padding = new Thickness(7), Foreground = Ink };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static StackPanel Field(string label, FrameworkElement input)
    {
        var panel = new StackPanel();
        Add(panel, Text(label, 13, Ink, true), 4);
        Add(panel, input);
        return panel;
    }

    private bool Commit(Action update)
    {
        if (demo) return false;
        var previous = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(personal);
        try
        {
            update();
            store.Save(personal);
            QueueSync(update);
            return true;
        }
        catch (Exception ex)
        {
            personal = System.Text.Json.JsonSerializer.Deserialize<Journal>(previous)!;
            Error($"No se pudo guardar. {ex.Message}");
            return false;
        }
    }

    private void Error(string message) => MessageBox.Show(this, message, "EII-Chron", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OpenSource(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            Error("El enlace debe empezar por https://.");
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Error($"No se pudo abrir la fuente. {ex.Message}"); }
    }
}
