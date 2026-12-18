#if DEBUG
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chron;

/// <summary>
/// Pruebas de la sincronización con el cuaderno del servidor: dos equipos (dos carpetas) contra el mismo servidor.
/// Verify.Run las pasa contra un servidor falso en memoria; «--verify-sync URL» contra el servidor real (web/demo_local.py).
/// </summary>
internal static class VerifySync
{
    internal static void Run(string? url = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"eii-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using var http = url is null ? new HttpClient(new FakeServer()) : new HttpClient();
            var server = new NotebookServer(http, url ?? "https://servidor.prueba");
            Scenario(server, directory);
            if (url != null)
            {
                var area = HealthArea.Custom("Migraña de prueba");
                var areas = LibraryServer.Areas(url, [area]).GetAwaiter().GetResult();
                if (areas.All(x => x.Key != area.Key)) throw new Exception("Custom area mismatch");
                var empty = new ChatCheckpoint(-1, [], []);
                var thread = new AiThread(Guid.NewGuid(), "Prueba", DateTimeOffset.UtcNow,
                    [new(Guid.NewGuid(), "Pregunta", "Respuesta")], "Contexto", "Resumen");
                LibraryServer.Exchange(url, area.Key, empty, [thread]).GetAwaiter().GetResult();
                var other = LibraryServer.Exchange(url, area.Key, empty, []).GetAwaiter().GetResult();
                var copy = other.Threads!.Single(x => x.Id == thread.Id);
                if (copy.Turns.Single() != thread.Turns.Single() || copy.Summary != thread.Summary)
                    throw new Exception("Chat did not round-trip");
                empty.Deleted.Add(thread.Id);
                var result = LibraryServer.Exchange(url, area.Key, empty, []).GetAwaiter().GetResult();
                if (result.Threads!.Any(x => x.Id == thread.Id)) throw new Exception("Chat not removed");
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void Scenario(NotebookServer server, string directory)
    {
        var area = HealthArea.Lung;
        JournalStore Pc(string name) => new JournalStore(Path.Combine(directory, name)).ForArea(area);
        NotebookSync Sync(JournalStore store) => new(server, store, Path.Combine(directory, "copias"));
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException("Sync: " + what); }

        // Equipo A: tiene datos (un resultado y un informe en PDF) y el servidor está vacío.
        var a = Pc("a");
        var pdf = MakePdfBytes();
        var report = new Report(Guid.NewGuid(), new(2026, 11, 18), "Espirometría", "Espirometría", ".pdf", "Notas");
        a.Import(report.Id, new MemoryStream(pdf), pdf.Length);
        var journalA = new Journal
        {
            Reports = [report],
            Readings = [new(Guid.NewGuid(), new(2026, 11, 18), "FEV1", 1.85m, "L", "", report.Id, 1, Method: "Espirometría")],
            Consultation = "Preguntar por el inhalador",
            Daily = [new(Guid.NewGuid(), new(2026, 11, 30), 4, 3, false, 6, null, "Tos por la noche")],
            Medications = [new(Guid.NewGuid(), "Tiotropio", "2,5 µg", "dos inhalaciones", ["08:00"], new(2026, 1, 1), null, true, "")]
        };
        a.Save(journalA);

        // Un equipo que dice «No» no sube nada.
        var declined = Sync(a).PullAsync(journalA, () => false, default).GetAwaiter().GetResult();
        Check(declined.Declined && a.LoadSync() is null && server.GetAsync(area.Key, default).GetAwaiter().GetResult().Journal.Readings.Count == 0,
            "declining the first upload still uploaded");
        var asked = 0;
        var first = Sync(a).PullAsync(journalA, () => { asked++; return true; }, default).GetAwaiter().GetResult();
        var (version, remote) = server.GetAsync(area.Key, default).GetAwaiter().GetResult();
        Check(asked == 1 && first.Adopted is null && version >= 1 && remote.Readings.Single().Value == 1.85m &&
              remote.Readings[0].Method == "Espirometría" && remote.Reports.Single().Id == report.Id && remote.Consultation == journalA.Consultation &&
              remote.Daily.Single() == journalA.Daily[0] && remote.Medications.Single().Times!.SequenceEqual(["08:00"]) &&
              remote.Medications[0] with { Times = null } == journalA.Medications[0] with { Times = null },
            "the first upload did not reach the server intact");
        Check(server.DownloadAsync(area.Key, report.Id, default).GetAwaiter().GetResult().SequenceEqual(pdf), "the PDF was not uploaded");

        // Equipo B, vacío: al abrir se trae el cuaderno y el PDF, sin preguntar.
        var b = Pc("b");
        var pulled = Sync(b).PullAsync(b.Load(), () => throw new InvalidOperationException("Sync: asked without local data"), default)
            .GetAwaiter().GetResult();
        Check(pulled.Adopted is { } adopted && adopted.Readings.Count == 1 && b.GetDocument(report.Id).SequenceEqual(pdf) &&
              b.Load().Consultation == journalA.Consultation, "the second computer did not get the notebook");

        // B apunta un síntoma y lo sube.
        var journalB = b.Load();
        journalB.Timeline.Add(new(Guid.NewGuid(), new(2026, 11, 20), "Síntomas", "Ahogo al subir escaleras", ""));
        b.Save(journalB);
        Sync(b).PushAsync(journalB, default).GetAwaiter().GetResult();

        // A, sin saberlo, apunta otro resultado: su versión es vieja → conflicto → se rehace encima de lo de B.
        var reading = new Reading(Guid.NewGuid(), new(2026, 11, 21), "Saturación", 94, "%", "", null, null);
        journalA = a.Load();
        journalA.Readings.Add(reading);
        a.Save(journalA);
        var conflict = false;
        try { Sync(a).PushAsync(journalA, default).GetAwaiter().GetResult(); }
        catch (SyncConflictException) { conflict = true; }
        Check(conflict, "a stale save was not detected");
        var merged = Sync(a).RebaseAsync(fresh => { fresh.Readings.Add(reading); return fresh; }, default).GetAwaiter().GetResult();
        (_, remote) = server.GetAsync(area.Key, default).GetAwaiter().GetResult();
        Check(merged.Timeline.Count == 1 && remote.Timeline.Count == 1 && remote.Readings.Count == 2 && a.LoadSync()!.Pending == false,
            "the rebase lost the other computer's change or this one");

        // B cambia algo sin conexión (pendiente) mientras A sube otra cosa: al abrir, gana el servidor y B guarda un ZIP.
        journalB = b.Load();
        journalB.Consultation = "Cambio de B sin conexion";
        b.Save(journalB);
        Sync(b).MarkPending();
        journalA = a.Load();
        journalA.Consultation = "Cambio de A";
        a.Save(journalA);
        Sync(a).PushAsync(journalA, default).GetAwaiter().GetResult();
        var reopened = Sync(b).PullAsync(b.Load(), () => true, default).GetAwaiter().GetResult();
        Check(reopened.Adopted?.Consultation == "Cambio de A" && reopened.LocalCopy is { } zip && File.Exists(zip) &&
              ZipHas(zip, "Cambio de B sin conexion"), "a two-sided change did not keep the local copy");

        // Un cambio pendiente sin cambios en el servidor se sube al abrir.
        journalB = b.Load();
        journalB.Consultation = "Pendiente de B";
        b.Save(journalB);
        Sync(b).MarkPending();
        Sync(b).PullAsync(b.Load(), () => true, default).GetAwaiter().GetResult();
        Check(server.GetAsync(area.Key, default).GetAwaiter().GetResult().Journal.Consultation == "Pendiente de B" && !b.LoadSync()!.Pending,
            "a pending change was not uploaded on open");

        // Restaurar una copia pisa el servidor aunque su versión fuese otra.
        var restored = new Journal { Consultation = "Copia restaurada" };
        Sync(a).ReplaceAsync(restored, default).GetAwaiter().GetResult();
        Check(server.GetAsync(area.Key, default).GetAwaiter().GetResult().Journal.Consultation == "Copia restaurada", "a restore did not replace the server");

        Check(NotebookServer.ContentType(pdf) == "application/pdf" && NotebookServer.ContentType([0xFF, 0xD8, 0xFF, 0xE0]) == "image/jpeg" &&
              NotebookServer.ContentType([0x89, 0x50, 0x4E, 0x47, 1]) == "image/png" && NotebookServer.ContentType([1, 2, 3]) is null,
            "document types are detected wrongly");
        Check(NotebookSync.IsEmpty(new Journal { Topics = ReferenceMaterial.Topics() }) && !NotebookSync.IsEmpty(new Journal { Consultation = "x" }),
            "the sample research topics count as data");
        Check(!NotebookSync.IsEmpty(new Journal { Daily = [new(Guid.NewGuid(), new(2026, 1, 1), 1, null, null, null, null, null)] }),
            "a diary entry did not count as data");
        // El resumen del diario para Mi consulta: solo las últimas 4 semanas.
        var today = new DateOnly(2026, 12, 1);
        var summary = MainWindow.DailySummary([
            new(Guid.NewGuid(), today, 6, 5, true, 7, 3, "Mal día"), new(Guid.NewGuid(), today.AddDays(-3), 2, 2, false, 3, 7, null),
            new(Guid.NewGuid(), today.AddDays(-40), 10, 20, true, 10, 0, "Antiguo")], today);
        Check(summary is { Kind: "Diario de síntomas" } && summary.Label.Contains("2 días apuntados") &&
              summary.Detail.Contains("dolor medio 4/10 (máximo 6)") && summary.Detail.Contains("3,5 deposiciones") &&
              summary.Detail.Contains("1 días con sangre") && summary.Detail.Contains("Mal día") && !summary.Detail.Contains("Antiguo") &&
              MainWindow.DailySummary([], today) is null, "the diary summary is wrong: " + summary?.Detail);
    }

    private static bool ZipHas(string zip, string text)
    {
        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry("eii-chron.json")!.Open());
        return reader.ReadToEnd().Contains(text);
    }

    private static byte[] MakePdfBytes() => Encoding.ASCII.GetBytes("%PDF-1.4\n% prueba de sincronización\n" + new string('x', 300));

    /// <summary>El servidor de web/cuaderno.py en memoria: versiones, 409 por versión vieja o documento sin subir.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        private readonly Dictionary<string, (long Version, string Journal)> notebooks = new();
        private readonly Dictionary<string, (string Type, byte[] Bytes)> documents = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/api/cuaderno" && request.Method == HttpMethod.Get)
            {
                var (version, journal) = notebooks.GetValueOrDefault(query["area"]!, (0, """{"Readings":[],"Reports":[],"Topics":[],"Timeline":[],"Consultation":""}"""));
                return Json(HttpStatusCode.OK, $$"""{"version":{{version}},"cuaderno":{{journal}}}""");
            }
            if (path == "/api/cuaderno")
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                var area = (string)body["area"]!;
                var version = (long)body["version"]!;
                var current = notebooks.GetValueOrDefault(area, (0, ""));
                if (current.Item1 != version) return Json(HttpStatusCode.Conflict, """{"error":"El cuaderno ha cambiado desde otro equipo."}""");
                var journal = body["cuaderno"]!.ToJsonString();
                var parsed = JsonSerializer.Deserialize<Journal>(journal)!;
                if (JournalStore.Documents(parsed).Any(id => !documents.ContainsKey($"{area}/{id:D}")))
                    return Json(HttpStatusCode.Conflict, """{"error":"Falta subir algún documento del informe."}""");
                notebooks[area] = (version + 1, journal);
                return Json(HttpStatusCode.OK, $$"""{"version":{{version + 1}}}""");
            }
            if (path == "/api/documento" && request.Method == HttpMethod.Get)
            {
                if (!documents.TryGetValue($"{query["area"]}/{query["id"]}", out var document)) return Json(HttpStatusCode.NotFound, """{"error":"No existe."}""");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(document.Bytes) };
            }
            if (path == "/api/documento")
            {
                documents[$"{query["area"]}/{query["id"]}"] = (request.Content!.Headers.ContentType!.MediaType!,
                    await request.Content.ReadAsByteArrayAsync(cancellationToken));
                return Json(HttpStatusCode.OK, """{"ok":true}""");
            }
            return Json(HttpStatusCode.NotFound, """{"error":"No existe."}""");
        }

        private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
            new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
#endif
