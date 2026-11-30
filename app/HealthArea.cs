using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Chron;

internal sealed record HealthArea(string Key, string Name, string Description, string Label, string Color,
    string Icon, string[] ReportKinds)
{
    internal static readonly HealthArea Hearing = new("hipoacusia", "Hipoacusia",
        "Audiometrías, informes de audición y preguntas para tus consultas.", "Audición", "#365C9A",
        "\uE767", ["Audiometría", "Timpanometría", "Logoaudiometría", "Informe de audición", "Analítica", "Otro"]);

    internal static readonly HealthArea Lung = new("epoc", "EPOC",
        "Pruebas respiratorias, informes y seguimiento de tus consultas.", "Respiración", "#7D5735",
        "\uE9D9", ["Espirometría", "Oximetría", "Gasometría", "Prueba de marcha", "Radiografía", "Analítica", "Otro"]);

    internal static readonly HealthArea Crohn = new("eii-chron", "EII-Chron",
        "Informes y comparativas de Crohn, con tu biblioteca y las fichas de investigación.", "Enfermedad de Crohn", "#17674F",
        "\uE8A5", ["Analítica", "Colonoscopia", "Biopsia", "Ecografía", "Resonancia", "Otro"]);

    internal static readonly HealthArea[] All = [Hearing, Lung, Crohn];

    internal static string NormalizeName(string name) =>
        string.Join(" ", name.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static bool ValidName(string name) => name.Length is > 0 and <= 60 &&
        !name.Any(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character)) &&
        name.Any(char.IsLetterOrDigit);

    internal static HealthArea Custom(string normalizedName)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedName.ToUpperInvariant())));
        return new("custom-" + hash[..32].ToLowerInvariant(), normalizedName,
            "Informes, consultas y seguimiento personal.", "Seguimiento personal", "#536985",
            "\uE8A5", ["Informe", "Analítica", "Prueba", "Imagen", "Otro"]);
    }

    internal const string OtherDiseaseNote =
        " Si la pregunta es sobre otra enfermedad, respóndela igualmente y sugiere usar el cuaderno que corresponda.";
    internal const int MaxBrief = 2000;

    /// <summary>Lo que la IA necesita saber de este cuaderno: de qué enfermedad hablamos y para qué sirve el chat.</summary>
    internal string AiBrief => DefaultBrief + OtherDiseaseNote;

    /// <summary>El contexto guardado para este cuaderno (generado por la IA o corregido a mano) o, si no hay, el de serie.</summary>
    internal string AiBriefFrom(string? stored) =>
        string.IsNullOrWhiteSpace(stored) ? AiBrief : stored.Trim() + OtherDiseaseNote;

    /// <summary>Los tres cuadernos de la app lo traen escrito; los propios necesitan generarlo con su nombre.</summary>
    internal bool NeedsGeneratedBrief => Key.StartsWith("custom-", StringComparison.Ordinal);

    internal string DefaultBrief => Key switch
    {
        "hipoacusia" =>
            "Este chat pertenece al cuaderno de Hipoacusia: pérdida de audición. Sirve para entender audiometrías " +
            "(umbrales en dB por frecuencia), timpanometrías, logoaudiometrías e informes de audición; para leer estudios " +
            "científicos sobre causas, evolución, audífonos, implantes y protección auditiva; y para preparar preguntas " +
            "para otorrinolaringología o audiología.",
        "epoc" =>
            "Este chat pertenece al cuaderno de EPOC: enfermedad pulmonar obstructiva crónica. Sirve para entender " +
            "espirometrías (FEV1, FVC, FEV1/FVC), oximetrías, gasometrías y la prueba de marcha; para leer estudios " +
            "científicos sobre inhaladores, rehabilitación respiratoria, exacerbaciones, vacunas y oxigenoterapia; y para " +
            "preparar preguntas para neumología.",
        "eii-chron" =>
            "Este chat pertenece al cuaderno EII-Chron: enfermedad inflamatoria intestinal, sobre todo enfermedad de Crohn. " +
            "Sirve para entender analíticas (calprotectina fecal, PCR, hemograma, ferritina, albúmina), colonoscopias e " +
            "índices endoscópicos, biopsias, ecografía intestinal y resonancia; para leer estudios científicos sobre " +
            "fármacos (biológicos, inmunomoduladores, moléculas pequeñas), dieta, brotes, remisión y cirugía; y para " +
            "preparar preguntas para el equipo de digestivo o la unidad de EII.",
        _ =>
            $"Este chat pertenece al cuaderno personal «{Name}». Céntrate en esa enfermedad o condición. Sirve para " +
            "entender informes y pruebas, leer estudios científicos sobre ella y preparar preguntas para el equipo médico. " +
            "Si el nombre no deja claro de qué trata, pregúntalo antes de suponer."
    };

    internal Advance[] Advances => Key == Crohn.Key ? ReferenceMaterial.Advances : [];
    internal List<Topic> CreateTopics() => Key == Crohn.Key ? ReferenceMaterial.Topics() : [];
}

internal sealed partial class JournalStore
{
    private string HealthAreasPath => Path.Combine(directory, "health-areas.dat");

    internal List<HealthArea> LoadCustomAreas()
    {
        if (!File.Exists(HealthAreasPath)) return [];
        var names = JsonSerializer.Deserialize<List<string>>(Read(HealthAreasPath))
            ?? throw new InvalidDataException("No se pudo leer la lista de enfermedades.");
        var seen = new HashSet<string>(HealthArea.All.Select(area => area.Name), StringComparer.OrdinalIgnoreCase);
        var areas = new List<HealthArea>();
        foreach (var storedName in names)
        {
            if (string.IsNullOrWhiteSpace(storedName)) throw new InvalidDataException("El nombre de un cuaderno está vacío.");
            var name = HealthArea.NormalizeName(storedName);
            if (!HealthArea.ValidName(name) || !seen.Add(name))
                throw new InvalidDataException("La lista contiene un nombre de cuaderno inválido o repetido.");
            areas.Add(HealthArea.Custom(name));
        }
        return areas;
    }

    internal void SaveCustomAreas(List<HealthArea> areas) =>
        Write(HealthAreasPath, JsonSerializer.SerializeToUtf8Bytes(areas.Select(area => area.Name).ToArray()));
}
