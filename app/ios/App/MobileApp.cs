using Foundation;
using UIKit;

namespace Chron.Mobile;

internal sealed partial class MobileApp(UINavigationController navigation, JournalStore root)
{
    private static readonly System.Globalization.CultureInfo Spanish = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
    private List<HealthArea> custom = [];
    private const string Waiting = "Esperando resultado";
    private const string Review = "Pendiente de revisar";

    internal void Home()
    {
        custom = root.LoadCustomAreas();
        var home = MakePage("Tus cuadernos", page =>
        [
            new("Seguimiento", HealthArea.All.Concat(custom).Select(area =>
                new MenuItem(area.Name, area.Description, () => OpenNotebook(area))).ToArray()),
            new("Biblioteca",
            [
                new("Añadir enfermedad", "Crea un cuaderno independiente.", () => AddArea(page)),
                new("Almacenamiento local", Size(HealthArea.All.Concat(custom).Sum(area => root.ForArea(area).StoredBytes)))
            ])
        ]);
        navigation.SetViewControllers([home], false);
    }

    private MenuPage MakePage(string title, Func<MenuPage, MenuGroup[]> content)
    {
        MenuPage page = null!;
        page = new MenuPage(title, () => content(page));
        return page;
    }

    private void OpenPage(string title, Func<MenuPage, MenuGroup[]> content) =>
        navigation.PushViewController(MakePage(title, content), true);

    private void AddArea(MenuPage page)
    {
        page.Prompt("Añadir enfermedad", "El cuaderno tiene sus propios informes y notas.",
            [("Nombre", "")], values => Try(page, () =>
            {
                var name = HealthArea.NormalizeName(values[0]);
                if (!HealthArea.ValidName(name)) throw new InvalidDataException("Escribe un nombre válido de hasta 60 caracteres.");
                if (HealthArea.All.Concat(custom).Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Ya existe un cuaderno con ese nombre.");
                RegisterArea(HealthArea.Custom(name));
            }));
    }

    private void RegisterArea(HealthArea area)
    {
        var updated = custom.Append(area).ToList();
        root.SaveCustomAreas(updated);
        custom = updated;
    }

    private void OpenNotebook(HealthArea area)
    {
        var store = root.ForArea(area);
        var notebook = new Notebook(area, store);
        OpenPage(area.Name, page =>
        [
            new("Cuaderno",
            [
                new("Mis informes", $"{notebook.Book.Reports.Count} informes", () => Reports(notebook)),
                new("Analíticas", $"{notebook.Book.Readings.Count} resultados", () => Readings(notebook)),
                new("Evolución", "Gráficas por marcador, unidad y método.", () => Trends(notebook)),
                new("Comparar dos fechas", "Valores, rangos y cambios.", () => ChooseComparison(notebook)),
                new("Línea de tiempo", "Pruebas, citas, síntomas y notas.", () => Timeline(notebook)),
                new("Avances", "Fuentes y estudios.", () => Advances(notebook.Area)),
                new("I+D", "Preguntas y hallazgos.", () => Research(notebook)),
                new("Mi consulta", "Prepara preguntas y comparte un resumen.", () => Consultation(notebook))
            ]),
            new("Archivos", [new("Exportar copia ZIP", Size(notebook.Store.StoredBytes), () => ExportBackup(page, notebook))])
        ]);
    }

    private void ExportBackup(MenuPage page, Notebook notebook)
    {
        page.Confirm("Crear copia ZIP", "El ZIP contiene datos de salud legibles. Elige un destino privado al compartirlo.", "Crear copia", () =>
        {
            var filename = Path.Combine(Path.GetTempPath(), $"EII-Chron-{Guid.NewGuid():N}.zip");
            Run(page, "Preparando copia…", () =>
            {
                notebook.Store.ExportBackup(filename, notebook.Book);
                return filename;
            }, file =>
            {
                var share = new UIActivityViewController([NSUrl.FromFilename(file)], null);
                share.CompletionWithItemsHandler = (_, _, _, _) => File.Delete(file);
                page.PresentViewController(share, true, null);
            });
        });
    }

    private static T ReadSelected<T>(NSUrl url, Func<FileStream, T> read)
    {
        var scoped = url.StartAccessingSecurityScopedResource();
        try
        {
            if (url.Path is not { } path) throw new IOException("No se pudo acceder al archivo.");
            using var stream = File.OpenRead(path);
            return read(stream);
        }
        finally { if (scoped) url.StopAccessingSecurityScopedResource(); }
    }

    private static async void Run<T>(MenuPage page, string title, Func<T> action, Action<T> complete)
    {
        var busy = UIAlertController.Create(title, null, UIAlertControllerStyle.Alert);
        page.PresentViewController(busy, true, null);
        try
        {
            var result = await Task.Run(action);
            busy.DismissViewController(true, () => Try(page, () => complete(result), refresh: false));
        }
        catch (Exception ex)
        {
            busy.DismissViewController(true, () => page.Notice("No se pudo completar", ex.Message));
        }
    }

    private static void Try(MenuPage page, Action action, bool refresh = true)
    {
        try
        {
            action();
            if (refresh) page.Refresh();
        }
        catch (Exception ex) { page.Notice("No se pudo completar", ex.Message); }
    }

    private static string Format(DateOnly date) => date.ToString("d MMM yyyy", Spanish);
    private static string DisplayDay(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static string Value(Reading item) => item.ReportedValue ?? (item.Qualifier ?? "") + item.Value.ToString("G", Spanish);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly RequiredDate(string date) =>
        DateOnly.TryParseExact(date, ["yyyy-MM-dd", "d/M/yyyy"], Spanish, System.Globalization.DateTimeStyles.None, out var parsed)
            ? parsed : throw new InvalidDataException("Escribe la fecha como AAAA-MM-DD o DD/MM/AAAA.");
    private static string Required(string value, string message) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidDataException(message) : value;
    private static string Size(long bytes) => $"{bytes / 1048576d:0.##} MB";

    private sealed class Notebook(HealthArea area, JournalStore store)
    {
        internal HealthArea Area { get; } = area;
        internal JournalStore Store { get; } = store;
        internal Journal Book { get; private set; } = store.Load();

        internal void Save(Action<Journal> apply)
        {
            var next = System.Text.Json.JsonSerializer.Deserialize<Journal>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Book))!;
            apply(next);
            Store.Save(next);
            Book = next;
        }
    }
}
