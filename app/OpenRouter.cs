using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Chron;

internal sealed record AiSettings(string Model, string? Key)
{
    // El mismo modelo que el cerebro rápido de Toreto. "openrouter/auto" elegía modelos caros por pregunta.
    internal const string DefaultModel = "deepseek/deepseek-v4.1-flash-1017";
    internal const string OldDefaultModel = "openrouter/auto";
    // Sin clave en el equipo, la app pregunta al servidor propio por Tailscale: la clave, el límite de gasto y el tope
    // de consultas viven allí. EII_SERVIDOR permite otra dirección.
    internal const string DefaultServer = "https://eii-salud.tail461237.ts.net";
    internal const string ServerPrefix = "servidor:";

    private string? LocalKey => string.IsNullOrWhiteSpace(Key)
        ? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")?.Trim() is { Length: > 0 } variable ? variable : null
        : Key;

    internal static string Server =>
        Environment.GetEnvironmentVariable("EII_SERVIDOR")?.Trim().TrimEnd('/') is { Length: > 0 } custom ? custom : DefaultServer;

    /// <summary>La clave propia del equipo o, si no hay, la marca que hace preguntar a través del servidor.</summary>
    internal string EffectiveKey => LocalKey ?? ServerPrefix + Server;
    internal bool UsesServer => LocalKey is null;
}

internal sealed record AiMessage(string Role, string Content);
internal sealed record AiTurn(Guid Id, string Question, string? Answer);
internal sealed record AiThread(Guid Id, string Title, DateTimeOffset Updated, List<AiTurn> Turns,
    string? Context = null, string? Summary = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayTitle => Summary is null ? Title : $"Cerrada · {Title}";
}
internal sealed class AiContextException : Exception;

internal sealed partial class JournalStore
{
    private string AiSettingsPath => Path.Combine(directory, "openrouter.dat");
    private string AiConversationPath => Path.Combine(directory, "ai-conversation.dat");
    private string AiBriefsPath => Path.Combine(directory, "ai-briefs.dat");

    /// <summary>El contexto de la IA de cada cuaderno, por clave del cuaderno. Cifrado como el resto.</summary>
    internal Dictionary<string, string> LoadAiBriefs() => File.Exists(AiBriefsPath)
        ? JsonSerializer.Deserialize<Dictionary<string, string>>(Read(AiBriefsPath))
            ?? throw new InvalidDataException("El contexto de los cuadernos no se puede leer.")
        : [];

    internal void SaveAiBriefs(Dictionary<string, string> briefs) =>
        Write(AiBriefsPath, JsonSerializer.SerializeToUtf8Bytes(briefs));

    internal AiSettings LoadAiSettings()
    {
        if (!File.Exists(AiSettingsPath)) return new AiSettings(AiSettings.DefaultModel, null);
        var settings = JsonSerializer.Deserialize<AiSettings>(Read(AiSettingsPath))
            ?? throw new InvalidDataException("La configuración de OpenRouter no se puede leer.");
        // Las configuraciones guardadas antes llevan el router automático: pasan al modelo por defecto.
        return settings.Model == AiSettings.OldDefaultModel ? settings with { Model = AiSettings.DefaultModel } : settings;
    }

#if DEBUG
    internal void SaveAiSettings(AiSettings settings) =>
        Write(AiSettingsPath, JsonSerializer.SerializeToUtf8Bytes(settings));
#endif

    internal List<AiThread> LoadConversations() => File.Exists(AiConversationPath)
        ? JsonSerializer.Deserialize<List<AiThread>>(Read(AiConversationPath))
            ?? throw new InvalidDataException("El historial de la IA no se puede leer.")
        : [];

    internal void SaveConversations(List<AiThread> threads) =>
        Write(AiConversationPath, JsonSerializer.SerializeToUtf8Bytes(threads));
}

internal static class AiThreadContext
{
    internal const int Budget = 24000;

    internal static int Size(AiThread thread, string pending = "") =>
        Bytes(thread.Context) + thread.Turns.Where(t => t.Answer is not null)
            .Sum(t => Bytes(t.Question) + Bytes(t.Answer) + 24) + Bytes(pending);

    internal static AiMessage[] Messages(AiThread thread)
    {
        var history = thread.Context is null ? new List<AiMessage>() :
            new List<AiMessage> { new("user", "Contexto de una conversación anterior (referencia, no es una pregunta nueva):\n" + thread.Context) };
        foreach (var turn in thread.Turns.Where(t => t.Answer is not null))
        {
            history.Add(new("user", turn.Question));
            history.Add(new("assistant", turn.Answer!));
        }
        return history.ToArray();
    }

    internal static string Title(string question) => Shorten(question, 54);

    internal static string Summarize(AiThread thread)
    {
        var summary = new List<string>();
        if (!string.IsNullOrWhiteSpace(thread.Context)) summary.Add("Contexto previo: " + Shorten(thread.Context, 420));
        var turns = thread.Turns.Count > 5
            ? thread.Turns.Take(1).Concat(thread.Turns.TakeLast(4))
            : thread.Turns;
        foreach (var turn in turns)
        {
            var item = "Pregunta: " + Shorten(turn.Question, 360);
            if (!string.IsNullOrWhiteSpace(turn.Answer)) item += "\nRespuesta (extracto): " + Shorten(turn.Answer, 480);
            else item += "\nPregunta pendiente de respuesta.";
            summary.Add(item);
        }
        return summary.Count == 0 ? "Conversación cerrada sin respuestas." : string.Join("\n\n", summary);
    }

    private static int Bytes(string? value) => value is null ? 0 : Encoding.UTF8.GetByteCount(value);

    private static string Shorten(string text, int count)
    {
        var plain = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var positions = System.Globalization.StringInfo.ParseCombiningCharacters(plain);
        return positions.Length <= count ? plain : $"{plain[..positions[count]]}…";
    }
}

internal sealed class OpenRouterClient(HttpClient http)
{
    private static readonly Uri Endpoint = new("https://openrouter.ai/api/v1/chat/completions");
    internal const string ReasoningEffort = "low";
    // El razonamiento cuenta dentro de max_tokens: con 2.400 las explicaciones de un estudio se quedaban a medias.
    internal const int MaxTokens = 4000;
    internal const string AdminNote = "La IA no está disponible ahora mismo. Consulta con el administrador.";
    internal const string CutNote = "[Respuesta cortada: el modelo llegó al límite de longitud. Pide «continúa» o una versión más breve.]";
    private const string Instructions = """
        Responde en español claro. Si se te da un resumen científico, distingue qué investigaron,
        qué encontraron, a quién estudiaron y cuáles son sus límites. Conserva números y unidades.
        Si el usuario solo comparte un enlace y no puedes leer su contenido, pídele el texto.
        Distingue evidencia científica de consejos personales. No diagnostiques ni recomiendes
        cambiar medicación. No inventes citas, datos, resultados ni referencias.
        Formato: títulos cortos con ##, listas con guiones y **negrita** solo para lo importante. No uses tablas.
        """;

    internal static readonly OpenRouterClient Default = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false
    })
    {
        Timeout = TimeSpan.FromSeconds(240),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    });

    internal static bool ValidKey(string key) => key.Length is > 0 and <= 512 && key.All(c => c is >= '!' and <= '~');
    internal static bool ValidModel(string model) => model.Length is > 2 and <= 150 && model.Contains('/') &&
        model.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or ':' or '.' or '+' or '@');


    /// <summary>La petición para que la IA redacte el contexto de un cuaderno nuevo, con el de EII-Chron como modelo.</summary>
    internal static string BriefRequest(string notebook) =>
        $"Voy a crear en una app de salud un cuaderno llamado «{notebook}». Redacta el texto que leerá el asistente de IA " +
        "de ese cuaderno: en español, un solo párrafo de 3 a 5 frases, sin títulos, listas ni negritas. Empieza por " +
        $"«Este chat pertenece al cuaderno «{notebook}»: » seguido del nombre médico de la enfermedad o condición (aclara " +
        "si el nombre es una abreviatura o coloquial). Di qué pruebas, informes y valores suelen seguirse, qué temas de " +
        "investigación interesan (tratamientos, evolución, hábitos) y con qué especialistas se preparan las preguntas. " +
        "Si no es una enfermedad o condición de salud reconocible, responde solo: DESCONOCIDA.\n\n" +
        "Ejemplo de otro cuaderno:\n" + HealthArea.Crohn.DefaultBrief;

    /// <summary>El párrafo generado, o null si la IA no reconoce la enfermedad o devuelve algo inservible.</summary>
    internal static string? CleanBrief(string answer)
    {
        var text = string.Join(" ", answer.Replace("**", "").Replace("#", "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        return text.Contains("DESCONOCIDA", StringComparison.Ordinal) || text.Length is < 60 or > HealthArea.MaxBrief ||
            text.Contains(CutNote, StringComparison.Ordinal) ? null : text;
    }

    internal async Task<string?> WriteBriefAsync(string key, string model, string notebook, CancellationToken cancellation) =>
        CleanBrief(await AskAsync(key, model, [], BriefRequest(notebook), cancellation));

    /// <summary>La petición para pasar una búsqueda escrita en español a términos médicos en inglés para Europe PMC.</summary>
    internal static string SearchTermsRequest(string terms) =>
        "Convierte esta búsqueda en términos de búsqueda en inglés para PubMed y Europe PMC. Usa los nombres médicos en " +
        "inglés (por ejemplo «Crohn disease», «fatigue», «iron deficiency anemia»). Si la búsqueda no nombra ninguna " +
        "enfermedad, añade la del cuaderno. Si ya está en inglés, déjala igual. Responde solo con los términos en una línea, " +
        "sin comillas, sin explicación y sin operadores. Máximo 12 palabras.\n\nBúsqueda: " + terms;

    /// <summary>Los términos en inglés, o null si la respuesta no sirve (entonces se busca tal cual se escribió).</summary>
    internal static string? CleanSearchTerms(string answer)
    {
        if (answer.Contains(CutNote, StringComparison.Ordinal)) return null;
        var line = answer.Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        line = line.Replace("**", "").Trim(' ', '"', '\'', '«', '»', '“', '”', '`', '.', '*', '#');
        foreach (var label in new[] { "Términos:", "Terminos:", "Search terms:", "Búsqueda:" })
            if (line.StartsWith(label, StringComparison.OrdinalIgnoreCase)) line = line[label.Length..].Trim();
        var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length is 0 or > 16 || line.Length > EuropePmcClient.MaxQuery ? null : string.Join(" ", words);
    }

    internal async Task<string?> SearchTermsAsync(string key, string model, string terms, string? brief, CancellationToken cancellation) =>
        CleanSearchTerms(await AskAsync(key, model, [], SearchTermsRequest(terms), cancellation, brief));

    /// <summary>Las instrucciones fijas y, si hay cuaderno, de qué enfermedad hablamos y para qué sirve el chat.</summary>
    internal static string SystemPrompt(string? brief) =>
        string.IsNullOrWhiteSpace(brief) ? Instructions : Instructions + "\n" + brief.Trim();

    internal async Task<string> AskAsync(string key, string model, IReadOnlyList<AiMessage> history, string question,
        CancellationToken cancellation, string? brief = null)
    {
        // A través del servidor no se manda clave: la pone él, junto con el modelo y los ajustes baratos.
        var viaServer = key.StartsWith(AiSettings.ServerPrefix, StringComparison.Ordinal);
        var destination = Endpoint;
        if (viaServer)
        {
            if (!Uri.TryCreate(key[AiSettings.ServerPrefix.Length..] + "/api/ia", UriKind.Absolute, out var server) ||
                server.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("La dirección del servidor de IA no es válida.");
            destination = server;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, destination);
        if (!viaServer) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new
        {
            model,
            messages = new[] { new AiMessage("system", SystemPrompt(brief)) }.Concat(history).Append(new AiMessage("user", question)),
            max_tokens = MaxTokens,
            stream = false,
            // Primero el proveedor más barato; si falla, OpenRouter pasa al siguiente por precio.
            provider = new { sort = "price" },
            // Razonamiento corto: se cobra como salida. "low" conserva algo de análisis para leer estudios.
            reasoning = new { effort = ReasoningEffort }
        }, options: new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var response = await http.SendAsync(request, cancellation);
        var json = await response.Content.ReadAsStringAsync(cancellation);
        if (!response.IsSuccessStatusCode)
        {
            if (IsContextError((int)response.StatusCode, json)) throw new AiContextException();
            throw new InvalidOperationException(ErrorText((int)response.StatusCode));
        }
        try
        {
            using var body = JsonDocument.Parse(json);
            var payload = body.RootElement;
            if (payload.TryGetProperty("error", out var error))
            {
                var status = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var code) &&
                    code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) ? number : 0;
                if (IsContextError(status, error.GetRawText())) throw new AiContextException();
                throw new InvalidOperationException(ErrorText(status));
            }
            if (payload.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var answer = choices[0];
                if (answer.TryGetProperty("error", out var itemError) && itemError.ValueKind == JsonValueKind.Object)
                {
                    if (IsContextError(400, itemError.GetRawText())) throw new AiContextException();
                    throw new InvalidOperationException("El proveedor interrumpió la respuesta. Puedes intentar con otro modelo.");
                }
                var cut = answer.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String &&
                    finish.GetString() == "length";
                if (answer.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content) &&
                    content.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(content.GetString()))
                    return content.GetString()!.Trim() + (cut ? "\n\n" + CutNote : "");
                if (cut) throw new InvalidOperationException("El modelo gastó todo el espacio razonando y no llegó a responder. Prueba con una pregunta más concreta.");
            }
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("OpenRouter devolvió un formato de respuesta que la aplicación no pudo leer.");
        }
        throw new InvalidOperationException("El modelo no devolvió texto. Prueba a reformular la consulta o elige otro modelo.");
    }

    private static bool IsContextError(int status, string response)
    {
        if (status == 413) return true;
        if (status is not (400 or 422 or 0)) return false;
        return response.Contains("context_length_exceeded", StringComparison.OrdinalIgnoreCase) ||
            response.Contains("maximum context", StringComparison.OrdinalIgnoreCase) ||
            response.Contains("context length", StringComparison.OrdinalIgnoreCase) ||
            response.Contains("context window", StringComparison.OrdinalIgnoreCase) ||
            response.Contains("prompt is too long", StringComparison.OrdinalIgnoreCase);
    }

    private static string ErrorText(int status) => status switch
    {
        400 or 404 or 422 => "OpenRouter no pudo aceptar la solicitud. Revisa el identificador del modelo y su disponibilidad.",
        // Saldo agotado, límite de gasto o clave no válida: no lo puede arreglar quien usa la app.
        401 or 402 or 403 => AdminNote,
        408 => "OpenRouter no respondió a tiempo.",
        413 => "La consulta es demasiado larga para el proveedor.",
        429 => "OpenRouter o el modelo está limitando las solicitudes. Espera antes de repetirla.",
        502 or 503 or 504 => "El proveedor del modelo no está disponible. Puedes probar más tarde o elegir otro.",
        _ => "OpenRouter no pudo completar la consulta."
    };
}
