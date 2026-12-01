using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Chron;

/// <summary>Ajustes de la aplicación, comunes a todos los cuadernos. Se guardan cifrados como el resto.</summary>
internal sealed record AppPreferences(bool LargeText = false, string? BackupFolder = null, DateTime? LastAutoBackup = null,
    string? LastAutoBackupError = null, bool TranslateSearch = true);

internal sealed partial class JournalStore
{
    private string PreferencesPath => Path.Combine(directory, "preferencias.dat");
    internal bool HasJournal => File.Exists(JournalPath);

    internal AppPreferences LoadPreferences() => File.Exists(PreferencesPath)
        ? JsonSerializer.Deserialize<AppPreferences>(Read(PreferencesPath)) ?? new AppPreferences()
        : new AppPreferences();

    internal void SavePreferences(AppPreferences preferences) =>
        Write(PreferencesPath, JsonSerializer.SerializeToUtf8Bytes(preferences));
}

/// <summary>
/// Copia semanal de todos los cuadernos en una carpeta elegida (un USB o OneDrive), para no perder nada si falla el disco.
/// Usa el mismo ZIP que «Crear copia», así que se recupera con «Restaurar copia». Guarda las últimas copias de cada cuaderno.
/// </summary>
internal static class AutoBackup
{
    internal static readonly TimeSpan Every = TimeSpan.FromDays(7);
    internal const int Keep = 4;
    private const string Marker = "-copia-auto-";

    internal static bool Due(AppPreferences preferences, DateTime now) =>
        preferences.BackupFolder is not null && (preferences.LastAutoBackup is not DateTime last || now - last >= Every);

    /// <summary>Copia cada cuaderno que tenga datos. Devuelve cuántos copió. Lanza una excepción si la carpeta no está.</summary>
    internal static int Run(JournalStore root, IEnumerable<HealthArea> areas, string folder, DateTime now)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("La carpeta de copias no está disponible. Si es un USB, conéctalo.");
        var copied = 0;
        foreach (var area in areas)
        {
            var store = root.ForArea(area);
            if (!store.HasJournal) continue;
            var prefix = FileName(area.Name) + Marker;
            store.ExportBackup(Path.Combine(folder, $"{prefix}{now:yyyy-MM-dd}.zip"), store.Load());
            copied++;
            // Solo se borran copias automáticas de este mismo cuaderno; las fechas en el nombre ordenan de nueva a vieja.
            foreach (var old in Directory.GetFiles(folder, prefix + "*.zip").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(Keep))
            {
                try { File.Delete(old); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return copied;
    }

    internal static string FileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return clean.Length == 0 ? "Cuaderno" : clean;
    }
}

/// <summary>Dictado por voz: abre el dictado de Windows (Windows + H) sobre el cuadro de texto que tiene el foco.</summary>
internal static class Dictation
{
    private const byte WindowsKey = 0x5B;
    private const byte LetterH = 0x48;
    private const uint KeyUp = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    internal static void Start()
    {
        keybd_event(WindowsKey, 0, 0, UIntPtr.Zero);
        keybd_event(LetterH, 0, 0, UIntPtr.Zero);
        keybd_event(LetterH, 0, KeyUp, UIntPtr.Zero);
        keybd_event(WindowsKey, 0, KeyUp, UIntPtr.Zero);
    }
}
