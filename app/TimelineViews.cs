using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Chron;

internal sealed partial class MainWindow
{
    private static readonly string[] TimelineKinds = ["Cita", "Síntomas", "Tratamiento", "Nota"];

    private void ShowTimeline()
    {
        Heading("Línea de tiempo", "Revisa qué ocurrió entre dos controles, con las pruebas y tus anotaciones por fecha.");
        if (!demo) Add(content, Action("Añadir anotación", () => EditTimeline(null), true, "\uE710"), 13);
        var search = Choice(new[] { "Todo", "Informe", "Resultado" }.Concat(TimelineKinds), "Tipo de evento");
        Add(content, Field("Tipo de evento", search), 14);
        var body = new StackPanel();
        Add(content, body);
        void Populate()
        {
            body.Children.Clear();
            var types = search.SelectedItem as string;
            var events = Current.Reports.Select(r => (r.Date, Type: "Informe", r.Title, Detail: ReportSubtitle(r), Open: (Action)(() => ShowReport(r))))
                .Concat(Current.Readings.Select(r =>
                {
                    var report = Current.Reports.Find(item => item.Id == r.ReportId);
                    return (r.Date, Type: "Resultado", Title: r.Marker, Detail: $"{ValueLabel(r)} {r.Unit}",
                        Open: (Action)(() => { if (report is null) EditReading(r); else ShowReport(report); }));
                }))
                .Concat(Current.Timeline.Select(e => (e.Date, Type: e.Kind, e.Title, Detail: e.Notes, Open: (Action)(() => EditTimeline(e)))))
                .Where(e => types == "Todo" || e.Type == types).OrderByDescending(e => e.Date).ToArray();
            if (events.Length == 0)
            {
                Add(body, Card(Text("Todavía no hay entradas de este tipo.", 14, Muted)));
                return;
            }
            foreach (var day in events.GroupBy(e => e.Date))
            {
                Add(body, Text(Format(day.Key), 16, Accent, true), 7);
                foreach (var item in day)
                    Add(body, Entry(item.Title, item.Detail.Length > 0 ? $"{item.Type} · {item.Detail}" : item.Type, item.Open), 7);
                Add(body, new Border { Height = 8 });
            }
        }
        search.SelectionChanged += (_, _) => Populate();
        search.SelectedIndex = 0;
    }

    private void EditTimeline(TimelineEntry? previous)
    {
        var fields = new StackPanel();
        var date = DateChoice(previous?.Date ?? DateOnly.FromDateTime(DateTime.Today));
        var kind = Choice(TimelineKinds, "Tipo de anotación");
        kind.SelectedItem = previous?.Kind ?? TimelineKinds[0];
        var title = Input(previous?.Title ?? "", "Título");
        var notes = Input(previous?.Notes ?? "", "Notas", true);
        Add(fields, Field("Fecha", date), 8);
        Add(fields, Field("Tipo de anotación", kind), 8);
        Add(fields, Field("Título", title), 8);
        Add(fields, Field("Notas", notes), 4);
        if (!demo) Add(fields, DictateButton(notes), 8);
        if (demo)
        {
            fields.IsEnabled = false;
            EditDialog("Anotación de ejemplo", fields, null);
            return;
        }
        var deleted = false;
        var saved = EditDialog(previous is null ? "Añadir anotación" : "Editar anotación", fields, () =>
        {
            if (date.SelectedDate is not DateTime when || kind.SelectedItem is not string type || string.IsNullOrWhiteSpace(title.Text))
                return "Indica una fecha, un tipo y un título.";
            var item = new TimelineEntry(previous?.Id ?? Guid.NewGuid(), DateOnly.FromDateTime(when), type, title.Text.Trim(), notes.Text.Trim());
            return Commit(() =>
            {
                personal.Timeline.RemoveAll(e => e.Id == item.Id);
                personal.Timeline.Add(item);
            }) ? null : "No se guardó la anotación.";
        }, previous is null ? null : () =>
        {
            if (MessageBox.Show(this, "¿Eliminar esta anotación?", "Eliminar anotación", MessageBoxButton.OKCancel,
                MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return false;
            deleted = Commit(() => personal.Timeline.RemoveAll(e => e.Id == previous.Id));
            return deleted;
        });
        if (saved || deleted) Navigate("Línea de tiempo");
    }

    private void ShowBackups()
    {
        Heading("Copias de seguridad", $"Guarda una copia portátil del cuaderno de {Area.Name} o recupérala en otra instalación.");
        if (demo)
        {
            Add(content, Card(Text("Vuelve a tus datos para crear o restaurar una copia.", 14, Muted)));
            return;
        }
        var options = new StackPanel();
        Add(options, Text("Cuaderno completo", 19, Ink, true), 6);
        Add(options, Text("Incluye informes, fotos, resultados, línea de tiempo, investigación y notas para consulta.", 14, Muted), 10);
        Add(options, Text("La copia ZIP se puede abrir sin contraseña. Guárdala en un lugar privado.", 14, Ink, true), 14);
        var row = new WrapPanel();
        var feedback = Text("", 14, Muted);
        var busy = false;
        async void Run(Func<Task> work)
        {
            if (busy) return;
            busy = true;
            IsEnabled = false;
            feedback.Text = "Procesando la copia…";
            try { await work(); }
            catch (Exception ex) { feedback.Text = $"No se pudo completar. {ex.Message}"; }
            finally
            {
                IsEnabled = true;
                busy = false;
            }
        }
        Add(row, Action("Crear copia", () =>
        {
            var picker = new SaveFileDialog
            {
                Filter = "Copia EII-Chron (*.zip)|*.zip", DefaultExt = ".zip",
                FileName = $"{Area.Name}-copia-{DateTime.Today:yyyy-MM-dd}.zip"
            };
            if (picker.ShowDialog(this) != true) return;
            Run(async () =>
            {
                await Task.Run(() => store.ExportBackup(picker.FileName, personal));
                feedback.Text = "Copia creada.";
            });
        }, true), 8);
        Add(row, Action("Restaurar copia", () =>
        {
            var picker = new OpenFileDialog { Filter = "Copia EII-Chron (*.zip)|*.zip", CheckFileExists = true };
            if (picker.ShowDialog(this) != true) return;
            if (MessageBox.Show(this, "Restaurar reemplaza el cuaderno actual. Puedes cancelar y crear primero una copia de los datos que ya tienes.",
                    "Restaurar copia", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            Run(async () =>
            {
                personal = await Task.Run(() => store.RestoreBackup(picker.FileName, personal));
                await ReplaceOnServer();
                feedback.Text = "Cuaderno restaurado. Puedes revisarlo en Mis informes o en Línea de tiempo.";
            });
        }), 8);
        Add(options, row, 10);
        Add(options, feedback);
        Add(content, Card(options), 14);
        Add(content, AutoBackupCard());
    }
}
