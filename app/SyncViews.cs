using System.IO;
using System.Net.Http;
using System.Windows;

namespace Chron;

internal sealed partial class MainWindow
{
    // Sincronización con el cuaderno del servidor (eii-salud): si el equipo
    // pregunta a la IA por el servidor (no tiene clave propia).
    private NotebookSync? sync;
    private string? syncStatus;
    private readonly SemaphoreSlim syncGate = new(1, 1);
    private readonly List<Action> unsyncedUpdates = [];

    private bool ServerNotebook(HealthArea area)
    {
        try { return rootStore.LoadAiSettings().UsesServer; }
        catch (Exception) { return false; }
    }

    private void ShowSyncStatus(string? text)
    {
        syncStatus = text;
        if (!demo && activeArea is not null) modeLabel.Text = text ?? "Cuaderno privado · local";
    }

    /// <summary>Al abrir un cuaderno: trae lo del servidor (o sube lo de aquí la primera vez).</summary>
    private async Task StartSync(HealthArea area)
    {
        unsyncedUpdates.Clear();
        sync = ServerNotebook(area)
            ? new NotebookSync(NotebookServer.Default(AiSettings.Server), store, Path.Combine(rootStore.Folder, "copias-antes-de-sincronizar"))
            : null;
        if (sync is null) { ShowSyncStatus(null); return; }
        var current = sync;
        ShowSyncStatus("Conectando con el servidor…");
        await syncGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(current, sync)) return;
            if (area.NeedsGeneratedBrief) await RegisterArea(area);
            if (!ReferenceEquals(current, sync)) return;
            var outcome = await current.PullAsync(personal, () => MessageBox.Show(this,
                $"El servidor todavía no tiene datos del cuaderno de {area.Name}.\n\n¿Subir los de este equipo para compartirlos " +
                "con el iPhone y los demás equipos?\n\nSi eliges No, este cuaderno sigue solo en este equipo.",
                "Cuaderno del servidor", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
                CancellationToken.None);
            if (!ReferenceEquals(current, sync)) return;
            if (outcome.Declined)
            {
                sync = null;
                ShowSyncStatus("Cuaderno solo en este equipo");
                return;
            }
            if (outcome.Adopted is { } adopted)
            {
                personal = adopted;
                if (!demo) Navigate(section);
            }
            ShowSyncStatus("Sincronizado con el servidor");
            if (outcome.LocalCopy is { } copy)
                MessageBox.Show(this, $"{outcome.Message}\n\nLo que había en este equipo se ha guardado en:\n{copy}",
                    "Cuaderno del servidor", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            if (ReferenceEquals(current, sync)) ShowSyncStatus("Sin conexión: se guarda en este equipo");
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(current, sync)) ShowSyncStatus("Servidor: " + ex.Message);
        }
        finally { syncGate.Release(); }
    }

    /// <summary>Tras guardar en el equipo: sube el cuaderno. Si otro equipo guardó antes, rehace los cambios encima.</summary>
    private void QueueSync(Action update)
    {
        if (sync is null || demo) return;
        unsyncedUpdates.Add(update);
        try { sync.MarkPending(); }
        catch (Exception) { /* Se vuelve a intentar al abrir el cuaderno. */ }
        _ = PushSync(sync);
    }

    private async Task PushSync(NotebookSync current)
    {
        await syncGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(current, sync) || unsyncedUpdates.Count == 0) return;
            ShowSyncStatus("Guardando en el servidor…");
            var done = unsyncedUpdates.Count;
            try { await current.PushAsync(personal, CancellationToken.None); }
            catch (SyncConflictException)
            {
                var failed = 0;
                personal = await current.RebaseAsync(remote =>
                {
                    personal = remote;
                    foreach (var update in unsyncedUpdates.ToArray())
                    {
                        try { update(); }
                        catch (Exception) { failed++; }
                    }
                    return personal;
                }, CancellationToken.None);
                if (!demo) Navigate(section);
                if (failed > 0)
                    Error("El cuaderno había cambiado desde otro equipo y alguno de tus últimos cambios ya no se podía aplicar. Revísalo.");
            }
            if (ReferenceEquals(current, sync)) unsyncedUpdates.RemoveRange(0, Math.Min(done, unsyncedUpdates.Count));
            ShowSyncStatus(unsyncedUpdates.Count == 0 ? "Sincronizado con el servidor" : "Guardando en el servidor…");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            ShowSyncStatus("Sin conexión: se subirá al volver a abrir el cuaderno");
        }
        catch (Exception ex)
        {
            ShowSyncStatus("Servidor: " + ex.Message);
        }
        finally { syncGate.Release(); }
        if (ReferenceEquals(current, sync) && unsyncedUpdates.Count > 0 && syncStatus == "Guardando en el servidor…") _ = PushSync(current);
    }

    /// <summary>Tras restaurar una copia: el servidor pasa a tener lo restaurado (es lo que se ha pedido).</summary>
    private async Task ReplaceOnServer()
    {
        if (sync is null || demo) return;
        var current = sync;
        await syncGate.WaitAsync();
        try
        {
            ShowSyncStatus("Subiendo la copia restaurada…");
            await current.ReplaceAsync(personal, CancellationToken.None);
            unsyncedUpdates.Clear();
            ShowSyncStatus("Sincronizado con el servidor");
        }
        catch (Exception ex)
        {
            try { current.MarkPending(); } catch (Exception) { }
            ShowSyncStatus("Servidor: " + (ex is HttpRequestException ? "sin conexión; se subirá después" : ex.Message));
        }
        finally { syncGate.Release(); }
    }
}
