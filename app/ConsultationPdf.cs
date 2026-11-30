using System.Globalization;
using System.IO;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Chron;

internal sealed record ConsultationItem(string Kind, string Label, string Detail);

internal static class ConsultationPdf
{
    internal static void Save(string path, string date, string notes, ConsultationItem[] items, string area)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".eii-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Write(stream, date, notes, items, area);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal static void Write(Stream stream, string date, string notes, ConsultationItem[] items, string area = "EII-Chron")
    {
        using var document = new PdfDocument();
        document.Info.Title = $"{area} · Resumen para consulta";
        var regular = new XFont("Segoe UI", 10, XFontStyleEx.Regular);
        var secondary = new XFont("Segoe UI", 9, XFontStyleEx.Regular);
        var small = new XFont("Segoe UI", 8, XFontStyleEx.Regular);
        var strong = new XFont("Segoe UI", 10, XFontStyleEx.Bold);
        var heading = new XFont("Segoe UI", 14, XFontStyleEx.Bold);
        var title = new XFont("Georgia", 27, XFontStyleEx.Regular);
        var ink = new XSolidBrush(XColor.FromArgb(27, 48, 43));
        var accent = new XSolidBrush(XColor.FromArgb(23, 103, 79));
        var muted = new XSolidBrush(XColor.FromArgb(78, 99, 88));
        var rule = new XPen(XColor.FromArgb(205, 222, 212), 1);
        XGraphics? drawing = null;
        const double margin = 46;
        double right = 0, bottom = 0, y = 0;

        void NewPage()
        {
            drawing?.Dispose();
            var page = document.AddPage();
            page.Size = PageSize.A4;
            drawing = XGraphics.FromPdfPage(page);
            right = page.Width.Point - margin;
            bottom = page.Height.Point - 61;
            y = 45;
            drawing.DrawString(area.ToUpper(CultureInfo.GetCultureInfo("es-ES")), strong, accent, margin, y);
            drawing.DrawString(date, secondary, muted, new XRect(margin, y - 10, right - margin, 13), XStringFormats.TopRight);
            y += 21;
            drawing.DrawString(document.PageCount == 1 ? "Resumen para consulta" : "Resumen para consulta · continuación",
                document.PageCount == 1 ? title : heading, ink, margin, y + 10);
            y += 29;
            drawing.DrawLine(rule, margin, y, right, y);
            y += 23;
            drawing.DrawLine(rule, margin, bottom + 10, right, bottom + 10);
            drawing.DrawString("Datos seleccionados del cuaderno personal", small, muted, margin, bottom + 27);
            drawing.DrawString($"Página {document.PageCount}", small, muted,
                new XRect(margin, bottom + 19, right - margin, 13), XStringFormats.TopRight);
        }

        void Ensure(double height)
        {
            if (y + height > bottom) NewPage();
        }

        void Print(string text, XFont font, XBrush color, double leading)
        {
            foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                foreach (var line in Wrap(paragraph, value => drawing!.MeasureString(value, font).Width <= right - margin))
                {
                    Ensure(leading);
                    drawing!.DrawString(line, font, color, margin, y);
                    y += leading;
                }
            }
        }

        try
        {
            NewPage();
            if (!string.IsNullOrWhiteSpace(notes))
            {
                Print("Preguntas y notas", heading, accent, 19);
                Print(notes.Trim(), regular, ink, 15);
                y += 10;
            }
            foreach (var group in items.GroupBy(i => i.Kind))
            {
                Ensure(44);
                Print(group.Key, heading, accent, 21);
                foreach (var item in group)
                {
                    Ensure(32);
                    Print(item.Label, strong, ink, 14);
                    if (!string.IsNullOrWhiteSpace(item.Detail)) Print(item.Detail, secondary, muted, 13);
                    y += 8;
                }
            }
        }
        finally { drawing?.Dispose(); }
        document.Save(stream, closeStream: false);
    }

    private static IEnumerable<string> Wrap(string text, Func<string, bool> fits)
    {
        var line = "";
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : $"{line} {word}";
            if (fits(candidate))
            {
                line = candidate;
                continue;
            }
            if (line.Length > 0) yield return line;
            if (fits(word))
            {
                line = word;
                continue;
            }
            line = "";
            var graphemes = StringInfo.GetTextElementEnumerator(word);
            while (graphemes.MoveNext())
            {
                var character = graphemes.GetTextElement();
                if (line.Length > 0 && !fits(line + character))
                {
                    yield return line;
                    line = "";
                }
                line += character;
            }
        }
        yield return line;
    }
}
