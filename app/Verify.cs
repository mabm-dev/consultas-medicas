#if DEBUG
using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chron;

internal static class Verify
{
    internal static void Run(string preview)
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preview))!, $"test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var store = new JournalStore(directory);
            var journal = ReferenceMaterial.Example();
            var fixture = Path.Combine(directory, "fixture.pdf");
            var fixtureBytes = MakePdf();
            File.WriteAllBytes(fixture, fixtureBytes);
            var id = Guid.NewGuid();
            store.Import(id, fixture);
            if (!store.GetDocument(id).SequenceEqual(fixtureBytes)) throw new InvalidOperationException("Document round trip failed.");
            if (File.ReadAllBytes(Path.Combine(directory, $"{id:N}.dat")).SequenceEqual(fixtureBytes)) throw new InvalidOperationException("Document was stored in plaintext.");
            store.Save(journal);
            var loaded = store.Load();
            if (!loaded.Readings.SequenceEqual(journal.Readings) || !loaded.Reports.SequenceEqual(journal.Reports) ||
                JsonSerializer.Serialize(loaded.Topics) != JsonSerializer.Serialize(journal.Topics) ||
                !loaded.Timeline.SequenceEqual(journal.Timeline) || loaded.Consultation != journal.Consultation)
                throw new InvalidOperationException("Journal round trip failed.");
            var (pdf, buffer) = MainWindow.OpenPdf(store.GetDocument(id)).GetAwaiter().GetResult();
            using (buffer)
            {
                if (pdf.PageCount != 2) throw new InvalidOperationException("PDF pages were not loaded.");
                for (var page = 0u; page < pdf.PageCount; page++)
                    if (MainWindow.RenderPdfPage(pdf, page).GetAwaiter().GetResult().PixelWidth == 0)
                        throw new InvalidOperationException("The PDF renderer returned no pixels.");
            }
            store.RemoveDocument(id);
            if (File.Exists(Path.Combine(directory, $"{id:N}.dat"))) throw new InvalidOperationException("Document removal failed.");
            VerifyPaperWorkflow(store, directory);
            VerifyBackupAndReport(store, directory, preview);
            VerifyAreaIsolation(store, directory);
            var oldThread = VerifyAi(store, directory);
            VerifyMarkdown(preview);
            VerifyAutoBackupAndNotes(store, directory);
            var custom = HealthArea.Custom(HealthArea.NormalizeName("  Cuaderno   de prueba "));
            store.SaveCustomAreas([custom]);
            if (store.LoadCustomAreas().Single().Key != HealthArea.Custom("CUADERNO DE PRUEBA").Key)
                throw new InvalidOperationException("A custom notebook did not persist with a stable identifier.");
            var app = new Application();
            var window = new MainWindow(store);
            Layout();
            VerifyVisible("Tus cuadernos");
            VerifyHomeWithoutChat();
            if (Visuals((DependencyObject)window.Content).OfType<Button>()
                .Any(button => AutomationProperties.GetName(button) == "Configurar OpenRouter"))
                throw new InvalidOperationException("The AI setup is still exposed in the app.");
            Click("Abrir Hipoacusia");
            VerifyVisible("Tu cuaderno de Hipoacusia");
            Click("Avances");
            VerifyVisible("Avances · Hipoacusia");
            VerifyVisible("Consulta a la IA");
            Click("EPOC");
            VerifyVisible("Tu cuaderno de EPOC");
            Click("Avances");
            VerifyVisible("Avances · EPOC");
            Click("EII-Chron");
            VerifyVisible("Tu historial de Crohn");
            var threads = Visuals((DependencyObject)window.Content).OfType<ListBox>()
                .Single(list => AutomationProperties.GetName(list) == "Conversaciones guardadas");
            threads.SelectedValue = oldThread.Id;
            Layout();
            VerifyVisible("Resumen de traspaso · extractos");
            Click("Continuar en nueva conversación");
            VerifyVisible("Resumen de la conversación anterior");
            if (!store.LoadConversations().Any(t => t.Context == oldThread.Summary && t.Summary is null))
                throw new InvalidOperationException("The continuation did not persist the handoff summary.");
            Click("Copias de seguridad");
            VerifyVisible("Copia automática");
            VerifyVisible("Desactivada.");
            Snapshot(".backups.png");
            if (!Visuals((DependencyObject)window.Content).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Dictar"))
                throw new InvalidOperationException("The AI panel has no dictation button.");
            Click("Letra grande");
            if (((FrameworkElement)window.Content).LayoutTransform is not ScaleTransform { ScaleX: MainWindow.LargeScale } ||
                !store.LoadPreferences().LargeText)
                throw new InvalidOperationException("Large text was not applied or not remembered.");
            Snapshot(".large.png");
            Click("Letra grande");
            if (!((FrameworkElement)window.Content).LayoutTransform.Value.IsIdentity || store.LoadPreferences().LargeText)
                throw new InvalidOperationException("Large text could not be turned off.");
            Click("Inicio");
            VerifyVisible("Tus cuadernos");
            VerifyHomeWithoutChat();
            Click("Abrir Cuaderno de prueba");
            VerifyVisible("Tu cuaderno de Cuaderno de prueba");
            VerifyVisible("Consulta a la IA");
            Click("Inicio");
            VerifyHomeWithoutChat();
            foreach (var name in new[] { "Vista general", "Mis informes", "Comparar", "Diario", "Medicación", "Línea de tiempo", "Avances", "I+D", "Mi consulta", "Copias de seguridad" })
            {
                window.ShowDemoForVerification(name);
                Layout();
            }
            window.ShowDemoForVerification("Comparar");
            Layout();
            var reportTab = Visuals((DependencyObject)window.Content).OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Pruebas e informes");
            reportTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            var pickers = Visuals((DependencyObject)window.Content).OfType<ComboBox>().ToArray();
            if (pickers.Length != 2 || pickers[0].SelectedIndex == pickers[1].SelectedIndex)
                throw new InvalidOperationException("Report comparison did not open two distinct reports.");
            var readingsTab = Visuals((DependencyObject)window.Content).OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Analíticas");
            readingsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            var marker = Visuals((DependencyObject)window.Content).OfType<ComboBox>().Single();
            marker.SelectedIndex = 1;
            Layout();
            if (!Visuals((DependencyObject)window.Content).OfType<TrendPlot>()
                .Any(plot => AutomationProperties.GetName(plot).Contains("Ferritina")))
                throw new InvalidOperationException("Changing the series did not update the chart.");
            marker.SelectedIndex = 0;
            Layout();
            Visuals((DependencyObject)window.Content).OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Dos fechas")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            var changes = Visuals((DependencyObject)window.Content).OfType<TextBlock>().Select(t => t.Text).ToArray();
            if (!changes.Any(t => t.Contains("+60 µg/g")) || !changes.Contains("Métodos distintos."))
                throw new InvalidOperationException("The date comparison did not show both a valid change and a method mismatch.");
            var bitmap = new RenderTargetBitmap(1160, 790, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render((Visual)window.Content);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(preview)) png.Save(file);
            window.ShowDemoForVerification("Diario");
            Layout();
            VerifyVisible("Diario de síntomas");
            if (Visuals((DependencyObject)window.Content).OfType<TrendPlot>().Count() < 3)
                throw new InvalidOperationException("The diary charts are missing.");
            Snapshot(".diary.png");
            window.ShowDemoForVerification("Medicación");
            Layout();
            VerifyVisible("Lo que tomo ahora");
            VerifyVisible("Lo que tomé antes");
            Snapshot(".medication.png");
            if (MainWindow.ParseTimes("8:00, 20:00 20:00") is not ["08:00", "20:00"] || MainWindow.ParseTimes("") is not [] ||
                MainWindow.ParseTimes("25:00") is not null || MainWindow.ParseTimes("ocho") is not null)
                throw new InvalidOperationException("Medication times are parsed wrongly.");
            if (MainWindow.DailyLine(new(Guid.NewGuid(), new(2026, 12, 1), 3, 2, true, null, 7, "Nota")) != "dolor 3 · 2 deposiciones · con sangre · ánimo 7 · Nota" ||
                MainWindow.MedicationLine(new(Guid.NewGuid(), "X", "50 mg", "", ["08:00"], new(2026, 1, 1), null, true, "")) != "50 mg · aviso 08:00 · desde 1 ene 2026")
                throw new InvalidOperationException("Diary or medication lines are wrong.");
            window.ShowDemoForVerification("Mi consulta");
            Layout();
            VerifyVisible("Síntomas, citas y cambios");
            VerifyVisible("Lo que he leído");
            Snapshot(".consultation.png");
            window.ShowDemoForVerification("I+D");
            Layout();
            var research = Visuals((DependencyObject)window.Content).ToArray();
            if (!research.OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Buscar estudios") ||
                research.OfType<CheckBox>().Any(b => AutomationProperties.GetName(b) == "Análisis a fondo") ||
                research.OfType<TextBlock>().Any(t => t.Text.Contains("céntimo")))
                throw new InvalidOperationException("The study search is missing, or the removed deep analysis or a price is still shown.");
            var researchBitmap = new RenderTargetBitmap(1160, 790, 96, 96, PixelFormats.Pbgra32);
            researchBitmap.Render((Visual)window.Content);
            var researchPng = new PngBitmapEncoder();
            researchPng.Frames.Add(BitmapFrame.Create(researchBitmap));
            using (var file = File.Create(Path.ChangeExtension(preview, ".research.png"))) researchPng.Save(file);
            window.Close();
            app.Shutdown();

            void Click(string name)
            {
                Visuals((DependencyObject)window.Content).OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }

            void Snapshot(string suffix)
            {
                var image = new RenderTargetBitmap(1160, 790, 96, 96, PixelFormats.Pbgra32);
                image.Render((Visual)window.Content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.ChangeExtension(preview, suffix));
                encoder.Save(output);
            }

            void VerifyVisible(string title)
            {
                if (!Visuals((DependencyObject)window.Content).OfType<TextBlock>().Any(text => text.Text == title))
                    throw new InvalidOperationException($"The workspace did not show {title}.");
            }

            void VerifyHomeWithoutChat()
            {
                var elements = Visuals((DependencyObject)window.Content).ToArray();
                if (elements.OfType<TextBlock>().Any(text => text.Text == "Consulta a la IA") ||
                    !elements.OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Añadir enfermedad"))
                    throw new InvalidOperationException("The home screen still shows chat or misses the new notebook action.");
            }

            void Layout()
            {
                var surface = (FrameworkElement)window.Content;
                surface.Measure(new Size(1160, 790));
                surface.Arrange(new Rect(0, 0, 1160, 790));
                surface.UpdateLayout();
            }
        }
        finally
        {
            foreach (var path in Directory.EnumerateFiles(directory)) File.Delete(path);
            Directory.Delete(directory);
        }
    }

    private static AiThread VerifyAi(JournalStore root, string directory)
    {
        const string key = "sk-test-only-not-a-real-key";
        var conversation = new AiThread(Guid.NewGuid(), "Consulta de ejemplo", DateTimeOffset.UtcNow,
            [new(Guid.NewGuid(), "¿Qué se estudió?", "La respuesta ficticia está en español.")]);
        var closed = conversation with { Summary = AiThreadContext.Summarize(conversation) };
        var lung = root.ForArea(HealthArea.Lung);
        try
        {
            root.SaveAiSettings(new AiSettings(AiSettings.OldDefaultModel, key));
            if (root.LoadAiSettings().Model != AiSettings.DefaultModel)
                throw new InvalidOperationException("A saved openrouter/auto setting was not moved to the default model.");
            root.SaveAiSettings(new AiSettings(AiSettings.DefaultModel, key));
            root.SaveConversations([closed]);
            lung.SaveConversations([conversation with { Title = "Pregunta ficticia de EPOC" }]);
            if (root.LoadAiSettings().Key != key || root.LoadConversations().Single().Summary != closed.Summary ||
                lung.LoadConversations().Single().Title != "Pregunta ficticia de EPOC" ||
                root.ForArea(HealthArea.Hearing).LoadConversations().Count != 0)
                throw new InvalidOperationException("The conversations or the API configuration did not stay isolated.");
            foreach (var name in new[] { "openrouter.dat", "ai-conversation.dat" })
                if (Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory, name))).Contains(name == "openrouter.dat" ? key : "Consulta de ejemplo"))
                    throw new InvalidOperationException("The AI configuration or conversation was stored as plaintext.");
            if (AiThreadContext.Size(conversation, new string('a', AiThreadContext.Budget)) <= AiThreadContext.Budget)
                throw new InvalidOperationException("The context budget did not account for conversation history.");

            HttpResponseMessage Reply(HttpStatusCode code, string json) =>
                new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            using var http = new HttpClient(new AiHttpStub(async (request, cancellation) =>
            {
                if (request.Method != HttpMethod.Post || request.RequestUri?.AbsoluteUri != "https://openrouter.ai/api/v1/chat/completions" ||
                    request.Headers.Authorization?.Parameter != key)
                    throw new InvalidOperationException("The request used the wrong endpoint or authentication.");
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellation));
                var payload = json.RootElement;
                var messages = payload.GetProperty("messages");
                var last = messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!;
                if (last.StartsWith("Convierte esta búsqueda", StringComparison.Ordinal))
                    return messages.GetArrayLength() != 2 || !messages[0].GetProperty("content").GetString()!.Contains("enfermedad inflamatoria intestinal")
                        ? throw new InvalidOperationException("A search translation carried a conversation or lacked the notebook.")
                        : Reply(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"**Términos:** Crohn disease fatigue anemia\n\nNota: he añadido la enfermedad."}}]}""");
                if (last.StartsWith("Voy a crear", StringComparison.Ordinal))
                    return messages.GetArrayLength() != 2 ? throw new InvalidOperationException("A notebook brief request carried a conversation.")
                        : last.Contains("«Inventada»")
                            ? Reply(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"DESCONOCIDA"}}]}""")
                            : Reply(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"Este chat pertenece al cuaderno «Migraña»: **migraña**, un tipo de cefalea primaria. Sirve para seguir diarios de crisis y leer estudios sobre tratamientos preventivos con neurología."}}]}""");
                if (payload.GetProperty("model").GetString() != AiSettings.DefaultModel ||
                    payload.GetProperty("provider").GetProperty("sort").GetString() != "price" ||
                    payload.GetProperty("reasoning").GetProperty("effort").GetString() != "low" ||
                    payload.GetProperty("max_tokens").GetInt32() != OpenRouterClient.MaxTokens ||
                    messages[0].GetProperty("role").GetString() != "system" ||
                    messages[1].GetProperty("content").GetString() != "¿Qué se estudió?")
                    throw new InvalidOperationException("The OpenRouter payload had the wrong conversation.");
                return messages[messages.GetArrayLength() - 1].GetProperty("content").GetString() switch
                {
                    "límite" => Reply(HttpStatusCode.BadRequest, """{"error":{"code":"context_length_exceeded","message":"Maximum context length exceeded"}}"""),
                    "cuaderno" when !messages[0].GetProperty("content").GetString()!.Contains("enfermedad inflamatoria intestinal") =>
                        throw new InvalidOperationException("The notebook brief was not sent in the system prompt."),
                    "saldo 401" => Reply(HttpStatusCode.Unauthorized, """{"error":{"code":401,"message":"No auth"}}"""),
                    "saldo 402" => Reply(HttpStatusCode.PaymentRequired, """{"error":{"code":402,"message":"Insufficient credits"}}"""),
                    "saldo 403" => Reply(HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"Key limit exceeded"}}"""),
                    "cortada" => Reply(HttpStatusCode.OK, """{"choices":[{"finish_reason":"length","message":{"role":"assistant","content":"Qué tasas"}}]}"""),
                    _ => Reply(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"Respuesta de prueba."}}]}""")
                };
            }));
            var client = new OpenRouterClient(http);
            var history = AiThreadContext.Messages(conversation);
            if (client.AskAsync(key, AiSettings.DefaultModel, history, "Continúa", default).GetAwaiter().GetResult() != "Respuesta de prueba.")
                throw new InvalidOperationException("OpenRouter response parsing failed.");
            foreach (var status in new[] { "401", "402", "403" })
                try
                {
                    client.AskAsync(key, AiSettings.DefaultModel, history, "saldo " + status, default).GetAwaiter().GetResult();
                    throw new InvalidOperationException("A credit or key error was ignored.");
                }
                catch (InvalidOperationException ex) when (ex.Message == OpenRouterClient.AdminNote) { }
            if (client.AskAsync(key, AiSettings.DefaultModel, history, "cortada", default).GetAwaiter().GetResult() !=
                "Qué tasas\n\n" + OpenRouterClient.CutNote)
                throw new InvalidOperationException("A truncated answer was shown as if it were complete.");
            if (client.AskAsync(key, AiSettings.DefaultModel, history, "cuaderno", default, HealthArea.Crohn.AiBrief)
                    .GetAwaiter().GetResult() != "Respuesta de prueba.")
                throw new InvalidOperationException("The notebook request failed.");
            // Cada enfermedad nueva genera su propio contexto; se guarda cifrado y sustituye al genérico.
            var migraine = HealthArea.Custom("Migraña");
            var generated = client.WriteBriefAsync(key, AiSettings.DefaultModel, "Migraña", default).GetAwaiter().GetResult();
            if (generated is null || generated.Contains("**") || !generated.StartsWith("Este chat pertenece al cuaderno «Migraña»") ||
                client.WriteBriefAsync(key, AiSettings.DefaultModel, "Inventada", default).GetAwaiter().GetResult() is not null ||
                !OpenRouterClient.BriefRequest("Migraña").Contains(HealthArea.Crohn.DefaultBrief) ||
                !migraine.NeedsGeneratedBrief || HealthArea.Crohn.NeedsGeneratedBrief)
                throw new InvalidOperationException("The notebook brief was not generated as expected.");
            root.SaveAiBriefs(new() { [migraine.Key] = generated });
            if (root.LoadAiBriefs()[migraine.Key] != generated ||
                Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory, "ai-briefs.dat"))).Contains("cefalea") ||
                migraine.AiBriefFrom(root.LoadAiBriefs().GetValueOrDefault(migraine.Key)) != generated + HealthArea.OtherDiseaseNote ||
                migraine.AiBriefFrom(null) != migraine.AiBrief || HealthArea.Crohn.AiBriefFrom(" ") != HealthArea.Crohn.AiBrief)
                throw new InvalidOperationException("The notebook brief was not stored or used correctly.");
            File.Delete(Path.Combine(directory, "ai-briefs.dat"));
            if (HealthArea.All.Concat([HealthArea.Custom("Migraña")]).Select(area => area.AiBrief).Distinct().Count() != 4 ||
                !HealthArea.Custom("Migraña").AiBrief.Contains("«Migraña»") || !HealthArea.Lung.AiBrief.Contains("EPOC") ||
                !HealthArea.Hearing.AiBrief.Contains("audición"))
                throw new InvalidOperationException("Each notebook needs its own AI brief.");
            VerifyEuropePmc();
            VerifyServerMode();
            VerifySync.Run();
            if (client.SearchTermsAsync(key, AiSettings.DefaultModel, "cansancio y anemia", HealthArea.Crohn.AiBrief, default)
                    .GetAwaiter().GetResult() != "Crohn disease fatigue anemia" ||
                !OpenRouterClient.SearchTermsRequest("cansancio").EndsWith("Búsqueda: cansancio") ||
                OpenRouterClient.CleanSearchTerms("Qué tasas\n\n" + OpenRouterClient.CutNote) is not null ||
                OpenRouterClient.CleanSearchTerms(string.Join(" ", Enumerable.Repeat("palabra", 30))) is not null ||
                OpenRouterClient.CleanSearchTerms("«ulcerative colitis diet».") != "ulcerative colitis diet")
                throw new InvalidOperationException("The Spanish search was not turned into usable English terms.");
            try
            {
                client.AskAsync(key, AiSettings.DefaultModel, history, "límite", default).GetAwaiter().GetResult();
                throw new InvalidOperationException("The provider's context rejection was ignored.");
            }
            catch (AiContextException) { }
            return closed;
        }
        finally
        {
            var folder = Path.Combine(directory, HealthArea.Lung.Key);
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
        }
    }

    /// <summary>La copia semanal de todos los cuadernos, los ajustes cifrados y lo que se guarda desde estudios y respuestas.</summary>
    private static void VerifyAutoBackupAndNotes(JournalStore root, string directory)
    {
        var folder = Path.Combine(directory, "copias");
        var lung = root.ForArea(HealthArea.Lung);
        try
        {
            root.SavePreferences(new AppPreferences(BackupFolder: @"E:\Copias secretas"));
            if (root.LoadPreferences().BackupFolder != @"E:\Copias secretas" ||
                Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory, "preferencias.dat"))).Contains("secretas"))
                throw new InvalidOperationException("The preferences were not stored encrypted.");
            var now = new DateTime(2026, 12, 1, 10, 0, 0);
            if (AutoBackup.Due(new AppPreferences(), now) || !AutoBackup.Due(new AppPreferences(BackupFolder: folder), now) ||
                AutoBackup.Due(new AppPreferences(BackupFolder: folder, LastAutoBackup: now.AddDays(-6)), now) ||
                !AutoBackup.Due(new AppPreferences(BackupFolder: folder, LastAutoBackup: now.AddDays(-7)), now))
                throw new InvalidOperationException("The weekly backup schedule is wrong.");
            try
            {
                AutoBackup.Run(root, HealthArea.All, folder, now);
                throw new InvalidOperationException("A missing backup folder was ignored.");
            }
            catch (DirectoryNotFoundException) { }
            Directory.CreateDirectory(folder);
            lung.Save(new Journal { Consultation = "Nota de EPOC" });
            File.WriteAllText(Path.Combine(folder, "EPOC-copia-propia.zip"), "no es mía");
            for (var week = 0; week < 6; week++)
                if (AutoBackup.Run(root, HealthArea.All, folder, now.AddDays(week * 7)) != 2)
                    throw new InvalidOperationException("The backup did not copy exactly the notebooks that have data.");
            var copies = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).ToArray();
            if (copies.Count(c => c.StartsWith("EPOC-copia-auto-")) != AutoBackup.Keep ||
                copies.Count(c => c.StartsWith("EII-Chron-copia-auto-")) != AutoBackup.Keep ||
                !copies.Contains("EPOC-copia-propia.zip") || copies.Any(c => c.StartsWith("Hipoacusia")) ||
                !copies.Contains("EPOC-copia-auto-2027-01-05.zip") || copies.Contains("EPOC-copia-auto-2026-12-08.zip"))
                throw new InvalidOperationException("Old automatic copies were not pruned correctly.");
            using (var input = File.OpenRead(Path.Combine(folder, "EPOC-copia-auto-2027-01-05.zip")))
                if (JournalStore.BackupArea(input).Key != HealthArea.Lung.Key)
                    throw new InvalidOperationException("An automatic copy belongs to the wrong notebook.");
            using (var input = File.OpenRead(Path.Combine(folder, "EPOC-copia-auto-2027-01-05.zip")))
                if (lung.RestoreBackup(input, lung.Load()).Consultation != "Nota de EPOC")
                    throw new InvalidOperationException("An automatic copy could not be restored.");
            if (AutoBackup.FileName("Mi: enfermedad?") != "Mi_ enfermedad_" || AutoBackup.FileName(" . ") != "Cuaderno")
                throw new InvalidOperationException("Notebook names were not made safe for file names.");

            var study = MainWindow.AnswerTitle("Explícame este estudio en español sencillo.\n\nGuselkumab en Crohn\nAutores · Revista · 2025");
            var plain = MainWindow.AnswerTitle("¿Qué es la calprotectina?");
            if (study != ("Guselkumab en Crohn", "¿Qué aporta este estudio?") || plain != ("¿Qué es la calprotectina?", "¿Qué es la calprotectina?"))
                throw new InvalidOperationException("A saved answer got the wrong title.");
            var reading = MainWindow.ConsultationFindings(new Topic(Guid.NewGuid(), "T", "Resumida", "Q",
                "## Qué encontraron\n- **Mejoró** la `remisión`\n\n" + OpenRouterClient.CutNote, "https://pubmed.ncbi.nlm.nih.gov/1/"));
            if (reading != "Qué encontraron\n- Mejoró la remisión\nFuente: https://pubmed.ncbi.nlm.nih.gov/1/")
                throw new InvalidOperationException("A saved reading was not cleaned for the consultation summary.");
        }
        finally
        {
            File.Delete(Path.Combine(directory, "preferencias.dat"));
            foreach (var path in new[] { folder, Path.Combine(directory, HealthArea.Lung.Key) })
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>Sin clave en el equipo, la app pregunta al servidor propio: a /api/ia, por HTTPS y sin mandar clave.</summary>
    private static void VerifyServerMode()
    {
        var previous = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        var previousServer = Environment.GetEnvironmentVariable("EII_SERVIDOR");
        try
        {
            Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", null);
            Environment.SetEnvironmentVariable("EII_SERVIDOR", null);
            var settings = new AiSettings(AiSettings.DefaultModel, null);
            if (!settings.UsesServer || settings.EffectiveKey != AiSettings.ServerPrefix + AiSettings.DefaultServer ||
                !OpenRouterClient.ValidKey(settings.EffectiveKey) || new AiSettings(AiSettings.DefaultModel, "sk-propia").UsesServer)
                throw new InvalidOperationException("Without a local key the app does not use the server.");
            Environment.SetEnvironmentVariable("EII_SERVIDOR", "https://otro.ejemplo.ts.net/");
            if (settings.EffectiveKey != AiSettings.ServerPrefix + "https://otro.ejemplo.ts.net")
                throw new InvalidOperationException("EII_SERVIDOR was ignored.");

            Uri? address = null;
            string? authorization = "sin pedir";
            using var http = new HttpClient(new AiHttpStub((request, _) =>
            {
                address = request.RequestUri;
                authorization = request.Headers.Authorization?.ToString();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PaymentRequired)
                {
                    Content = new StringContent("""{"error":{"code":402,"message":"Insufficient credits"}}""", Encoding.UTF8, "application/json")
                });
            }));
            var client = new OpenRouterClient(http);
            try
            {
                client.AskAsync(settings.EffectiveKey, AiSettings.DefaultModel, [], "Hola", default).GetAwaiter().GetResult();
                throw new InvalidOperationException("A server credit error was ignored.");
            }
            catch (InvalidOperationException ex) when (ex.Message == OpenRouterClient.AdminNote) { }
            if (address?.AbsoluteUri != "https://otro.ejemplo.ts.net/api/ia" || authorization is not null)
                throw new InvalidOperationException("The server request went to the wrong address or carried a key.");
            try
            {
                client.AskAsync(AiSettings.ServerPrefix + "http://inseguro.ejemplo", AiSettings.DefaultModel, [], "Hola", default)
                    .GetAwaiter().GetResult();
                throw new InvalidOperationException("A plain HTTP server was accepted.");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("no es válida")) { }
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", previous);
            Environment.SetEnvironmentVariable("EII_SERVIDOR", previousServer);
        }
    }

    private static void VerifyMarkdown(string preview)
    {
        const string sample = "## Qué investigaron\nEs un **caso clínico**, no un ensayo.\n\n- **Muestra:** una paciente de 26 años\n" +
            "- Fármaco: `guselkumab`\n  - Dosis: no consta\n1. Primer límite\n> Nota al margen\n---\n| Grupo | Tasa |\n|---|---|\n| A | 29,5 % |\n" +
            "Un asterisco suelto * y un ** sin cerrar.";
        var document = MainWindow.MarkdownDocument(sample, Brushes.Black);
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        var text = string.Join("\n", paragraphs.Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text));
        if (paragraphs.Length != 10 || paragraphs[0].FontWeight != FontWeights.SemiBold ||
            !paragraphs[1].Inlines.OfType<Bold>().Any(b => new TextRange(b.ContentStart, b.ContentEnd).Text == "caso clínico") ||
            !text.Contains("•  Muestra: una paciente") || !text.Contains("1. Primer límite") || text.Contains("**caso") ||
            text.Contains("|---|") || !text.Contains("Un asterisco suelto * y un ** sin cerrar."))
            throw new InvalidOperationException("The AI answer formatting is wrong.");
        var box = new RichTextBox { Document = MainWindow.MarkdownDocument(sample, Brushes.Black), Width = 320, BorderThickness = new Thickness(0) };
        box.Measure(new Size(320, double.PositiveInfinity));
        box.Arrange(new Rect(box.DesiredSize));
        box.UpdateLayout();
        var bitmap = new RenderTargetBitmap(320, Math.Max(1, (int)Math.Ceiling(box.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(box);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.ChangeExtension(preview, ".markdown.png"));
        png.Save(file);
    }

    private static void VerifyEuropePmc()
    {
        if (EuropePmcClient.Query(" crohn diet ", StudyFilter.Reviews) !=
            "(crohn diet) AND HAS_ABSTRACT:y AND (PUB_TYPE:\"review\" OR PUB_TYPE:\"systematic-review\" OR PUB_TYPE:\"meta-analysis\")")
            throw new InvalidOperationException("The Europe PMC query was built incorrectly.");
        using var sample = JsonDocument.Parse("""
            {"id":"1","source":"MED","pmid":"123","doi":"10.1/x","title":"A <i>trial</i> of diet","authorString":"Doe J, Roe R.",
             "pubYear":"2025","journalInfo":{"journal":{"title":"Gut"}},
             "pubTypeList":{"pubType":["Journal Article","Randomized Controlled Trial"]},
             "abstractText":"<h4>Background</h4>Diet matters &amp; helps.<h4>Results</h4>It <b>worked</b> (<i>P</i><0.017], n=40 <sub>1</sub>)."}
            """);
        var study = EuropePmcClient.Read(sample.RootElement)
            ?? throw new InvalidOperationException("A Europe PMC result with an abstract was ignored.");
        if (study.Title != "A trial of diet" || study.Kind != "Ensayo aleatorizado" || study.Link != "https://pubmed.ncbi.nlm.nih.gov/123/" ||
            study.Citation != "Doe J, Roe R. · Gut · 2025" || study.Abstract != "Background: Diet matters & helps.\nResults: It worked (P<0.017], n=40 1)." ||
            !study.Prompt().Contains("Resumen original:\nBackground: Diet matters") || !study.Prompt().StartsWith("Explícame este estudio"))
            throw new InvalidOperationException("The Europe PMC result was read incorrectly.");
        using var noAbstract = JsonDocument.Parse("""{"title":"Sin resumen"}""");
        if (EuropePmcClient.Read(noAbstract.RootElement) is not null)
            throw new InvalidOperationException("A result without an abstract was offered to the AI.");
    }

    private sealed class AiHttpStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handle(request, cancellationToken);
    }

    private static void VerifyAreaIsolation(JournalStore root, string directory)
    {
        var hearing = root.ForArea(HealthArea.Hearing);
        var lung = root.ForArea(HealthArea.Lung);
        try
        {
            var date = new DateOnly(2026, 11, 30);
            var initial = root.Load();
            if (hearing.Load().Topics.Count != 0 || lung.Load().Topics.Count != 0)
                throw new InvalidOperationException("A new workspace inherited Crohn research.");
            hearing.Save(new Journal { Timeline = [new(Guid.NewGuid(), date, "Cita", "Hipoacusia ficticia", "")] });
            lung.Save(new Journal { Timeline = [new(Guid.NewGuid(), date, "Cita", "EPOC ficticia", "")] });
            if (hearing.Load().Timeline.Single().Title != "Hipoacusia ficticia" ||
                lung.Load().Timeline.Single().Title != "EPOC ficticia" ||
                !root.Load().Timeline.SequenceEqual(initial.Timeline))
                throw new InvalidOperationException("Workspaces did not keep separate data.");
            var copy = Path.Combine(directory, "hearing.zip");
            hearing.ExportBackup(copy, hearing.Load());
            try
            {
                lung.RestoreBackup(copy, lung.Load());
                throw new InvalidOperationException("A backup could be restored into an unrelated workspace.");
            }
            catch (InvalidDataException ex) when (ex.Message.Contains(HealthArea.Hearing.Name)) { }
            if (lung.Load().Timeline.Single().Title != "EPOC ficticia")
                throw new InvalidOperationException("A rejected backup changed the workspace.");
        }
        finally
        {
            foreach (var area in new[] { HealthArea.Hearing, HealthArea.Lung })
            {
                var folder = Path.Combine(directory, area.Key);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
        }
    }

    private static void VerifyBackupAndReport(JournalStore source, string directory, string preview)
    {
        var sample = ReferenceMaterial.Example();
        var book = source.Load();
        var report = book.Reports.Single();
        var analysis = book.Readings.Single();
        var target = Path.Combine(directory, "restore-check");
        Directory.CreateDirectory(target);
        try
        {
            book.Topics.AddRange(sample.Topics);
            book.Timeline.AddRange(sample.Timeline);
            book.Consultation = "¿Podemos revisar la evolución?";
            source.Save(book);
            var backup = Path.Combine(directory, "backup.zip");
            source.ExportBackup(backup, book);
            // Version 1.2 wrote this same format without identifying the Crohn notebook.
            using (var zip = ZipFile.Open(backup, ZipArchiveMode.Update))
            {
                var oldManifest = zip.GetEntry("eii-chron.json")!;
                JsonObject manifest;
                using (var stream = oldManifest.Open()) manifest = JsonNode.Parse(stream)!.AsObject();
                manifest.Remove("Area");
                oldManifest.Delete();
                using var replacement = zip.CreateEntry("eii-chron.json").Open();
                JsonSerializer.Serialize(replacement, manifest);
            }
            var cleanStore = new JournalStore(target);
            var restored = cleanStore.RestoreBackup(backup, cleanStore.Load());
            var attachment = restored.Reports.Single();
            if (attachment.Id == report.Id || attachment.Photos![0].Id == report.Photos![0].Id ||
                !source.GetDocument(report.Photos[0].Id).SequenceEqual(cleanStore.GetDocument(attachment.Photos[0].Id)) ||
                restored.Readings.Single().ReportId != attachment.Id || restored.Readings.Single().Qualifier != analysis.Qualifier ||
                !restored.Timeline.SequenceEqual(book.Timeline) || restored.Consultation != book.Consultation ||
                JsonSerializer.Serialize(restored.Topics) != JsonSerializer.Serialize(book.Topics))
                throw new InvalidOperationException("Restoring the copy did not preserve data or references.");
            var corrupted = Path.Combine(directory, "corrupted.zip");
            File.Copy(backup, corrupted);
            using (var zip = ZipFile.Open(corrupted, ZipArchiveMode.Update))
            {
                var original = zip.Entries.First(entry => entry.FullName.StartsWith("documentos/", StringComparison.Ordinal));
                var name = original.FullName;
                original.Delete();
                using var modified = zip.CreateEntry(name).Open();
                modified.WriteByte(22);
            }
            try
            {
                cleanStore.RestoreBackup(corrupted, restored);
                throw new InvalidOperationException("A corrupted copy was accepted.");
            }
            catch (InvalidDataException) { }
            if (cleanStore.Load().Reports.Single().Id != attachment.Id || Directory.GetFiles(target, "*.dat").Length != 3)
                throw new InvalidOperationException("A rejected restore changed the installed data.");

            var comparison = sample.Readings.Where(r => r.Marker == "Calprotectina fecal").ToArray();
            var older = comparison[1];
            var newer = comparison[2];
            if (DateComparison.Difference([older], [newer]).Change != 60 ||
                DateComparison.Difference([older], [newer with { Unit = "mg/g" }]).Change is not null ||
                DateComparison.Difference([older with { Method = null }], [newer]).Change is not null ||
                DateComparison.Difference([older], [newer with { Qualifier = "<" }]).Change is not null ||
                DateComparison.Difference([older, older], [newer]).Change is not null)
                throw new InvalidOperationException("The comparison mishandled incompatible measurements.");

            var entry = new ConsultationItem("Resultados", "18 nov 2026 · Calprotectina fecal · <5 µg/g",
                "Informe: analítica ficticia, pág. 2 · Rango del informe: 0–50");
            using var output = new MemoryStream();
            ConsultationPdf.Write(output, "29 nov 2026", book.Consultation, [entry]);
            var (pdf, buffer) = MainWindow.OpenPdf(output.ToArray()).GetAwaiter().GetResult();
            using (buffer)
            {
                if (pdf.PageCount != 1) throw new InvalidOperationException("A brief consultation report should fit on one page.");
                var bitmap = MainWindow.RenderPdfPage(pdf, 0, 880).GetAwaiter().GetResult();
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.ChangeExtension(preview, ".pdf-preview.png"));
                png.Save(file);
            }
            output.SetLength(0);
            ConsultationPdf.Write(output, "29 nov 2026", book.Consultation, Enumerable.Repeat(entry, 70).ToArray());
            var (longPdf, longBuffer) = MainWindow.OpenPdf(output.ToArray()).GetAwaiter().GetResult();
            using (longBuffer)
                if (longPdf.PageCount < 2) throw new InvalidOperationException("Long consultation reports did not paginate.");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(target)) File.Delete(file);
            Directory.Delete(target);
        }
    }

    private static void VerifyPaperWorkflow(JournalStore store, string directory)
    {
        var date = new DateOnly(2026, 11, 29);
        var fromMarkdown = ReadingImport.FromTable(
            "| Fecha | Marcador | Valor | Unidad | Rango | Página |\n|---|---|---|---|---|---|\n| 29/11/2026 | Calprotectina fecal | <5 | µg/g | 0-50 | 2 |", null).Single();
        var fromTsv = ReadingImport.FromTable("Marcador\tValor\tUnidad\tRango\nFerritina\t28,4\tng/mL\t15-150", date).Single();
        if (!ReadingImport.TryReading(fromMarkdown, null, out var limit, out _) || limit is not { Value: 5, Qualifier: "<", Page: 2, ReportedValue: "<5" })
            throw new InvalidOperationException("Markdown import lost the threshold or page.");
        if (!ReadingImport.TryReading(fromTsv, null, out var decimalReading, out _) || decimalReading?.Value != 28.4m || decimalReading.Date != date)
            throw new InvalidOperationException("TSV import lost the date or decimal separator.");
        fromTsv.Value = "1.234,00";
        if (ReadingImport.TryReading(fromTsv, null, out _, out _))
            throw new InvalidOperationException("An ambiguous formatted number was accepted.");

        var path = Path.Combine(directory, "analitica-ficticia.png");
        using (var image = new System.Drawing.Bitmap(1100, 300))
        using (var canvas = System.Drawing.Graphics.FromImage(image))
        using (var font = new System.Drawing.Font("Segoe UI", 36))
        {
            canvas.Clear(System.Drawing.Color.White);
            canvas.DrawString("Ferritina 28,4 ng/mL 15-150", font, System.Drawing.Brushes.Black, 45, 52);
            canvas.DrawString("Calprotectina fecal <5 ug/g 0-50", font, System.Drawing.Brushes.Black, 45, 145);
            image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        var synthetic = new BitmapImage();
        synthetic.BeginInit();
        synthetic.CacheOption = BitmapCacheOption.OnLoad;
        synthetic.UriSource = new Uri(path);
        synthetic.EndInit();
        synthetic.Freeze();
        var first = new ScanPage(Guid.NewGuid(), 0);
        var second = new ScanPage(Guid.NewGuid(), 1);
        var test = new Journal();
        var pending = new Report(Guid.NewGuid(), date, "Prueba ficticia", "Analítica", "", "", Status: "Esperando resultado", ExpectedDate: date.AddDays(4));
        test.Reports.Add(pending);
        store.Save(test);
        if (store.Load().Reports.Single().ExpectedDate != date.AddDays(4)) throw new InvalidOperationException("The expected date did not persist.");
        store.Import(first.Id, path);
        store.Import(second.Id, path);
        test.Reports[0] = pending with { Photos = [second, first], Status = "Pendiente de revisar" };
        test.Readings.Add(limit with { ReportId = pending.Id });
        store.Save(test);
        var saved = store.Load();
        if (!saved.Reports.Single().HasDocument || saved.Reports.Single().Stage != "Pendiente de revisar" ||
            !saved.Reports.Single().Photos!.SequenceEqual(new[] { second, first }) || saved.Readings.Single().Qualifier != "<")
            throw new InvalidOperationException("The attachment order, rotation, or threshold did not persist.");
        if (PhotoOcr.Rotate(synthetic, 1).PixelWidth != synthetic.PixelHeight)
            throw new InvalidOperationException("Photo rotation did not swap the dimensions.");
        using var ocr = new PhotoOcr();
        var recognised = ocr.Read(synthetic, 1, date);
        if (!recognised.Any(row => row.Marker.Contains("Ferritina", StringComparison.OrdinalIgnoreCase) &&
            ReadingImport.TryReading(row, null, out var reading, out _) && reading?.Value == 28.4m && row.Source is { Length: > 0 }))
            throw new InvalidOperationException("OCR did not return the expected result and reference image. " +
                string.Join(" | ", recognised.Select(r => $"{r.Original}; {r.Marker} · {r.Value} · {r.Unit} · {r.Page} · {r.Source?.Length}")));
        if (!recognised.Any(row => row.Marker.Contains("Calprotectina", StringComparison.OrdinalIgnoreCase) &&
            ReadingImport.TryReading(row, null, out var reading, out _) && reading is { Value: 5, Qualifier: "<" }))
            throw new InvalidOperationException("OCR did not keep the expected inequality.");
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject node)
    {
        yield return node;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Visuals(VisualTreeHelper.GetChild(node, i)))
                yield return child;
    }

    private static byte[] MakePdf()
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Contents 5 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << >> /Contents 5 0 R >>",
            "<< /Length 14 >>\nstream\n0 0 25 25 re f\nendstream"
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var start = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
#endif
