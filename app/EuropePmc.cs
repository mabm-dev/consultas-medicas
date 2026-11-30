using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Chron;

/// <summary>Un estudio con su resumen real, tal como lo publica Europe PMC (que incluye todo PubMed).</summary>
internal sealed record Study(string Title, string Authors, string Journal, string Year, string Kind, string Abstract, string Link)
{
    internal string Citation => string.Join(" · ", new[] { Authors, Journal, Year }.Where(part => part.Length > 0));

    /// <summary>El borrador para la IA: la cita y el resumen completo, para que explique el estudio y no lo invente.</summary>
    internal string Prompt(bool brief) =>
        (brief
            ? "Explícame este estudio en español sencillo. Dime qué investigaron, a quién estudiaron, qué encontraron y qué límites tiene."
            : "Analiza a fondo este estudio. Valora el diseño, el tamaño y tipo de muestra, los resultados con sus números, " +
              "el nivel de evidencia y los sesgos o límites. Di qué aporta a una persona con enfermedad inflamatoria intestinal y qué no.") +
        " El resumen original completo está abajo: no hace falta abrir el enlace." +
        $"\n\n{Title}\n{Citation}\nTipo: {Kind}\n{Link}\n\nResumen original:\n{Abstract}";
}

internal enum StudyFilter { All, Reviews, Trials }

internal sealed class EuropePmcClient(HttpClient http)
{
    private const string Endpoint = "https://www.ebi.ac.uk/europepmc/webservices/rest/search";
    internal const int MaxQuery = 300;

    internal static readonly EuropePmcClient Default = new(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    });

    internal static string Query(string terms, StudyFilter filter) => $"({terms.Trim()}) AND HAS_ABSTRACT:y" + filter switch
    {
        StudyFilter.Reviews => " AND (PUB_TYPE:\"review\" OR PUB_TYPE:\"systematic-review\" OR PUB_TYPE:\"meta-analysis\")",
        StudyFilter.Trials => " AND (PUB_TYPE:\"randomized controlled trial\" OR PUB_TYPE:\"clinical trial\")",
        _ => ""
    };

    internal async Task<(int Total, List<Study> Studies)> SearchAsync(string terms, StudyFilter filter, bool newest, CancellationToken cancellation)
    {
        var address = $"{Endpoint}?query={Uri.EscapeDataString(Query(terms, filter))}&format=json&resultType=core&pageSize=15" +
            (newest ? "&sort=" + Uri.EscapeDataString("P_PDATE_D desc") : "");
        using var response = await http.GetAsync(address, cancellation);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException("Europe PMC no pudo hacer la búsqueda. Prueba más tarde o con otros términos.");
        try
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            var root = body.RootElement;
            var total = root.TryGetProperty("hitCount", out var hits) && hits.TryGetInt32(out var count) ? count : 0;
            var studies = new List<Study>();
            if (root.TryGetProperty("resultList", out var list) && list.TryGetProperty("result", out var results) &&
                results.ValueKind == JsonValueKind.Array)
                foreach (var item in results.EnumerateArray())
                    if (Read(item) is { } study) studies.Add(study);
            return (total, studies);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Europe PMC devolvió una respuesta que la aplicación no pudo leer.");
        }
    }

    internal static Study? Read(JsonElement item)
    {
        var title = Plain(Get(item, "title"));
        var summary = Plain(Get(item, "abstractText"));
        if (title.Length == 0 || summary.Length == 0) return null;
        var journal = item.TryGetProperty("journalInfo", out var info) && info.TryGetProperty("journal", out var source)
            ? Get(source, "title") : Get(item, "bookOrReportDetails");
        var types = item.TryGetProperty("pubTypeList", out var typeList) && typeList.TryGetProperty("pubType", out var array) &&
            array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(t => t.GetString() ?? "").ToArray() : [];
        var pmid = Get(item, "pmid");
        var doi = Get(item, "doi");
        var link = pmid.Length > 0 ? $"https://pubmed.ncbi.nlm.nih.gov/{Uri.EscapeDataString(pmid)}/"
            : doi.Length > 0 ? $"https://doi.org/{doi}"
            : $"https://europepmc.org/article/{Uri.EscapeDataString(Get(item, "source"))}/{Uri.EscapeDataString(Get(item, "id"))}";
        return new Study(title, Shorten(Get(item, "authorString"), 160), Plain(journal), Get(item, "pubYear"), Kind(types), summary, link);
    }

    /// <summary>El tipo de estudio que más dice de su nivel de evidencia, en español.</summary>
    internal static string Kind(IReadOnlyCollection<string> types)
    {
        (string English, string Spanish)[] ranked =
        [
            ("Meta-Analysis", "Metaanálisis"), ("Systematic Review", "Revisión sistemática"),
            ("Randomized Controlled Trial", "Ensayo aleatorizado"), ("Clinical Trial", "Ensayo clínico"),
            ("Practice Guideline", "Guía clínica"), ("Guideline", "Guía clínica"), ("Review", "Revisión"),
            ("Observational Study", "Estudio observacional"), ("Comparative Study", "Estudio comparativo"),
            ("Case Reports", "Caso clínico"), ("Preprint", "Preprint (sin revisión por pares)")
        ];
        foreach (var (english, spanish) in ranked)
            if (types.Any(t => t.Equals(english, StringComparison.OrdinalIgnoreCase))) return spanish;
        return "Artículo";
    }

    private static string Get(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim() : "";

    private static string Plain(string html)
    {
        var text = Regex.Replace(html, "<h4>(.*?)</h4>", "\n$1: ", RegexOptions.IgnoreCase);
        // Solo etiquetas reales (letra tras «<», sin otro «<» dentro): los resúmenes traen «P<0.017» o «<41.2 g/L»,
        // y un «<[^>]+>» se comía todo el texto hasta la siguiente etiqueta.
        text = Regex.Replace(text, "</?[A-Za-z][A-Za-z0-9]*(\\s[^<>]*)?/?>", "");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "[ \t]+", " ");
        return Regex.Replace(text, "\n{2,}", "\n").Trim();
    }

    private static string Shorten(string text, int count) => text.Length <= count ? text : text[..count].TrimEnd(' ', ',') + "…";
}
