using System.Globalization;
using System.Text.RegularExpressions;

namespace Chron;

internal sealed class ReviewRow
{
    public bool Include { get; set; }
    public string Date { get; set; } = "";
    public string Marker { get; set; } = "";
    public string Value { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Range { get; set; } = "";
    public string Page { get; set; } = "";
    public string Method { get; set; } = "";
    public string Original { get; set; } = "";
    public byte[]? Source { get; set; }
}

internal static partial class ReadingImport
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "d/M/yyyy", "d-M-yyyy"];
    private static readonly string[][] Headers =
    [
        ["fecha", "fecha de la muestra", "fecha de muestra", "date"],
        ["marcador", "analito", "prueba", "determinacion", "marker"],
        ["valor", "resultado", "value"],
        ["unidad", "unidades", "unit"],
        ["rango", "rango del laboratorio", "rango de referencia", "referencia", "range"],
        ["pagina", "pag", "page"],
        ["metodo", "tecnica", "method"]
    ];

    internal static bool ParseValue(string input, out decimal value, out string qualifier)
    {
        var match = ValuePattern().Match(input.Trim());
        qualifier = match.Success ? match.Groups["qualifier"].Value : "";
        value = 0;
        return match.Success && decimal.TryParse(match.Groups["number"].Value.Replace('.', ','),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Spanish, out value);
    }

    internal static bool TryReading(ReviewRow row, Guid? reportId, out Reading? reading, out string error)
    {
        reading = null;
        error = "";
        if (!DateOnly.TryParseExact(row.Date.Trim(), DateFormats, Spanish, DateTimeStyles.None, out var date))
            error = "fecha inválida (usa AAAA-MM-DD o DD/MM/AAAA)";
        else if (string.IsNullOrWhiteSpace(row.Marker) || string.IsNullOrWhiteSpace(row.Unit))
            error = "faltan el marcador o la unidad";
        else if (!ParseValue(row.Value, out var value, out var qualifier))
            error = "valor inválido; se permiten números con coma o punto decimal y prefijos <, >, ≤ o ≥";
        else
        {
            int? page = null;
            if (row.Page.Trim().Length > 0)
            {
                if (!int.TryParse(row.Page.Trim(), out var number) || number < 1)
                {
                    error = "la página debe ser un entero a partir de 1";
                    return false;
                }
                page = number;
            }
            reading = new Reading(Guid.NewGuid(), date, row.Marker.Trim(), value, row.Unit.Trim().Replace('μ', 'µ'),
                row.Range.Trim(), reportId, page, qualifier.Length > 0 ? qualifier : null, row.Value.Trim(), row.Method.Trim());
        }
        return reading is not null;
    }

    internal static List<ReviewRow> FromTable(string paste, DateOnly? defaultDate)
    {
        var lines = paste.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !string.IsNullOrWhiteSpace(l))
            .Where(l => !l.TrimStart().StartsWith("```", StringComparison.Ordinal)).ToArray();
        if (lines.Length < 2) throw new FormatException("Pega la cabecera y al menos una fila de resultados.");
        var separator = lines[0].Contains('\t') ? '\t' : lines[0].Contains('|') ? '|' : ';';
        string[] Cells(string line)
        {
            var text = separator == '|' ? line.Trim().Trim('|') : line;
            return text.Split(separator).Select(c => c.Trim()).ToArray();
        }
        var labels = Cells(lines[0]);
        var map = Headers.Select(aliases => Array.FindIndex(labels, label =>
            aliases.Any(alias => Spanish.CompareInfo.Compare(label, alias, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0))).ToArray();
        if (map.Skip(1).Take(3).Any(i => i < 0) || (map[0] < 0 && defaultDate is null))
            throw new FormatException("Incluye las columnas Fecha, Marcador, Valor y Unidad. Rango y Página son opcionales.");

        var rows = new List<ReviewRow>();
        foreach (var line in lines.Skip(1))
        {
            var cells = Cells(line);
            if (separator == '|' && cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':'))) continue;
            string Field(int column) => map[column] >= 0 && map[column] < cells.Length ? cells[map[column]] : "";
            var date = Field(0);
            rows.Add(new ReviewRow
            {
                Include = true, Date = date.Length > 0 ? date : defaultDate?.ToString("yyyy-MM-dd") ?? "",
                Marker = Field(1), Value = Field(2), Unit = Field(3), Range = Field(4), Page = Field(5),
                Method = Field(6), Original = line.Trim()
            });
        }
        if (rows.Count == 0) throw new FormatException("La tabla no contiene filas que revisar.");
        if (rows.Count > 500) throw new FormatException("Pega como máximo 500 filas cada vez.");
        return rows;
    }

    internal static ReviewRow? FromLine(string original, int page, DateOnly date, byte[]? source)
    {
        var match = LabLinePattern().Match(original.Trim());
        if (!match.Success) return null;
        return new ReviewRow
        {
            Date = date.ToString("yyyy-MM-dd"), Page = page.ToString(CultureInfo.InvariantCulture),
            Marker = match.Groups["marker"].Value.Trim(), Value = match.Groups["value"].Value.Trim(),
            Unit = match.Groups["unit"].Value, Range = match.Groups["range"].Value.Trim(),
            Original = original.Trim(), Source = source
        };
    }

    [GeneratedRegex(@"^(?<qualifier><=|>=|[<>≤≥])?\s*(?<number>[+\-]?\d+(?:[.,]\d+)?)$")]
    private static partial Regex ValuePattern();

    [GeneratedRegex(@"^(?<marker>\p{L}.*?)[\s:]+(?<value>(?:<=|>=|[<>≤≥])?\s*[+\-]?\d+(?:[.,]\d+)?)\s+(?<unit>[%\p{L}µμ][\p{L}\p{N}µμ/%^·.³-]*)(?:\s+(?<range>.*))?$")]
    private static partial Regex LabLinePattern();
}
