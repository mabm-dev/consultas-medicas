using Foundation;
using PdfKit;
using UIKit;
using UniformTypeIdentifiers;
using System.Text;

namespace Chron.Mobile;

internal sealed partial class MobileApp
{
    private sealed record Incoming(string Extension, byte[] Data);
    private const int MaxTextCharacters = 150_000;
    private const int MaxTextBytes = 1024 * 1024;
    private const string InternetTextKind = "Texto de internet";

    private void Form(string title, FormField[] fields, Action<string[]> save) =>
        navigation.PushViewController(new FormPage(title, fields, save), true);

    private void Reports(Notebook notebook)
    {
        var limit = 40;
        OpenPage("Mis informes", page =>
        [
            new(null,
            [
                new("Importar desde Archivos", "PDF, imágenes y documentos de texto descargados.", () => PickReports(page, notebook, null)),
                new("Elegir fotos", "Selecciona imágenes de tu fototeca.", () => PickPhotos(page, notebook, null)),
                new("Fotografiar informe", "Usa la cámara del iPhone.", () => Photograph(page, notebook, null)),
                new("Pegar texto de internet", "Guarda el texto con su enlace original, si lo tienes.", () => EditInternetText(notebook, null)),
                new("Registrar prueba pendiente", "Puedes adjuntar el informe cuando llegue.", () => EditReport(notebook, null, []))
            ]),
            new("Informes", notebook.Book.Reports.OrderByDescending(report => report.Date).Take(limit)
                .Select(report => new MenuItem(report.Title, $"{Format(report.Date)} · {report.Kind} · {report.Stage}", () => ReportDetail(notebook, report.Id)))
                .Concat(More(notebook.Book.Reports.Count, limit, () => { limit += 40; page.Refresh(); })).ToArray())
        ]);
    }

    private void PickReports(MenuPage page, Notebook notebook, Report? previous)
    {
        page.Pick([UTTypes.Pdf, UTTypes.Jpeg, UTTypes.Png, UTTypes.PlainText], true, urls => Try(page, () =>
        {
            if (urls.Length == 0) return;
            if (urls.Length > 12) throw new InvalidDataException("Selecciona hasta 12 páginas por informe.");
            Run(page, "Leyendo documentos…", () =>
            {
                var result = new List<Incoming>();
                long total = 0;
                foreach (var url in urls)
                {
                    var extension = Path.GetExtension(url.Path ?? "").ToLowerInvariant();
                    if (extension is not (".pdf" or ".png" or ".jpg" or ".jpeg" or ".txt" or ".md"))
                        throw new InvalidDataException("Usa un PDF, imágenes JPG o PNG, o un archivo de texto TXT o Markdown.");
                    if (extension is ".pdf" or ".txt" or ".md" && urls.Length != 1)
                        throw new InvalidDataException("Importa un PDF o un texto por separado. Puedes agrupar varias imágenes.");
                    var file = ReadSelected(url, stream =>
                    {
                        total += stream.Length;
                        if (extension is ".txt" or ".md" && stream.Length > MaxTextBytes)
                            throw new InvalidDataException("El archivo de texto supera 1 MB.");
                        if (stream.Length is < 1 or > JournalStore.MaxDocumentBytes || total > 70L * 1024 * 1024)
                            throw new InvalidDataException("Cada archivo puede ocupar hasta 35 MB, con 70 MB en total por lote.");
                        var bytes = new byte[(int)stream.Length];
                        stream.ReadExactly(bytes);
                        return bytes;
                    });
                    result.Add(new Incoming(extension, file));
                }
                return result.ToArray();
            }, files =>
            {
                if (files[0].Extension is ".txt" or ".md")
                {
                    using var data = new MemoryStream(files[0].Data);
                    using var reader = new StreamReader(data, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
                    var title = Path.GetFileNameWithoutExtension(urls[0].Path);
                    EditInternetText(notebook, previous, title, reader.ReadToEnd());
                }
                else EditReport(notebook, previous, files);
            });
        }));
    }

    private void PickPhotos(MenuPage page, Notebook notebook, Report? previous) =>
        page.Photos(files => EditReport(notebook, previous, files.Select(file => new Incoming(".jpg", file)).ToArray()));

    private void EditInternetText(Notebook notebook, Report? previous, string? title = null, string? body = null)
    {
        Form("Guardar texto",
        [
            new("Título", title ?? previous?.Title ?? ""),
            new("Fecha", DisplayDay(previous?.Date ?? Today)),
            new("Enlace de la fuente (opcional)", previous?.SourceUrl ?? ""),
            new("Texto", body ?? previous?.Notes ?? "", true)
        ], values =>
        {
            var source = values[2];
            if (source.Length > 0 && (!Uri.TryCreate(source, UriKind.Absolute, out var address) ||
                address.Scheme is not ("https" or "http") || string.IsNullOrWhiteSpace(address.Host)))
                throw new InvalidDataException("Escribe un enlace web válido que empiece por https:// o http://.");
            var text = Required(values[3], "Pega o escribe el texto que quieres guardar.");
            if (text.Length > MaxTextCharacters) throw new InvalidDataException("El texto supera los 150.000 caracteres.");
            var id = previous?.Id ?? Guid.NewGuid();
            var item = new Report(id, RequiredDate(values[1]), Required(values[0], "Escribe un título."), InternetTextKind,
                "", text, previous?.TopicId, Status: "Revisado", Laboratory: previous?.Laboratory, SourceUrl: source);
            notebook.Save(book => { book.Reports.RemoveAll(report => report.Id == id); book.Reports.Add(item); });
        });
    }

    private void Photograph(MenuPage page, Notebook notebook, Report? previous) =>
        page.Camera(image =>
        {
            using var data = image.AsJPEG(.92f);
            if (data is null || data.Length > (nuint)JournalStore.MaxDocumentBytes)
            {
                page.Notice("No se pudo guardar", "La fotografía supera el tamaño admitido o el formato no es compatible.");
                return;
            }
            EditReport(notebook, previous, [new(".jpg", data.ToArray())]);
        });

    private void EditReport(Notebook notebook, Report? previous, Incoming[] files)
    {
        var attaching = files.Length > 0;
        var id = previous?.Id ?? Guid.NewGuid();
        Form(attaching ? "Guardar informe" : "Ficha de prueba",
        [
            new("Nombre del informe", previous?.Title ?? ""),
            new("Fecha de la prueba", DisplayDay(previous?.Date ?? Today)),
            new("Tipo de prueba", previous?.Kind ?? notebook.Area.ReportKinds[0]),
            new("Laboratorio o centro", previous?.Laboratory ?? ""),
            new("Fecha prevista del resultado", previous?.ExpectedDate is DateOnly due ? DisplayDay(due) : ""),
            new("Notas", previous?.Notes ?? "", true)
        ], values =>
        {
            var title = Required(values[0], "Escribe el nombre del informe.");
            var day = RequiredDate(values[1]);
            var kind = Required(values[2], "Indica el tipo de prueba.");
            var expected = values[4].Length == 0 ? previous?.ExpectedDate : RequiredDate(values[4]);
            var extension = attaching ? files.Length == 1 ? files[0].Extension : "" : previous?.Extension ?? "";
            var photos = attaching ? files.Length > 1 ? files.Select(_ => new ScanPage(Guid.NewGuid(), 0)).ToArray() : null : previous?.Photos;
            var report = new Report(id, day, title, kind, extension, values[5], previous?.TopicId, photos,
                attaching ? Review : previous?.Stage ?? Waiting, expected, values[3], previous?.SourceUrl);
            var saved = new List<Guid>();
            try
            {
                for (var i = 0; i < files.Length; i++)
                {
                    var document = photos?[i].Id ?? id;
                    using var stream = new MemoryStream(files[i].Data, writable: false);
                    notebook.Store.Import(document, stream, files[i].Data.Length);
                    saved.Add(document);
                }
                notebook.Save(book => { book.Reports.RemoveAll(item => item.Id == id); book.Reports.Add(report); });
            }
            catch
            {
                foreach (var document in saved)
                    try { notebook.Store.RemoveDocument(document); } catch (IOException) { }
                throw;
            }
        });
    }

    private void ReportDetail(Notebook notebook, Guid reportId) => OpenPage("Informe", page =>
    {
        var report = notebook.Book.Reports.Single(item => item.Id == reportId);
        var controls = new List<MenuItem>();
        if (report.Stage == Waiting)
        {
            controls.Add(new("Adjuntar archivo", null, () => PickReports(page, notebook, report)));
            controls.Add(new("Elegir fotos", null, () => PickPhotos(page, notebook, report)));
            controls.Add(new("Fotografiar informe", null, () => Photograph(page, notebook, report)));
        }
        var internetText = report.Kind == InternetTextKind;
        if (internetText)
            controls.Add(new("Leer texto completo", null, () => ViewSavedText(report)));
        if (report.SourceUrl is { Length: > 0 } source)
            controls.Add(new("Abrir fuente original", source, () => OpenInternetSource(page, source)));
        if (report.Extension.Length > 0)
            controls.Add(new("Ver original", null, () => Preview(page, notebook, report.Id, report.Extension, 0)));
        if (report.Photos is { Length: > 0 } photos)
            controls.AddRange(photos.Select((photo, index) => new MenuItem($"Ver página {index + 1}", null,
                () => Preview(page, notebook, photo.Id, ".jpg", photo.Rotation))));
        if (report.HasDocument) controls.Add(new("Leer texto del informe", "Procesamiento local con revisión antes de guardar.", () => Recognize(page, notebook, report)));
        controls.Add(new("Editar ficha", null, () =>
        {
            if (internetText) EditInternetText(notebook, report);
            else EditReport(notebook, report, []);
        }));
        controls.Add(new("Añadir resultado", null, () => EditReading(notebook, null, report)));
        controls.Add(new("Pegar tabla de resultados", null, () => PasteResults(notebook, report)));
        if (report.Stage == Review)
            controls.Add(new("Marcar revisado", null, () => Try(page, () => notebook.Save(book =>
            {
                var index = book.Reports.FindIndex(item => item.Id == report.Id);
                book.Reports[index] = report with { Status = "Revisado" };
            }))));
        var readings = notebook.Book.Readings.Where(item => item.ReportId == report.Id).OrderByDescending(r => r.Date)
            .Select(item => ReadingRow(notebook, item, report)).ToArray();
        var info = $"{Format(report.Date)} · {report.Kind} · {report.Stage}";
        if (!string.IsNullOrWhiteSpace(report.Laboratory)) info += "\n" + report.Laboratory;
        if (report.ExpectedDate is DateOnly due && report.Stage == Waiting) info += "\nFecha prevista " + Format(due);
        if (!string.IsNullOrWhiteSpace(report.Notes))
            info += "\n" + (internetText && report.Notes.Length > 260 ? report.Notes[..260] + "…" : report.Notes);
        return [new(null, [new(report.Title, info)]), new("Acciones", controls.ToArray()), new("Resultados", readings)];
    });

    private void ViewSavedText(Report report)
    {
        var view = new UITextView
        {
            Text = report.Notes, Editable = false, Selectable = true,
            BackgroundColor = UIColor.SystemBackground, Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Body),
            TextContainerInset = new UIEdgeInsets(16, 17, 16, 17), AdjustsFontForContentSizeCategory = true
        };
        var viewer = new UIViewController { Title = report.Title, View = view };
        viewer.NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        navigation.PushViewController(viewer, true);
    }

    private static void OpenInternetSource(MenuPage page, string address)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" &&
            NSUrl.FromString(url.AbsoluteUri) is { } native)
            UIApplication.SharedApplication.OpenUrl(native, new UIApplicationOpenUrlOptions(), null);
        else page.Notice("Enlace inválido", "Revisa la dirección de la fuente.");
    }

    private void Preview(MenuPage page, Notebook notebook, Guid id, string extension, int rotation)
    {
        Run(page, "Abriendo documento…", () => notebook.Store.GetDocument(id), bytes =>
        {
            using var data = NSData.FromArray(bytes);
            var viewer = new UIViewController { Title = "Documento original" };
            if (extension == ".pdf")
            {
                var pdf = new PdfDocument(data);
                if (pdf.PageCount == 0) throw new InvalidDataException("El PDF no contiene páginas legibles.");
                viewer.View = new PdfView { AutoScales = true, Document = pdf };
            }
            else
            {
                var image = UIImage.LoadFromData(data) ?? throw new InvalidDataException("La imagen no se pudo abrir.");
                var imageView = new UIImageView(image) { ContentMode = UIViewContentMode.ScaleAspectFit };
                if (rotation % 4 != 0) imageView.Transform =
                    CoreGraphics.CGAffineTransform.MakeRotation((System.Runtime.InteropServices.NFloat)(rotation * Math.PI / 2));
                viewer.View = imageView;
            }
            viewer.NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
            navigation.PushViewController(viewer, true);
        });
    }

    private void Readings(Notebook notebook)
    {
        var limit = 40;
        OpenPage("Analíticas", page =>
        [
            new(null, [new("Añadir resultado", null, () => EditReading(notebook, null)), new("Pegar tabla", null, () => PasteResults(notebook, null))]),
            new("Resultados", notebook.Book.Readings.OrderByDescending(item => item.Date).Take(limit)
                .Select(item => ReadingRow(notebook, item, notebook.Book.Reports.Find(report => report.Id == item.ReportId)))
                .Concat(More(notebook.Book.Readings.Count, limit, () => { limit += 40; page.Refresh(); })).ToArray())
        ]);
    }

    private static IEnumerable<MenuItem> More(int total, int count, Action load) =>
        total > count ? [new("Cargar más", $"{count} de {total}", load)] : [];

    private MenuItem ReadingRow(Notebook notebook, Reading item, Report? report) =>
        new(item.Marker, $"{Value(item)} {item.Unit} · {Format(item.Date)}", () => EditReading(notebook, item, report));

    private void EditReading(Notebook notebook, Reading? old, Report? report = null, ReviewRow? candidate = null)
    {
        Form(old is null ? "Añadir resultado" : "Editar resultado",
        [
            new("Marcador", old?.Marker ?? candidate?.Marker ?? ""),
            new("Resultado", old is null ? candidate?.Value ?? "" : Value(old)),
            new("Unidad", old?.Unit ?? candidate?.Unit ?? ""),
            new("Fecha de muestra", candidate?.Date ?? DisplayDay(old?.Date ?? report?.Date ?? Today)),
            new("Rango de referencia", old?.Range ?? candidate?.Range ?? ""),
            new("Método", old?.Method ?? candidate?.Method ?? ""),
            new("Página original", old?.Page?.ToString() ?? candidate?.Page ?? "")
        ], values =>
        {
            var row = new ReviewRow { Marker = values[0], Value = values[1], Unit = values[2], Date = values[3], Range = values[4], Method = values[5], Page = values[6] };
            if (!ReadingImport.TryReading(row, report?.Id, out var reading, out var error)) throw new InvalidDataException(error);
            notebook.Save(book =>
            {
                if (old is not null) book.Readings.RemoveAll(item => item.Id == old.Id);
                book.Readings.Add(reading! with { Id = old?.Id ?? reading!.Id });
            });
        });
    }
}
