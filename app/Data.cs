using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Chron;

public sealed record Reading(Guid Id, DateOnly Date, string Marker, decimal Value, string Unit, string Range,
    Guid? ReportId, int? Page, string? Qualifier = null, string? ReportedValue = null, string? Method = null);
public sealed record ScanPage(Guid Id, int Rotation);
public sealed record Report(Guid Id, DateOnly Date, string Title, string Kind, string Extension, string Notes,
    Guid? TopicId = null, ScanPage[]? Photos = null, string? Status = null, DateOnly? ExpectedDate = null, string? Laboratory = null,
    string? SourceUrl = null)
{
    internal bool HasDocument => Extension.Length > 0 || Photos is { Length: > 0 };
    internal string Stage => Status ?? "Revisado";
}
public sealed record Topic(Guid Id, string Title, string Status, string Question, string Findings, string Source,
    DateOnly? ReviewedOn = null, string? Population = null, string? OpenQuestions = null, string[]? AdvanceLinks = null);
public sealed record TimelineEntry(Guid Id, DateOnly Date, string Kind, string Title, string Notes);
/// <summary>Un día del diario de síntomas (se apunta en el iPhone): escalas de 0 a 10 y deposiciones.</summary>
public sealed record DailyEntry(Guid Id, DateOnly Date, int? Pain, int? Stools, bool? Blood, int? Fatigue, int? Mood, string? Notes);
/// <summary>Un medicamento (se apunta en el iPhone), con las horas de aviso.</summary>
public sealed record Medication(Guid Id, string Name, string? Dose, string? Schedule, string[]? Times, DateOnly? Start, DateOnly? End,
    bool Remind, string? Notes)
{
    internal bool ActiveOn(DateOnly day) => (Start is not DateOnly start || start <= day) && (End is not DateOnly end || end >= day);
}
public sealed record Advance(string Date, string Type, string Title, string Summary, string Limit, string Link);

public sealed class Journal
{
    public List<Reading> Readings { get; init; } = [];
    public List<Report> Reports { get; init; } = [];
    public List<Topic> Topics { get; init; } = [];
    public List<TimelineEntry> Timeline { get; init; } = [];
    public string Consultation { get; set; } = "";
    // Diario y medicación: los gestiona la app del iPhone. Windows los conserva al guardar y los usa en Mi consulta.
    public List<DailyEntry> Daily { get; init; } = [];
    public List<Medication> Medications { get; init; } = [];
}

internal interface IJournalProtection
{
    byte[] Protect(byte[] bytes);
    byte[] Unprotect(byte[] bytes);
}

internal sealed class WindowsJournalProtection : IJournalProtection
{
    public byte[] Protect(byte[] bytes) => ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] bytes) => ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
}

internal sealed partial class JournalStore(string directory, HealthArea? area = null, IJournalProtection? protection = null)
{
    private readonly IJournalProtection protector = protection ?? new WindowsJournalProtection();
    internal HealthArea Area => area ?? HealthArea.Crohn;
    internal JournalStore ForArea(HealthArea workspace) => workspace.Key == Area.Key
        ? this
        : new JournalStore(Path.Combine(directory, workspace.Key), workspace, protector);

    internal const long MaxDocumentBytes = 35L * 1024 * 1024;
    private string JournalPath => Path.Combine(directory, "journal.dat");
    private string DocumentPath(Guid id) => Path.Combine(directory, $"{id:N}.dat");

    internal Journal Load() => File.Exists(JournalPath)
        ? JsonSerializer.Deserialize<Journal>(Read(JournalPath))
          ?? throw new InvalidDataException("El cuaderno está vacío o no se puede leer.")
        : new Journal { Topics = Area.CreateTopics() };

    internal void Save(Journal journal) => Write(JournalPath, JsonSerializer.SerializeToUtf8Bytes(journal));

    internal void Import(Guid id, string source)
    {
        using var input = File.OpenRead(source);
        if (input.Length == 0 || input.Length > MaxDocumentBytes)
            throw new InvalidDataException("El documento debe tener entre 1 byte y 35 MB.");
        Import(id, input, (int)input.Length);
    }

    internal void Import(Guid id, Stream source, int size)
    {
        if (size < 1 || size > MaxDocumentBytes) throw new InvalidDataException("El documento debe tener entre 1 byte y 35 MB.");
        var bytes = new byte[size];
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1) throw new InvalidDataException("El tamaño del documento ha cambiado.");
        Write(DocumentPath(id), bytes);
    }

    internal long StoredBytes => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*.dat").Sum(file => new FileInfo(file).Length)
        : 0;
    internal byte[] GetDocument(Guid id) => Read(DocumentPath(id));
    internal void RemoveDocument(Guid id) => File.Delete(DocumentPath(id));

    private byte[] Read(string path) => protector.Unprotect(File.ReadAllBytes(path));

    private void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(directory);
        var encrypted = protector.Protect(bytes);
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(encrypted);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

internal static class ReferenceMaterial
{
    internal static readonly string[] States = ["Pendiente", "En revisión", "Resumida"];

    internal static readonly Advance[] Advances =
    [
        new("2026-07-01", "Seguimiento de ensayo", "Cinco años de seguimiento en GALAXI-1",
            "Publicación de seguimiento a cinco años de un ensayo de fase 2 de guselkumab en Crohn activo de moderado a grave.",
            "La población y el diseño del ensayo delimitan a quién se aplican los resultados.",
            "https://pubmed.ncbi.nlm.nih.gov/42065683/"),
        new("2025-09-28", "Consenso clínico", "Consenso europeo sobre nutrición y EII",
            "La ECCO revisa el papel de la alimentación para iniciar o mantener la remisión y la atención a carencias nutricionales.",
            "Las recomendaciones dependen de la fase clínica y de la enfermedad estudiada.",
            "https://pubmed.ncbi.nlm.nih.gov/40650933/"),
        new("2025", "Ensayo de fase 3", "GALAXI-2 y GALAXI-3 en Crohn",
            "Dos ensayos de fase 3 evaluaron resultados clínicos y endoscópicos a 48 semanas en adultos con Crohn de moderado a grave.",
            "Consultar el artículo para conocer los criterios de inclusión, los comparadores y los resultados de seguridad.",
            "https://pubmed.ncbi.nlm.nih.gov/40684778/"),
        new("2025", "Guía clínica", "Guía europea de diagnóstico y seguimiento",
            "La guía conjunta de ECCO y otras sociedades aborda el papel de la analítica, los biomarcadores, la imagen y la endoscopia.",
            "Las pruebas se eligen según la situación clínica, la localización y el objetivo del seguimiento.",
            "https://doi.org/10.1093/ecco-jcc/jjaf106")
    ];

    internal static List<Topic> Topics() =>
    [
        new(Guid.NewGuid(), "Alimentación y síntomas", "Resumida",
            "¿Qué sabemos sobre dieta mediterránea y dieta específica de carbohidratos en adultos con Crohn?",
            "DINE-CD no detectó una ventaja de la dieta específica de carbohidratos en la remisión de síntomas a seis semanas. Comparó dos dietas en adultos con síntomas leves o moderados.",
            "https://pmc.ncbi.nlm.nih.gov/articles/PMC8396394/", new(2026, 11, 29),
            "Adultos con Crohn y síntomas leves o moderados.", "¿Qué efectos se observan sobre la remisión sostenida?",
            ["https://pubmed.ncbi.nlm.nih.gov/40650933/"]),
        new(Guid.NewGuid(), "Fatiga y movimiento", "Pendiente",
            "¿Qué se ha estudiado sobre actividad física y fatiga en adultos con Crohn estable?", "", ""),
        new(Guid.NewGuid(), "Biomarcadores y seguimiento", "En revisión",
            "¿Cómo se combinan los síntomas, la calprotectina y otras pruebas durante el seguimiento?",
            "La guía de la AGA estudia el uso de biomarcadores en distintos escenarios clínicos.",
            "https://gastro.org/clinical-guidance/the-role-of-biomarkers-for-the-management-of-crohns-disease/",
            new(2026, 11, 29), "Personas con Crohn en distintos escenarios de seguimiento.",
            "¿Qué prueba aporta más información según la localización de la enfermedad y el contexto?",
            ["https://doi.org/10.1093/ecco-jcc/jjaf106"])
    ];

    internal static Journal Example()
    {
        var first = new Report(Guid.NewGuid(), new(2026, 5, 14), "Colonoscopia de primavera", "Colonoscopia", "", "Informe ficticio. Constan biopsias para revisión posterior.");
        var second = new Report(Guid.NewGuid(), new(2026, 10, 20), "Colonoscopia de seguimiento", "Colonoscopia", "", "Informe ficticio. Preguntar por la comparación con la exploración anterior.");
        return new Journal
        {
            Reports = [first, second],
            Readings =
            [
                new(Guid.NewGuid(), new(2026, 5, 16), "Calprotectina fecal", 310, "µg/g", "0–50", null, null, Method: "Método A (ficticio)"),
                new(Guid.NewGuid(), new(2026, 8, 2), "Calprotectina fecal", 150, "µg/g", "0–50", null, null, Method: "Método A (ficticio)"),
                new(Guid.NewGuid(), new(2026, 11, 18), "Calprotectina fecal", 210, "µg/g", "0–50", null, null, Method: "Método A (ficticio)"),
                new(Guid.NewGuid(), new(2026, 8, 2), "Ferritina", 33, "µg/L", "Según el informe", null, null, Method: "Método A (ficticio)"),
                new(Guid.NewGuid(), new(2026, 11, 18), "Ferritina", 28, "µg/L", "Según el informe", null, null, Method: "Método B (ficticio)")
            ],
            Timeline =
            [
                new(Guid.NewGuid(), new(2026, 11, 9), "Síntomas", "Anotación de ejemplo", "Cansancio anotado para comentarlo en consulta."),
                new(Guid.NewGuid(), new(2026, 11, 24), "Cita", "Consulta de seguimiento", "Llevar las dos últimas analíticas.")
            ],
            Topics = Topics(),
            Consultation = "¿Cómo encajan los cambios en los resultados con mis síntomas y con las pruebas anteriores?",
            Daily = Enumerable.Range(0, 14).Select(i => new DailyEntry(Guid.NewGuid(), new DateOnly(2026, 11, 30).AddDays(-i),
                2 + i % 4, 2 + i % 3, i == 5, 4 + i % 3, 6 - i % 2, i == 0 ? "Día de ejemplo" : null)).ToList(),
            Medications =
            [
                new(Guid.NewGuid(), "Medicamento de ejemplo", "50 mg", "con el desayuno", ["08:00"], new(2026, 1, 1), null, true, ""),
                new(Guid.NewGuid(), "Tratamiento anterior (ficticio)", "1 g", "", [], new(2025, 3, 1), new(2025, 12, 31), false, "")
            ]
        };
    }
}
