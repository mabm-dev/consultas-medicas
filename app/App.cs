using System.Globalization;
using System.IO;
using System.Windows;

namespace Chron;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
#if DEBUG
        if (args is ["--verify-sync", var url])
        {
            VerifySync.Run(url);
            return;
        }
        if (args is ["--verify", var preview])
        {
            Verify.Run(preview);
            return;
        }
#endif

        using var instance = new Mutex(true, "Local\\EIIChron." + Environment.UserName, out var first);
        if (!first)
        {
            MessageBox.Show("Mi cuaderno de salud ya está abierto.", "Mi cuaderno de salud");
            return;
        }

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EII-Chron");
            var app = new Application();
            app.Run(new MainWindow(new JournalStore(directory)));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"No se pudo abrir el cuaderno. {ex.Message}", "Mi cuaderno de salud", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
