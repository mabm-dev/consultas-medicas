using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Chron;

internal sealed partial class MainWindow
{
    private AppPreferences preferences = new();
    private bool preferencesReadable = true;
    private bool autoBackupRunning;
    private Button? largeTextButton;
    internal const double LargeScale = 1.2;
    private const double SidebarWidth = 212;

    private void LoadPreferences()
    {
        try { preferences = rootStore.LoadPreferences(); }
        catch (Exception) { preferencesReadable = false; }
    }

    /// <summary>Guarda los ajustes. Si el fichero no se pudo leer, no se pisa con valores por defecto.</summary>
    private bool SavePreferences(AppPreferences updated)
    {
        preferences = updated;
        if (!preferencesReadable) return false;
        try
        {
            rootStore.SavePreferences(updated);
            return true;
        }
        catch (Exception) { return false; }
    }

    private Button LargeTextToggle()
    {
        largeTextButton = Action("Letra grande", () =>
        {
            SavePreferences(preferences with { LargeText = !preferences.LargeText });
            ApplyLargeText();
        }, false, "");
        largeTextButton.ToolTip = "Agranda o reduce todo el texto de la aplicación";
        return largeTextButton;
    }

    private void ApplyLargeText()
    {
        var scale = preferences.LargeText ? LargeScale : 1;
        frame.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        MinWidth = 810 * scale;
        MinHeight = 610 * scale;
        // Con letra grande el panel de la IA necesita sitio: se aprovecha toda la pantalla.
        if (preferences.LargeText && WindowState == WindowState.Normal) WindowState = WindowState.Maximized;
        if (largeTextButton is null) return;
        largeTextButton.Background = preferences.LargeText ? Accent : Surface;
        largeTextButton.Foreground = preferences.LargeText ? Brushes.White : Ink;
        largeTextButton.BorderBrush = preferences.LargeText ? Accent : Line;
    }

    /// <summary>Un botón de micrófono que pone el cursor en el cuadro y abre el dictado de Windows.</summary>
    private Button DictateButton(TextBox box)
    {
        var button = Action("Dictar", () =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
            // Tras dar el foco: el dictado escribe donde está el cursor.
            Dispatcher.BeginInvoke(Dictation.Start, DispatcherPriority.Input);
        }, false, "");
        button.ToolTip = "Habla y Windows lo escribe. La primera vez puede pedir activar el reconocimiento de voz en línea.";
        return button;
    }

    private List<HealthArea> AllAreas()
    {
        List<HealthArea> custom;
        try { custom = customAreas ?? rootStore.LoadCustomAreas(); }
        catch (Exception) { custom = []; }
        return [.. HealthArea.All, .. custom];
    }

    /// <summary>La copia semanal, en segundo plano al abrir la app. Un fallo (USB sin conectar) solo se anota.</summary>
    private async Task RunAutoBackup(bool force = false)
    {
        if (autoBackupRunning || preferences.BackupFolder is not { } folder) return;
        var now = DateTime.Now;
        if (!force && !AutoBackup.Due(preferences, now)) return;
        autoBackupRunning = true;
        var areas = AllAreas();
        try
        {
            await Task.Run(() => AutoBackup.Run(rootStore, areas, folder, now));
            SavePreferences(preferences with { LastAutoBackup = now, LastAutoBackupError = null });
        }
        catch (Exception ex)
        {
            SavePreferences(preferences with { LastAutoBackupError = ex is DirectoryNotFoundException ? ex.Message : $"No se pudo hacer la copia. {ex.Message}" });
        }
        finally { autoBackupRunning = false; }
    }

    private Border AutoBackupCard()
    {
        var card = new StackPanel();
        Add(card, Text("Copia automática", 19, Ink, true), 6);
        Add(card, Text($"Una vez por semana, al abrir la aplicación, guarda una copia de todos los cuadernos en la carpeta que elijas, " +
            $"por ejemplo un USB o OneDrive. Conserva las {AutoBackup.Keep} últimas de cada cuaderno. Las conversaciones con la IA no se copian.", 14, Muted), 10);
        var state = Text("", 14, Ink, true);
        var note = Text("", 13, Muted);
        Add(card, state, 4);
        Add(card, note, 10);
        var row = new WrapPanel();
        Add(card, row);

        void Refresh()
        {
            row.Children.Clear();
            if (preferences.BackupFolder is not { } folder)
            {
                state.Text = "Desactivada.";
                note.Text = "";
                Add(row, Action("Elegir carpeta", Choose, true, ""), 8);
                return;
            }
            state.Text = $"Carpeta: {folder}";
            note.Text = autoBackupRunning ? "Haciendo la copia…"
                : preferences.LastAutoBackupError is { } error ? error
                : preferences.LastAutoBackup is DateTime last
                    ? $"Última copia: {last:d 'de' MMMM 'de' yyyy, HH:mm}. La próxima, a partir del {last.Add(AutoBackup.Every):d 'de' MMMM}."
                    : "Todavía no se ha hecho ninguna copia.";
            Add(row, Action("Hacer copia ahora", async () =>
            {
                note.Text = "Haciendo la copia…";
                IsEnabled = false;
                try { await RunAutoBackup(force: true); }
                finally { IsEnabled = true; }
                Refresh();
            }, true), 8);
            Add(row, Action("Cambiar carpeta", Choose), 8);
            Add(row, Action("Desactivar", () =>
            {
                SavePreferences(preferences with { BackupFolder = null, LastAutoBackupError = null });
                Refresh();
            }), 8);
        }

        void Choose()
        {
            var picker = new OpenFolderDialog { Title = "Carpeta para las copias automáticas" };
            if (preferences.BackupFolder is { } current && Directory.Exists(current)) picker.InitialDirectory = current;
            if (picker.ShowDialog(this) != true) return;
            if (!SavePreferences(preferences with { BackupFolder = picker.FolderName, LastAutoBackup = null, LastAutoBackupError = null }))
            {
                Error("No se pudo guardar la carpeta elegida en este equipo.");
                return;
            }
            Refresh();
            _ = RunFirst();
            async Task RunFirst()
            {
                note.Text = "Haciendo la primera copia…";
                await RunAutoBackup(force: true);
                Refresh();
            }
        }

        Refresh();
        if (!preferencesReadable) Add(card, Text("Los ajustes de este equipo no se pudieron leer; los cambios no se guardarán.", 13, Accent), 0);
        return Card(card);
    }
}
