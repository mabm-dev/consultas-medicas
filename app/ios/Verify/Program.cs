using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Chron;

var directory = Path.Combine(Path.GetTempPath(), $"eii-mobile-test-{Guid.NewGuid():N}");
var pathA = Path.Combine(directory, "source");
var pathB = Path.Combine(directory, "restored");
Directory.CreateDirectory(directory);
try
{
    var secret = RandomNumberGenerator.GetBytes(32);
    var protection = new MobileProtection(secret);
    var first = new JournalStore(pathA, protection: protection);
    var second = new JournalStore(pathB, protection: new MobileProtection(RandomNumberGenerator.GetBytes(32)));
    var sample = ReferenceMaterial.Example();
    var report = sample.Reports[0] with { Extension = ".pdf", Title = "Informe ficticio" };
    sample.Reports[0] = report;
    var clipping = new Report(Guid.NewGuid(), report.Date, "Texto ficticio", "Texto de internet", "", "Texto público de prueba.",
        SourceUrl: "https://example.org/articulo");
    sample.Reports.Add(clipping);
    var bytes = Encoding.ASCII.GetBytes("%PDF-1.4 ficha ficticia");
    using (var input = new MemoryStream(bytes)) first.Import(report.Id, input, bytes.Length);
    var linked = sample.Readings[0] with { ReportId = report.Id, Page = 2 };
    sample.Readings[0] = linked;
    first.Save(sample);
    Check(first.Load().Readings[0] == linked, "La lectura se conserva al cifrar y volver a abrir el cuaderno.");
    Check(first.Load().Reports.Single(item => item.Id == clipping.Id) == clipping, "El texto y su fuente sobreviven al guardado.");
    var ciphertext = File.ReadAllBytes(Path.Combine(pathA, $"{report.Id:N}.dat"));
    Check(!ciphertext.SequenceEqual(bytes) && protection.Unprotect(ciphertext).SequenceEqual(bytes), "El adjunto se cifra.");
    ciphertext[^1] ^= 2;
    try { protection.Unprotect(ciphertext); throw new Exception("No se detectó una alteración del archivo."); }
    catch (CryptographicException) { }

    var zip = Path.Combine(directory, "cuaderno.zip");
    first.ExportBackup(zip, sample);
    using (var input = File.OpenRead(zip))
    {
        Check(JournalStore.BackupArea(input) == (HealthArea.Crohn.Key, HealthArea.Crohn.Name), "La copia identifica el cuaderno de Windows.");
        input.Position = 0;
        var restored = second.RestoreBackup(input, second.Load());
        var target = restored.Reports[0];
        Check(restored.Readings[0].ReportId == target.Id && restored.Readings[0].Page == 2 &&
            second.GetDocument(target.Id).SequenceEqual(bytes) && restored.Timeline.SequenceEqual(sample.Timeline),
            "La importación conserva el documento, su vínculo y la línea de tiempo.");
        Check(restored.Reports.Single(item => item.Title == clipping.Title).SourceUrl == clipping.SourceUrl,
            "Una copia exportada conserva la fuente de un texto.");
    }
    using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
    {
        var document = archive.Entries.Single(entry => entry.FullName.StartsWith("documentos/", StringComparison.Ordinal));
        var name = document.FullName;
        document.Delete();
        using var replacement = archive.CreateEntry(name).Open();
        replacement.WriteByte(7);
    }
    try
    {
        second.RestoreBackup(zip, second.Load());
        throw new Exception("Se aceptó una copia modificada.");
    }
    catch (InvalidDataException) { }
    Check(second.Load().Reports[0].Title == report.Title, "Una copia inválida no reemplaza el cuaderno.");
    var values = sample.Readings.Where(item => item.Marker == "Calprotectina fecal").ToArray();
    Check(DateComparison.Difference([values[1]], [values[2]]).Change == 60 &&
        DateComparison.Difference([values[1]], [values[2] with { Unit = "mg/L" }]).Change is null, "Se conservan las reglas de comparación.");
    Console.WriteLine("Pruebas móviles correctas: cifrado, copia, adjuntos y comparativas.");
}
finally
{
    foreach (var path in new[] { pathA, pathB, directory })
    {
        if (!Directory.Exists(path)) continue;
        foreach (var file in Directory.GetFiles(path)) File.Delete(file);
        Directory.Delete(path);
    }
}

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
}
