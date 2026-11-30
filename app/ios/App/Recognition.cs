using CoreGraphics;
using Foundation;
using ImageIO;
using PdfKit;
using UIKit;
using Vision;

namespace Chron.Mobile;

internal sealed partial class MobileApp
{
    private void Recognize(MenuPage page, Notebook notebook, Report report)
    {
        Run(page, "Leyendo en el iPhone…", () =>
        {
            var matches = new List<ReviewRow>();
            if (report.Photos is { Length: > 0 } pages)
            {
                for (var index = 0; index < pages.Length; index++)
                {
                    using var data = NSData.FromArray(notebook.Store.GetDocument(pages[index].Id));
                    Append(ReadImage(data, pages[index].Rotation), index + 1);
                }
            }
            else if (report.Extension == ".pdf")
            {
                using var data = NSData.FromArray(notebook.Store.GetDocument(report.Id));
                using var pdf = new PdfDocument(data);
                if (pdf.PageCount > 30) throw new InvalidDataException("Para leer más de 30 páginas, importa el fragmento del informe que quieras revisar.");
                for (var index = 0; index < pdf.PageCount; index++)
                {
                    using var original = pdf.GetPage(index);
                    if (original is null) continue;
                    var text = original.Text;
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        Append(text.Split('\n'), index + 1);
                        continue;
                    }
                    using var image = original.GetThumbnail(new CGSize(1600, 2200), PdfDisplayBox.Crop);
                    using var imageData = image.AsPNG();
                    if (imageData is not null) Append(ReadImage(imageData, 0), index + 1);
                }
            }
            else
            {
                using var data = NSData.FromArray(notebook.Store.GetDocument(report.Id));
                Append(ReadImage(data, 0), 1);
            }
            return matches;

            void Append(IEnumerable<string> lines, int number)
            {
                foreach (var line in lines.Where(line => line.Any(char.IsDigit)))
                    matches.Add(ReadingImport.FromLine(line, number, report.Date, null) ??
                        new ReviewRow { Original = line.Trim(), Page = number.ToString(), Date = DisplayDay(report.Date) });
            }
        }, rows =>
        {
            if (rows.Count == 0)
            {
                page.Notice("Sin filas detectadas", "Puedes revisar el original y añadir los valores manualmente.");
                return;
            }
            ReviewRows(notebook, report, rows);
        });
    }

    private static string[] ReadImage(NSData data, int rotation)
    {
        var orientation = (rotation % 4) switch
        {
            1 => CGImagePropertyOrientation.Right, 2 => CGImagePropertyOrientation.Down,
            3 => CGImagePropertyOrientation.Left, _ => CGImagePropertyOrientation.Up
        };
        using var request = new VNRecognizeTextRequest(completionHandler: null)
        {
            RecognitionLevel = VNRequestTextRecognitionLevel.Accurate,
            RecognitionLanguages = ["es-ES", "en-US"],
            UsesLanguageCorrection = false
        };
        using var handler = new VNImageRequestHandler(data, orientation, new VNImageOptions());
        if (!handler.Perform([request], out var error))
            throw new InvalidDataException(error?.LocalizedDescription ?? "Vision no pudo leer la imagen.");
        return (request.Results ?? []).Select(item => item.TopCandidates(1).FirstOrDefault()?.String)
            .OfType<string>().Where(line => line.Length > 0).ToArray();
    }

    private void PasteResults(Notebook notebook, Report? report)
    {
        // Open the review after saving the paste form so it stays on top of the navigation stack.
        Form("Pegar tabla de resultados", [new("Fecha | Marcador | Valor | Unidad | Rango | Método | Página", "", true)], values =>
        {
            var rows = ReadingImport.FromTable(values[0], report?.Date);
            BeginOnMain(() => ReviewRows(notebook, report, rows));
        });
    }

    private static void BeginOnMain(Action action) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(action);

    private void ReviewRows(Notebook notebook, Report? report, List<ReviewRow> rows)
    {
        var included = new HashSet<ReviewRow>(rows.Where(row => row.Include));
        var shown = 35;
        OpenPage("Revisión de resultados", page =>
        [
            new(null, [new("Guardar filas marcadas", $"{included.Count} filas · Comprueba el original antes de guardar.", () => Try(page, () =>
            {
                if (included.Count == 0) throw new InvalidDataException("Marca al menos una fila.");
                var values = new List<Reading>();
                foreach (var row in included)
                {
                    if (!ReadingImport.TryReading(row, report?.Id, out var item, out var error))
                        throw new InvalidDataException($"Revisa «{row.Original}»: {error}.");
                    values.Add(item!);
                }
                notebook.Save(book =>
                {
                    foreach (var item in values)
                        if (!book.Readings.Any(old => old with { Id = item.Id } == item)) book.Readings.Add(item);
                });
                navigation.PopViewController(true);
            }, refresh: false))]),
            new("Filas", rows.Take(shown).Select(row => new MenuItem((included.Contains(row) ? "✓ " : "") +
                (row.Marker.Length == 0 ? "Revisar fila" : $"{row.Marker} · {row.Value} {row.Unit}"), row.Original, () =>
                {
                    Form("Revisar fila", [
                        new("Texto detectado o pegado", row.Original, true), new("Marcador", row.Marker),
                        new("Resultado", row.Value), new("Unidad", row.Unit), new("Fecha", row.Date),
                        new("Rango", row.Range), new("Método", row.Method), new("Página", row.Page),
                        new("Incluir: sí o no", included.Contains(row) ? "sí" : "no")
                    ], values =>
                    {
                        var include = string.Equals(values[8], "sí", StringComparison.OrdinalIgnoreCase);
                        if (!include && !string.Equals(values[8], "no", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Indica sí o no en el campo Incluir.");
                        (row.Marker, row.Value, row.Unit, row.Date, row.Range, row.Method, row.Page) =
                            (values[1], values[2], values[3], values[4], values[5], values[6], values[7]);
                        if (include) included.Add(row); else included.Remove(row);
                    });
                })).Concat(More(rows.Count, shown, () => { shown += 35; page.Refresh(); })).ToArray())
        ]);
    }
}
