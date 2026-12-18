using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace Chron;

internal sealed record ChatCheckpoint(long Version, Dictionary<Guid, DateTimeOffset> Seen, HashSet<Guid> Deleted);
internal sealed record ChatResponse(long Version, List<AiThread>? Threads, List<Guid>? Deleted);

internal sealed partial class JournalStore
{
    private string ChatStatePath => Path.Combine(directory, "chat-sync.dat");
    internal ChatCheckpoint ChatState() => File.Exists(ChatStatePath)
        ? JsonSerializer.Deserialize<ChatCheckpoint>(Read(ChatStatePath)) ?? throw new InvalidDataException()
        : new(-1, [], []);
    internal void RememberChats(ChatCheckpoint state) =>
        Write(ChatStatePath, JsonSerializer.SerializeToUtf8Bytes(state));

    internal void DeleteChat(Guid id, List<AiThread> remaining)
    {
        var state = ChatState();
        state.Deleted.Add(id);
        RememberChats(state);
        SaveConversations(remaining);
    }
}

internal static class LibraryServer
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 40 * 1024 * 1024 };

    private static async Task<T> Post<T>(string url, string path, object payload)
    {
        var endpoint = new Uri(url + path);
        if (!endpoint.IsLoopback && endpoint.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("La sincronización requiere HTTPS.");
        // Preserve the Windows field names, and send Content-Length to the Python server.
        using var body = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
        body.Headers.ContentType = new("application/json");
        using var reply = await Client.PostAsync(endpoint, body);
        reply.EnsureSuccessStatusCode();
        return await reply.Content.ReadFromJsonAsync<T>() ?? throw new InvalidDataException();
    }

    internal static async Task<List<HealthArea>> Areas(string url, IEnumerable<HealthArea> local)
    {
        var names = local.Select(a => a.Name).ToArray();
        var catalog = await Post<Dictionary<string, string>>(url, "/api/areas", new { names });
        return catalog.Select(pair =>
        {
            var area = HealthArea.Custom(HealthArea.NormalizeName(pair.Value));
            if (!HealthArea.ValidName(area.Name) || area.Key != pair.Key) throw new InvalidDataException();
            return area;
        }).ToList();
    }

    internal static Task<ChatResponse> Exchange(string url, string area, ChatCheckpoint state, List<AiThread> local)
    {
        var threads = local.Where(t => (t.Turns.Count > 0 || t.Context != null) &&
            state.Seen.GetValueOrDefault(t.Id) != t.Updated && !state.Deleted.Contains(t.Id)).ToList();
        var missing = state.Seen.Keys.Except(local.Select(t => t.Id)).Any();
        return Post<ChatResponse>(url, "/api/chats", new { area, threads, deleted = state.Deleted,
            version = missing ? -1 : state.Version });
    }
}

internal sealed partial class MainWindow
{
    private readonly SemaphoreSlim libraryGate = new(1, 1);
    private readonly HashSet<string> registered = [];

    private async Task RegisterArea(HealthArea area)
    {
        if (registered.Contains(area.Key)) return;
        var areas = await LibraryServer.Areas(AiSettings.Server, [area]);
        if (!areas.Any(a => a.Key == area.Key)) throw new InvalidDataException();
        registered.Add(area.Key);
    }

    private async Task SyncLibrary()
    {
        if (customAreas is null || !ServerNotebook(HealthArea.Crohn)) return;
        await libraryGate.WaitAsync();
        try
        {
            var remote = await LibraryServer.Areas(AiSettings.Server, customAreas);
            foreach (var item in remote) registered.Add(item.Key);
            var merged = customAreas.Concat(remote).DistinctBy(a => a.Key).ToList();
            if (merged.Count != customAreas.Count) rootStore.SaveCustomAreas(merged);
            var refresh = merged.Count != customAreas.Count || customAreaError != null;
            customAreas = merged;
            customAreaError = null;
            if (refresh && activeArea is null) RenderHome();
            foreach (var area in HealthArea.All.Concat(merged)) _ = SyncChats(ConversationFor(area));
        }
        catch (Exception)
        {
            customAreaError = "Enfermedades pendientes de sincronizar. Vuelve a abrir Inicio para reintentar.";
            if (activeArea is null) RenderHome();
        }
        finally { libraryGate.Release(); }
    }

    private async Task SyncChats(AiConversation current)
    {
        if (!current.Available || !ServerNotebook(current.Area)) return;
        await current.Gate.WaitAsync();
        const string pending = "Historial pendiente de sincronizar. Se reintentará al abrir el cuaderno.";
        try
        {
            if (ReferenceEquals(requesting, current)) return;
            if (current.Area.NeedsGeneratedBrief) await RegisterArea(current.Area);
            var before = current.Threads;
            var storage = current.Storage;
            var reply = await LibraryServer.Exchange(AiSettings.Server, current.Area.Key, storage.ChatState(), before);
            // Another save or request took place while the server was answering. Its queued exchange will merge it.
            if (before != current.Threads || ReferenceEquals(requesting, current)) return;
            if (reply.Threads is { } incoming)
            {
                var old = current.Thread;
                bool initial = old.Turns.Count == 0 && old.Context == null && current.Draft.Length == 0 &&
                    incoming.Count > 0 && before.Count == 1;
                var all = incoming.ToList();
                all.AddRange(before.Where(t => !initial && t.Turns.Count == 0 && t.Context == null &&
                    !incoming.Any(r => r.Id == t.Id) && reply.Deleted?.Contains(t.Id) != true));
                if (all.Count == 0) all.Add(EmptyThread());
                storage.SaveConversations(all);
                storage.RememberChats(new(reply.Version, incoming.ToDictionary(t => t.Id, t => t.Updated), []));
                current.Threads = all;
                if (!all.Any(t => t.Id == current.Selected))
                    current.Selected = (incoming.Count > 0 ? incoming : all).MaxBy(t => t.Updated)!.Id;
            }
            if (current.Status == pending) current.Status = "";
        }
        catch (Exception) { current.Status = pending; }
        finally { current.Gate.Release(); }
        if (ReferenceEquals(current, chat)) updateAiPanel?.Invoke(true);
    }
}
