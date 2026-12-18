using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Chron;

internal sealed partial class MainWindow
{
    private List<HealthArea>? customAreas;
    private string? customAreaError;

    private Border HeaderBar()
    {
        var bar = new DockPanel { Margin = new Thickness(24, 12, 24, 12), LastChildFill = true };
        var name = Text("Mi cuaderno de salud", 18, Ink, true);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(0, 0, 19, 0);
        DockPanel.SetDock(name, Dock.Left);
        bar.Children.Add(name);
        var large = LargeTextToggle();
        large.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(large, Dock.Right);
        bar.Children.Add(large);
        areaNavigation.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(areaNavigation);
        return new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    private void RefreshAreaNavigation()
    {
        areaNavigation.Children.Clear();
        Add(areaNavigation, Action("Inicio", ShowHome, activeArea is null, "\uE80F"), 8);
        foreach (var area in HealthArea.All)
            Add(areaNavigation, Action(area.Name, () => OpenArea(area), activeArea?.Key == area.Key), 8);
        if (activeArea is { } current && !HealthArea.All.Any(area => area.Key == current.Key))
        {
            var label = Text(current.Name, 13, Accent, true);
            label.MaxWidth = 175;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            label.VerticalAlignment = VerticalAlignment.Center;
            Add(areaNavigation, label, 8);
        }
    }

    private void ShowHome()
    {
        RenderHome();
        _ = SyncLibrary();
    }

    private void RenderHome()
    {
        activeArea = null;
        demo = false;
        sync = null;
        syncStatus = null;
        selectedAdvanceTopic = null;
        if (aiSidebar is not null) frame.Children.Remove(aiSidebar);
        RefreshAreaNavigation();
        sidebar.Visibility = Visibility.Collapsed;
        workspaceShell.ColumnDefinitions[0].Width = new GridLength(0);
        content.MaxWidth = 1040;
        content.Children.Clear();
        scroller.ScrollToTop();

        Heading("Tus cuadernos", "Elige un área para consultar informes, ver tu evolución o preparar una visita.");
        if (customAreas is null)
        {
            try { customAreas = rootStore.LoadCustomAreas(); customAreaError = null; }
            catch (Exception) { customAreaError = "No se pudo abrir tu lista de enfermedades en este equipo."; }
        }
        var create = Action("Añadir enfermedad", CreateHealthArea, true, "\uE710");
        create.IsEnabled = customAreas is not null;
        Add(content, create, 16);
        if (customAreaError is not null) Add(content, Text(customAreaError, 14, Muted), 12);
        var cards = new UniformGrid { Columns = 3 };
        cards.SizeChanged += (_, e) =>
        {
            var columns = e.NewSize.Width < 550 ? 1 : 3;
            if (cards.Columns != columns) cards.Columns = columns;
        };
        foreach (var area in HealthArea.All.Concat(customAreas ?? []))
        {
            var pane = AreaCard(area);
            pane.Margin = new Thickness(0, 0, 9, 9);
            cards.Children.Add(pane);
        }
        Add(content, cards);
    }

    private void CreateHealthArea()
    {
        if (customAreas is null) return;
        var fields = new StackPanel();
        var name = Input("", "Nombre de la enfermedad");
        name.MaxLength = 80;
        Add(fields, Field("Nombre de la enfermedad", name), 10);
        HealthArea? created = null;
        if (!EditDialog("Añadir enfermedad", fields, () =>
        {
            var value = HealthArea.NormalizeName(name.Text);
            if (!HealthArea.ValidName(value)) return "Escribe un nombre válido de hasta 60 caracteres.";
            if (HealthArea.All.Concat(customAreas).Any(area => string.Equals(area.Name, value, StringComparison.OrdinalIgnoreCase)))
                return "Ya tienes un cuaderno con ese nombre.";
            created = HealthArea.Custom(value);
            var updated = customAreas.Append(created).ToList();
            try { rootStore.SaveCustomAreas(updated); }
            catch (Exception) { return "No se pudo guardar la enfermedad en este equipo."; }
            customAreas = updated;
            return null;
        }, saveLabel: "Crear cuaderno")) return;
        // Cada enfermedad nueva tiene su propio contexto para la IA, redactado en segundo plano.
        if (created is not null) GenerateBriefInBackground(created);
        ShowHome();
    }

    private Border AreaCard(HealthArea area)
    {
        var color = Paint(area.Color);
        var tile = new DockPanel { LastChildFill = true, MinHeight = 213 };
        var button = Action($"Abrir {area.Name}", () => OpenArea(area), false, "\uE72A");
        DockPanel.SetDock(button, Dock.Bottom);
        tile.Children.Add(button);
        var details = new StackPanel { Margin = new Thickness(0, 2, 0, 14) };
        var glyph = new TextBlock { Text = area.Icon, Foreground = color, FontSize = 22, FontFamily = new FontFamily("Segoe MDL2 Assets") };
        Add(details, glyph, 14);
        Add(details, Text(area.Name, 24, Ink, true), 6);
        Add(details, Text(area.Description, 14, Muted), 9);
        tile.Children.Add(details);
        var card = Card(tile);
        card.Padding = new Thickness(19);
        AutomationProperties.SetName(card, area.Name);
        return card;
    }

    private void OpenArea(HealthArea area)
    {
        if (activeArea?.Key != area.Key)
        {
            var next = rootStore.ForArea(area);
            Journal book;
            try { book = next.Load(); }
            catch (Exception ex)
            {
                Error($"No se pudo abrir el cuaderno de {area.Name}. {ex.Message}");
                return;
            }
            store = next;
            personal = book;
            activeArea = area;
            if (aiSidebar is null)
            {
                aiSidebar = CreateAiAside();
                aiSidebar.Width = ActualWidth > 0 && ActualWidth < 1020 ? 280 : 338;
                DockPanel.SetDock(aiSidebar, Dock.Right);
            }
            else SetAiArea(area);
            if (!frame.Children.Contains(aiSidebar)) frame.Children.Insert(frame.Children.IndexOf(workspaceShell), aiSidebar);
            demo = false;
            selectedAdvanceTopic = null;
            RefreshAreaNavigation();
            sidebar.Visibility = Visibility.Visible;
            workspaceShell.ColumnDefinitions[0].Width = new GridLength(SidebarWidth);
            content.MaxWidth = double.PositiveInfinity;
            Navigate("Vista general");
            _ = StartSync(area);
            _ = SyncChats(chat);
            return;
        }
        Navigate("Vista general");
    }
}
