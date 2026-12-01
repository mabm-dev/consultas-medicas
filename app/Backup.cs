using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Chron;

internal sealed partial class JournalStore
{
    private const string ManifestName = "eii-chron.json";
    private const int MaxManifestBytes = 32 * 1024 * 1024;
    private sealed record BackupManifest(int Version, Journal Journal, Dictionary<Guid, string> DocumentHashes,
        string? Area = null, string? AreaName = null);

    internal void ExportBackup(string destination, Journal journal)
    {
        var files = DocumentIds(journal).ToArray();
        var folder = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        var temporary = Path.Combine(folder, $".eii-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var hashes = new Dictionary<Guid, string>();
                    foreach (var id in files)
                    {
                        var bytes = GetDocument(id);
                        hashes.Add(id, Convert.ToHexString(SHA256.HashData(bytes)));
                        using var entry = archive.CreateEntry(Name(id), CompressionLevel.Fastest).Open();
                        entry.Write(bytes);
                    }
                    var metadata = JsonSerializer.SerializeToUtf8Bytes(new BackupManifest(1, journal, hashes, Area.Key, Area.Name));
                    if (metadata.Length > MaxManifestBytes)
                        throw new InvalidDataException("El cuaderno supera el tamaño de índice admitido por la copia.");
                    using var manifest = archive.CreateEntry(ManifestName, CompressionLevel.Optimal).Open();
                    manifest.Write(metadata);
                }
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal Journal RestoreBackup(string source, Journal current)
    {
        using var input = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        return RestoreBackup(input, current);
    }

    internal static (string Key, string Name) BackupArea(Stream input)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var envelope = ReadManifest(archive.GetEntry(ManifestName));
        return (envelope.Area ?? HealthArea.Crohn.Key, envelope.AreaName ?? HealthArea.Crohn.Name);
    }

    internal Journal RestoreBackup(Stream input, Journal current)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (!entries.TryAdd(entry.FullName, entry)) throw Damaged();
        }
        var envelope = ReadManifest(entries.GetValueOrDefault(ManifestName));
        var old = envelope.Journal;
        var hashes = envelope.DocumentHashes;
        var sourceArea = envelope.Area ?? HealthArea.Crohn.Key;
        if (sourceArea != Area.Key)
        {
            var name = HealthArea.All.FirstOrDefault(candidate => candidate.Key == sourceArea)?.Name ?? envelope.AreaName ?? sourceArea;
            throw new InvalidDataException($"Esta copia pertenece a {name}. Abre ese cuaderno para restaurarla.");
        }
        ValidateJournal(old);
        var originals = DocumentIds(old).ToArray();
        if (originals.Distinct().Count() != originals.Length || entries.Count != originals.Length + 1 || hashes.Count != originals.Length ||
            originals.Any(id => !entries.ContainsKey(Name(id)) || !hashes.ContainsKey(id))) throw Damaged();

        // New identifiers keep staged files isolated from the current journal until its atomic replacement.
        var reportIds = old.Reports.ToDictionary(r => r.Id, _ => Guid.NewGuid());
        var documentIds = new Dictionary<Guid, Guid>();
        var restoredReports = new List<Report>();
        foreach (var report in old.Reports)
        {
            var id = reportIds[report.Id];
            if (report.Extension.Length > 0) documentIds.Add(report.Id, id);
            var photos = report.Photos?.Select(page =>
            {
                var newId = Guid.NewGuid();
                documentIds.Add(page.Id, newId);
                return page with { Id = newId };
            }).ToArray();
            restoredReports.Add(report with { Id = id, Photos = photos });
        }
        var restored = new Journal
        {
            Reports = restoredReports,
            Readings = old.Readings.Select(r => r with { ReportId = r.ReportId is Guid id ? reportIds[id] : null }).ToList(),
            Topics = old.Topics,
            Timeline = old.Timeline,
            Consultation = old.Consultation,
            Daily = old.Daily ?? [],
            Medications = old.Medications ?? []
        };

        var written = new List<Guid>();
        try
        {
            foreach (var (oldId, newId) in documentIds)
            {
                var bytes = ReadEntry(entries[Name(oldId)], (int)MaxDocumentBytes);
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), hashes[oldId], StringComparison.Ordinal))
                    throw Damaged();
                Write(DocumentPath(newId), bytes);
                written.Add(newId);
            }
            Save(restored);
        }
        catch
        {
            RemoveUnused(written);
            throw;
        }
        RemoveUnused(DocumentIds(current));
        return restored;
    }

    private static BackupManifest ReadManifest(ZipArchiveEntry? manifest)
    {
        if (manifest is null) throw Damaged();
        BackupManifest? envelope;
        try { envelope = JsonSerializer.Deserialize<BackupManifest>(ReadEntry(manifest, MaxManifestBytes)); }
        catch (JsonException) { throw Damaged(); }
        return envelope is { Version: 1, Journal: not null, DocumentHashes: not null } ? envelope : throw Damaged();
    }

    private static void ValidateJournal(Journal journal)
    {
        if (journal.Reports is null || journal.Readings is null || journal.Topics is null ||
            journal.Timeline is null || journal.Consultation is null) throw Damaged();
        var reports = new HashSet<Guid>();
        var topics = new HashSet<Guid>();
        var readings = new HashSet<Guid>();
        var timeline = new HashSet<Guid>();
        foreach (var topic in journal.Topics)
            if (topic is null || topic.Id == Guid.Empty || !topics.Add(topic.Id) || topic.Title is null || topic.Status is null ||
                topic.Question is null || topic.Findings is null || topic.Source is null) throw Damaged();
        foreach (var item in journal.Timeline)
            if (item is null || item.Id == Guid.Empty || !timeline.Add(item.Id) || item.Kind is null ||
                item.Title is null || item.Notes is null) throw Damaged();
        foreach (var report in journal.Reports)
            if (report is null || report.Id == Guid.Empty || !reports.Add(report.Id) || report.Title is null ||
                report.Kind is null || report.Notes is null ||
                report.Extension is not ("" or ".pdf" or ".png" or ".jpg" or ".jpeg") ||
                report.Photos?.Any(p => p is null || p.Id == Guid.Empty || p.Rotation is < 0 or > 3) == true ||
                (report.TopicId is Guid topicId && !topics.Contains(topicId))) throw Damaged();
        foreach (var reading in journal.Readings)
            if (reading is null || reading.Id == Guid.Empty || !readings.Add(reading.Id) ||
                reading.Marker is null || reading.Unit is null || reading.Range is null ||
                (reading.ReportId is Guid reportId && !reports.Contains(reportId))) throw Damaged();
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximum)
    {
        if (entry.Length is < 1 || entry.Length > maximum) throw Damaged();
        var data = new byte[(int)entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw Damaged();
        return data;
    }

    private static IEnumerable<Guid> DocumentIds(Journal journal) =>
        journal.Reports.SelectMany(report =>
            (report.Extension.Length > 0 ? new[] { report.Id } : Array.Empty<Guid>())
            .Concat((report.Photos ?? []).Select(page => page.Id)));

    private void RemoveUnused(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            try { RemoveDocument(id); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string Name(Guid id) => $"documentos/{id:N}";
    private static InvalidDataException Damaged() => new("La copia está incompleta o no tiene un formato compatible con EII-Chron.");
}
