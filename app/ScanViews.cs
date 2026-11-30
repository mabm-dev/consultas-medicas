using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Chron;

internal sealed record PhotoDraft(string Path, int Rotation)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

internal sealed partial class MainWindow
{
    private const int MaxPhotos = 24;

    private void ShowPhotoTray(Report? pending = null)
    {
        var photos = new ObservableCollection<PhotoDraft>();
        var tray = new Window
        {
            Title = "Digitalizar fotos", Owner = this, Width = 900, Height = 620,
            MinWidth = 670, MinHeight = 490, Background = BackgroundPaint,
            FontFamily = FontFamily, FontSize = FontSize, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var root = new DockPanel { Margin = new Thickness(23) };
        tray.Content = root;
        var heading = new StackPanel();
        Add(heading, Text("Digitalizar fotos", 26, Ink, true), 5);
        Add(heading, Text("Arrastra fotos, ordénalas y ajusta la orientación. Se guardarán juntas en un informe.", 14, Muted), 13);
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);

        var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var status = Text("Admite JPG y PNG.", 13, Muted);
        Add(footer, status, 7);
        var closeRow = new WrapPanel();
        var save = Action("Continuar con el informe", () => tray.DialogResult = true, true);
        save.IsEnabled = false;
        Add(closeRow, save, 8);
        Add(closeRow, Action("Cancelar", () => tray.DialogResult = false));
        Add(footer, closeRow);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var columns = Columns();
        columns.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        columns.ColumnDefinitions[2].Width = new GridLength(1.5, GridUnitType.Star);
        root.Children.Add(columns);
        var sidebar = new DockPanel();
        Place(columns, sidebar, 0);
        var controls = new WrapPanel();
        DockPanel.SetDock(controls, Dock.Top);
        sidebar.Children.Add(controls);
        var list = new ListBox { ItemsSource = photos, DisplayMemberPath = nameof(PhotoDraft.Name), BorderBrush = Line, Background = Surface };
        sidebar.Children.Add(list);
        var pic = new Image { Stretch = Stretch.Uniform };
        var preview = Card(pic);
        Place(columns, preview, 2);

        void Receive(IEnumerable<string> paths)
        {
            var rejected = 0;
            foreach (var path in paths)
            {
                if (photos.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    var info = new FileInfo(path);
                    if (photos.Count >= MaxPhotos || !IsPhoto(path) || !info.Exists || info.Length is 0 or > JournalStore.MaxDocumentBytes)
                    {
                        rejected++;
                        continue;
                    }
                    using var stream = File.OpenRead(path);
                    LoadImage(stream);
                    photos.Add(new PhotoDraft(path, 0));
                }
                catch (Exception) { rejected++; }
            }
            if (list.SelectedIndex < 0 && photos.Count > 0) list.SelectedIndex = 0;
            Count();
            if (rejected > 0) status.Text += $" · {rejected} archivo(s) sin añadir. Límite de {MaxPhotos} fotos y 35 MB por foto.";
        }

        void Count()
        {
            status.Text = $"{photos.Count} de {MaxPhotos} páginas";
            save.IsEnabled = photos.Count > 0;
        }

        void Move(int offset)
        {
            var index = list.SelectedIndex;
            var target = index + offset;
            if (index < 0 || target < 0 || target >= photos.Count) return;
            photos.Move(index, target);
            list.SelectedIndex = target;
        }

        void Rotate()
        {
            var index = list.SelectedIndex;
            if (index < 0) return;
            photos[index] = photos[index] with { Rotation = (photos[index].Rotation + 1) % 4 };
            list.SelectedIndex = index;
        }

        Add(controls, Action("Añadir fotos", () =>
        {
            var picker = new OpenFileDialog { Filter = "Fotos (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png", Multiselect = true, CheckFileExists = true };
            if (picker.ShowDialog(tray) == true) Receive(picker.FileNames);
        }), 6);
        Add(controls, Action("Subir", () => Move(-1)), 6);
        Add(controls, Action("Bajar", () => Move(1)), 6);
        Add(controls, Action("Girar 90°", Rotate), 6);
        Add(controls, Action("Quitar", () =>
        {
            var index = list.SelectedIndex;
            if (index < 0) return;
            photos.RemoveAt(index);
            if (photos.Count > 0) list.SelectedIndex = Math.Min(index, photos.Count - 1);
            Count();
        }), 6);

        list.SelectionChanged += (_, _) =>
        {
            pic.Source = null;
            if (list.SelectedItem is not PhotoDraft selected) return;
            try
            {
                using var image = File.OpenRead(selected.Path);
                pic.Source = PhotoOcr.Rotate(LoadImage(image), selected.Rotation);
            }
            catch (Exception ex) { status.Text = $"No se pudo mostrar la foto. {ex.Message}"; }
        };
        tray.AllowDrop = true;
        tray.PreviewDragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        tray.PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Receive(paths);
            e.Handled = true;
        };
        if (tray.ShowDialog() == true) EditReport(pending, photos: photos.ToArray());
    }

    private static bool IsPhoto(string file) => Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";

    private BitmapSource StoredPhoto(ScanPage page, int width = 1560)
    {
        using var stream = new MemoryStream(store.GetDocument(page.Id));
        return PhotoOcr.Rotate(LoadImage(stream, width), page.Rotation);
    }

    private FrameworkElement PhotoDocument(ScanPage[] pages)
    {
        var panel = new StackPanel();
        var image = new Image { Stretch = Stretch.Uniform, MaxHeight = 600 };
        var label = Text($"{pages.Length} páginas fotografiadas", 13, Muted);
        var selector = Choice(pages.Select((_, i) => $"Página {i + 1}").ToArray(), "Página de fotos");
        var load = Action("Ver original", () => selector.SelectedIndex = 0);
        Add(panel, load, 5);
        Add(panel, selector, 6);
        selector.Visibility = Visibility.Collapsed;
        Add(panel, label, 6);
        Add(panel, image);
        selector.SelectionChanged += (_, _) =>
        {
            var index = selector.SelectedIndex;
            if (index < 0) return;
            load.Visibility = Visibility.Collapsed;
            selector.Visibility = Visibility.Visible;
            try
            {
                image.Source = StoredPhoto(pages[index]);
                label.Text = $"Página {index + 1} de {pages.Length}";
            }
            catch (Exception ex)
            {
                image.Source = null;
                label.Text = $"No se pudo mostrar la página. {ex.Message}";
            }
        };
        return panel;
    }
}
