using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tesseract;

namespace Chron;

internal sealed class PhotoOcr : IDisposable
{
    private readonly TesseractEngine engine;

    internal PhotoOcr()
    {
        TesseractEnviornment.CustomSearchPath = AppContext.BaseDirectory;
        engine = new TesseractEngine(Path.Combine(AppContext.BaseDirectory, "tessdata"), "spa", EngineMode.LstmOnly);
    }

    internal List<ReviewRow> Read(BitmapSource image, int number, DateOnly date)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        using var pix = Pix.LoadFromMemory(stream.ToArray());
        using var page = engine.Process(pix, PageSegMode.Auto);
        using var iterator = page.GetIterator();
        var rows = new List<ReviewRow>();
        iterator.Begin();
        do
        {
            var text = iterator.GetText(PageIteratorLevel.TextLine)?.Trim();
            if (string.IsNullOrEmpty(text) || !text.Any(char.IsDigit)) continue;
            byte[]? snippet = null;
            if (iterator.TryGetBoundingBox(PageIteratorLevel.TextLine, out var bounds))
            {
                var left = Math.Max(0, bounds.X1 - 6);
                var top = Math.Max(0, bounds.Y1 - 6);
                var width = Math.Min(image.PixelWidth, bounds.X1 + bounds.Width + 6) - left;
                var height = Math.Min(image.PixelHeight, bounds.Y1 + bounds.Height + 6) - top;
                if (width > 0 && height > 0)
                {
                    var crop = new CroppedBitmap(image, new Int32Rect(left, top, width, height));
                    using var preview = new MemoryStream();
                    var previewEncoder = new PngBitmapEncoder();
                    previewEncoder.Frames.Add(BitmapFrame.Create(crop));
                    previewEncoder.Save(preview);
                    snippet = preview.ToArray();
                }
            }
            var row = ReadingImport.FromLine(text, number, date, snippet) ?? new ReviewRow
            {
                Date = date.ToString("yyyy-MM-dd"), Page = number.ToString(), Original = text, Source = snippet
            };
            rows.Add(row);
        } while (iterator.Next(PageIteratorLevel.TextLine));
        return rows;
    }

    internal static BitmapSource Rotate(BitmapSource source, int turns)
    {
        if (turns % 4 == 0) return source;
        var rotated = new TransformedBitmap(source, new RotateTransform(turns * 90));
        rotated.Freeze();
        return rotated;
    }

    public void Dispose() => engine.Dispose();
}
