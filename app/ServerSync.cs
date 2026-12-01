using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Chron;

/// <summary>Lo que el equipo sabe del cuaderno del servidor: la versión con la que coincide y si tiene cambios sin subir.</summary>
internal sealed record SyncState(long Version, bool Pending, List<Guid> Uploaded);

internal sealed partial class JournalStore
{
    private string SyncPath => Path.Combine(directory, "servidor.dat");

    internal SyncState? LoadSync() => File.Exists(SyncPath) ? JsonSerializer.Deserialize<SyncState>(Read(SyncPath)) : null;
    internal void SaveSync(SyncState state) => Write(SyncPath, JsonSerializer.SerializeToUtf8Bytes(state));
    internal bool HasDocument(Guid id) => File.Exists(DocumentPath(id));
    internal string Folder => directory;
    internal static IEnumerable<Guid> Documents(Journal journal) => DocumentIds(journal);
}

internal sealed class SyncConflictException : Exception;

/// <summary>El cuaderno guardado en el servidor eii-salud (web/cuaderno.py), con el mismo formato que el Journal.</summary>
internal sealed class NotebookServer(HttpClient http, string server)
{
    internal static NotebookServer Default(string server) => new(Shared, server);

    private static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(180),
        MaxResponseContentBufferSize = 40 * 1024 * 1024
    };

    private sealed record Envelope(long version, Journal cuaderno);

    private Uri Address(string path, string area, Guid? id = null) =>
        new($"{server}{path}?area={Uri.EscapeDataString(area)}" + (id is Guid value ? $"&id={value:D}" : ""));

    internal async Task<(long Version, Journal Journal)> GetAsync(string area, CancellationToken cancellation)
    {
        using var response = await http.GetAsync(Address("/api/cuaderno", area), cancellation);
        await Check(response, cancellation);
        var envelope = JsonSerializer.Deserialize<Envelope>(await response.Content.ReadAsStringAsync(cancellation))
            ?? throw new InvalidDataException("El servidor devolvió un cuaderno vacío.");
        var journal = envelope.cuaderno;
        // El servidor puede devolver null en listas que Windows espera vacías.
        return (envelope.version, new Journal
        {
            Readings = journal.Readings ?? [], Reports = journal.Reports ?? [], Topics = journal.Topics ?? [],
            Timeline = journal.Timeline ?? [], Consultation = journal.Consultation ?? "",
            Daily = journal.Daily ?? [], Medications = journal.Medications ?? []
        });
    }

    internal async Task<long> PutAsync(string area, long version, Journal journal, CancellationToken cancellation)
    {
        var body = JsonSerializer.Serialize(new { area, version, cuaderno = journal });
        using var response = await http.PostAsync(new Uri($"{server}/api/cuaderno"),
            new StringContent(body, Encoding.UTF8, "application/json"), cancellation);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var text = await response.Content.ReadAsStringAsync(cancellation);
            // «Falta subir algún documento» también es 409: no es un cambio de otro equipo.
            if (text.Contains("documento", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(ErrorFrom(text));
            throw new SyncConflictException();
        }
        await Check(response, cancellation);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
        return document.RootElement.GetProperty("version").GetInt64();
    }

    internal async Task UploadAsync(string area, Guid id, byte[] bytes, CancellationToken cancellation)
    {
        var type = ContentType(bytes) ?? throw new InvalidDataException("Un documento del cuaderno no es JPG, PNG ni PDF.");
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        using var response = await http.PostAsync(Address("/api/documento", area, id), content, cancellation);
        await Check(response, cancellation);
    }

    internal async Task<byte[]> DownloadAsync(string area, Guid id, CancellationToken cancellation)
    {
        using var response = await http.GetAsync(Address("/api/documento", area, id), cancellation);
        await Check(response, cancellation);
        return await response.Content.ReadAsByteArrayAsync(cancellation);
    }

    internal static string? ContentType(byte[] bytes) =>
        bytes.AsSpan().StartsWith("%PDF"u8) ? "application/pdf"
        : bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) ? "image/jpeg"
        : bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) ? "image/png"
        : null;

    private static async Task Check(HttpResponseMessage response, CancellationToken cancellation)
    {
        if (response.IsSuccessStatusCode) return;
        throw new InvalidOperationException(ErrorFrom(await response.Content.ReadAsStringAsync(cancellation)));
    }

    private static string ErrorFrom(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                return "El servidor no aceptó el cuaderno: " + error.GetString();
        }
        catch (JsonException) { }
        return "El servidor del cuaderno no respondió bien.";
    }
}

/// <summary>Qué hizo la sincronización, para contárselo a quien usa la app.</summary>
internal sealed record SyncOutcome(Journal? Adopted, string Message, string? LocalCopy = null, bool Declined = false);

/// <summary>
/// Mantiene el cuaderno del equipo igual que el del servidor. El servidor manda: al abrir se trae lo suyo; al guardar,
/// se sube. Si los dos han cambiado, gana el servidor y lo del equipo queda en un ZIP de seguridad.
/// </summary>
internal sealed class NotebookSync(NotebookServer server, JournalStore store, string localCopies)
{
    private string Area => store.Area.Key;

    internal static bool IsEmpty(Journal journal) => journal.Readings.Count == 0 && journal.Reports.Count == 0 &&
        journal.Timeline.Count == 0 && string.IsNullOrWhiteSpace(journal.Consultation) &&
        (journal.Daily?.Count ?? 0) == 0 && (journal.Medications?.Count ?? 0) == 0 &&
        // Las fichas de I+D de ejemplo que crea un cuaderno nuevo no cuentan como datos.
        journal.Topics.All(topic => ReferenceMaterial.Topics().Any(sample => sample.Title == topic.Title));

    /// <summary>Al abrir el cuaderno.</summary>
    internal async Task<SyncOutcome> PullAsync(Journal local, Func<bool> confirmUpload, CancellationToken cancellation)
    {
        var state = store.LoadSync();
        var (version, remote) = await server.GetAsync(Area, cancellation);
        if (state is null)
        {
            // El servidor sin datos: manda lo del equipo (aunque solo sean las fichas de ejemplo de I+D).
            if (IsEmpty(remote))
            {
                // Subir datos del equipo a un cuaderno compartido, solo si quien usa la app lo confirma.
                if (!IsEmpty(local) && !confirmUpload()) return new(null, "No se ha subido.", Declined: true);
                await PushAsync(local, new SyncState(version, true, []), cancellation);
                return new(null, "Cuaderno subido al servidor por primera vez.");
            }
            var copy = IsEmpty(local) || Same(local, remote) ? null : SaveLocalCopy(local);
            return new(await AdoptAsync(version, remote, cancellation), "Cuaderno sincronizado con el servidor.", copy);
        }
        if (version == state.Version)
        {
            if (state.Pending) await PushAsync(local, state, cancellation);
            return new(null, "Cuaderno sincronizado con el servidor.");
        }
        var saved = state.Pending ? SaveLocalCopy(local) : null;
        return new(await AdoptAsync(version, remote, cancellation),
            saved is null ? "Cuaderno actualizado con los cambios de otro equipo."
                : "Había cambios en este equipo y en otro: se usa el del servidor.", saved);
    }

    /// <summary>Tras guardar en el equipo. Si otro equipo guardó antes, lanza SyncConflictException.</summary>
    internal async Task PushAsync(Journal journal, CancellationToken cancellation) =>
        await PushAsync(journal, store.LoadSync() ?? new SyncState(-1, true, []), cancellation);

    /// <summary>Sube el cuaderno pisando lo que haya (al restaurar una copia, que es una decisión explícita).</summary>
    internal async Task ReplaceAsync(Journal journal, CancellationToken cancellation)
    {
        var (version, _) = await server.GetAsync(Area, cancellation);
        await PushAsync(journal, (store.LoadSync() ?? new SyncState(version, true, [])) with { Version = version }, cancellation);
    }

    /// <summary>
    /// Otro equipo guardó antes: se trae lo del servidor, se vuelven a aplicar encima los cambios hechos aquí y se sube.
    /// </summary>
    internal async Task<Journal> RebaseAsync(Func<Journal, Journal> reapply, CancellationToken cancellation)
    {
        var (version, remote) = await server.GetAsync(Area, cancellation);
        var adopted = await AdoptAsync(version, remote, cancellation);
        var merged = reapply(adopted);
        store.Save(merged);
        await PushAsync(merged, store.LoadSync()! with { Pending = true }, cancellation);
        return merged;
    }

    internal JournalStore Store => store;

    internal void MarkPending()
    {
        var state = store.LoadSync() ?? new SyncState(-1, true, []);
        store.SaveSync(state with { Pending = true });
    }

    private async Task PushAsync(Journal journal, SyncState state, CancellationToken cancellation)
    {
        if (state.Version < 0) throw new SyncConflictException(); // nunca se leyó el servidor: primero hay que traerlo
        var uploaded = new HashSet<Guid>(state.Uploaded);
        foreach (var id in JournalStore.Documents(journal).Where(id => !uploaded.Contains(id)))
        {
            await server.UploadAsync(Area, id, store.GetDocument(id), cancellation);
            uploaded.Add(id);
            store.SaveSync(state with { Uploaded = [.. uploaded], Pending = true });
        }
        var version = await server.PutAsync(Area, state.Version, journal, cancellation);
        var used = JournalStore.Documents(journal).ToHashSet();
        store.SaveSync(new SyncState(version, false, [.. uploaded.Where(used.Contains)]));
    }

    private async Task<Journal> AdoptAsync(long version, Journal remote, CancellationToken cancellation)
    {
        foreach (var id in JournalStore.Documents(remote).Where(id => !store.HasDocument(id)))
        {
            var bytes = await server.DownloadAsync(Area, id, cancellation);
            using var stream = new MemoryStream(bytes);
            store.Import(id, stream, bytes.Length);
        }
        store.Save(remote);
        store.SaveSync(new SyncState(version, false, [.. JournalStore.Documents(remote)]));
        return remote;
    }

    private static bool Same(Journal a, Journal b) =>
        JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    /// <summary>Un ZIP con lo que había en el equipo antes de traer lo del servidor, por si hacía falta.</summary>
    private string SaveLocalCopy(Journal local)
    {
        Directory.CreateDirectory(localCopies);
        var path = Path.Combine(localCopies, $"{AutoBackup.FileName(store.Area.Name)}-antes-de-sincronizar-{DateTime.Now:yyyy-MM-dd-HHmmss}.zip");
        store.ExportBackup(path, local);
        return path;
    }
}
