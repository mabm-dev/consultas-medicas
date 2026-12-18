using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Chron;

internal sealed partial class MainWindow
{
    private sealed class AiConversation(JournalStore storage, HealthArea area)
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal JournalStore Storage { get; } = storage;
        internal HealthArea Area { get; } = area;
        internal List<AiThread> Threads { get; set; } = [];
        internal Guid Selected { get; set; }
        internal AiThread Thread => Threads.Single(thread => thread.Id == Selected);
        internal readonly Dictionary<Guid, string> Drafts = new();
        internal readonly Dictionary<Guid, string> Messages = new();
        internal string Draft { get => Drafts.GetValueOrDefault(Selected, ""); set => Drafts[Selected] = value; }
        internal string Status { get; set; } = "";
        internal int VisibleTurns { get; set; } = 15;
        internal bool Available { get; set; } = true;
    }

    private readonly Dictionary<string, AiConversation> conversations = new();
    private AiConversation chat = null!;
    private AiSettings aiSettings = new(AiSettings.DefaultModel, null);
    private CancellationTokenSource? aiRequest;
    private AiConversation? requesting;
    private Guid? requestingThread;
    private Action<bool>? updateAiPanel;
    private TextBox? aiComposer;
    private bool applyingDraft;
    private bool applyingList;
    // Contexto de la IA por cuaderno (ai-briefs.dat). null si no se pudo leer: entonces no se sobrescribe.
    private Dictionary<string, string>? aiBriefs;

    private string BriefFor(HealthArea area) => area.AiBriefFrom(aiBriefs?.GetValueOrDefault(area.Key));

    /// <summary>Un cuaderno propio sin contexto guardado lo genera con la IA (al crearlo o en su primera consulta).</summary>
    private async Task EnsureBrief(HealthArea area, string key, CancellationToken cancellation)
    {
        if (!area.NeedsGeneratedBrief || aiBriefs is null || aiBriefs.ContainsKey(area.Key)) return;
        var brief = await OpenRouterClient.Default.WriteBriefAsync(key, aiSettings.Model, area.Name, cancellation);
        if (brief is null || aiBriefs.ContainsKey(area.Key)) return;
        var updated = new Dictionary<string, string>(aiBriefs) { [area.Key] = brief };
        rootStore.SaveAiBriefs(updated);
        aiBriefs = updated;
    }

    private async void GenerateBriefInBackground(HealthArea area)
    {
        var key = aiSettings.EffectiveKey;
        if (string.IsNullOrWhiteSpace(key) || !OpenRouterClient.ValidKey(key)) return;
        try { await EnsureBrief(area, key, CancellationToken.None); }
        catch (Exception) { /* Se vuelve a intentar en la primera consulta del cuaderno. */ }
    }

    private void EditBrief()
    {
        var area = chat.Area;
        if (aiBriefs is null)
        {
            Error("No se pudo leer el contexto guardado de los cuadernos.");
            return;
        }
        var fields = new StackPanel();
        Add(fields, Text("Lo lee la IA antes de cada pregunta de este cuaderno: de qué enfermedad hablamos y para qué sirve " +
            "el chat. Puedes corregirlo. Si lo vacías, se usa el de serie.", 13, Muted), 8);
        var box = Input(aiBriefs.GetValueOrDefault(area.Key) ?? area.DefaultBrief, "Contexto de la IA", true);
        box.MinHeight = 170;
        box.MaxLength = HealthArea.MaxBrief;
        Add(fields, Field($"Contexto de {area.Name}", box), 8);
        var note = Text("", 12, Accent);
        Button? generate = null;
        generate = Action("Generar con la IA", async () =>
        {
            var key = aiSettings.EffectiveKey;
            if (string.IsNullOrWhiteSpace(key) || !OpenRouterClient.ValidKey(key))
            {
                note.Text = "La conexión de IA no está disponible en este equipo.";
                return;
            }
            generate!.IsEnabled = false;
            note.Text = "Generando…";
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var brief = await OpenRouterClient.Default.WriteBriefAsync(key, aiSettings.Model, area.Name, timeout.Token);
                if (brief is null) note.Text = "La IA no reconoce esa enfermedad. Escríbelo a mano.";
                else { box.Text = brief; note.Text = "Revísalo y pulsa Guardar."; }
            }
            catch (Exception) { note.Text = "No se pudo generar. Prueba más tarde."; }
            finally { generate!.IsEnabled = true; }
        });
        Add(fields, generate, 6);
        Add(fields, note);
        EditDialog("Contexto de la IA", fields, () =>
        {
            var text = string.Join(" ", box.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var updated = new Dictionary<string, string>(aiBriefs);
            if (text.Length == 0 || text == area.DefaultBrief) updated.Remove(area.Key);
            else updated[area.Key] = text;
            try { rootStore.SaveAiBriefs(updated); }
            catch (Exception) { return "No se pudo guardar el contexto en este equipo."; }
            aiBriefs = updated;
            return null;
        });
    }

    private Border CreateAiAside()
    {
        try { aiSettings = rootStore.LoadAiSettings(); }
        catch (Exception) { /* The rest of the app remains available if the local credential cannot be read. */ }
        try { aiBriefs = rootStore.LoadAiBriefs(); }
        catch (Exception) { aiBriefs = null; }
        SetAiArea(Area);
        var dock = new DockPanel { Margin = new Thickness(13, 16, 13, 12), LastChildFill = true };
        var header = new StackPanel();
        Add(header, Text("Consulta a la IA", 21, Ink, true), 3);
        var areaLabel = Text("", 13, Accent, true);
        Add(header, areaLabel, 8);
        var newThread = Action("Nueva conversación", () => CreateThread(false));
        Add(header, newThread, 8);
        Add(header, Text("Conversaciones", 13, Ink, true), 4);
        var threadList = new ListBox
        {
            Height = 82, DisplayMemberPath = nameof(AiThread.DisplayTitle), SelectedValuePath = nameof(AiThread.Id),
            BorderBrush = Line, Background = Surface, Foreground = Ink
        };
        AutomationProperties.SetName(threadList, "Conversaciones guardadas");
        ScrollViewer.SetHorizontalScrollBarVisibility(threadList, ScrollBarVisibility.Disabled);
        threadList.SelectionChanged += (_, _) =>
        {
            if (applyingList || threadList.SelectedValue is not Guid id || id == chat.Selected) return;
            chat.Selected = id;
            chat.VisibleTurns = 15;
            updateAiPanel?.Invoke(true);
        };
        Add(header, threadList, 7);
        var threadActions = new WrapPanel();
        var restart = Action("Borrar conversación", DeleteConversation);
        Add(threadActions, restart, 5);
        var briefButton = Action("Contexto", EditBrief);
        briefButton.ToolTip = "Qué sabe la IA de este cuaderno: la enfermedad y para qué sirve el chat";
        Add(threadActions, briefButton, 5);
        var contextLabel = Text("", 12, Muted);
        contextLabel.VerticalAlignment = VerticalAlignment.Center;
        Add(threadActions, contextLabel);
        Add(header, threadActions, 8);
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);

        var footer = new StackPanel();
        var question = Input("", "Escribe tu pregunta a la IA", true);
        aiComposer = question;
        question.MinHeight = 138;
        question.MaxHeight = 190;
        question.MaxLength = 18000;
        question.BorderThickness = new Thickness(0);
        question.Background = Brushes.Transparent;
        question.Padding = new Thickness(5, 6, 5, 5);
        question.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var placeholder = Text("Escribe una pregunta", 14, Muted);
        placeholder.Margin = new Thickness(5, 6, 0, 0);
        placeholder.VerticalAlignment = VerticalAlignment.Top;
        placeholder.IsHitTestVisible = false;
        var send = ComposerButton("Enviar", "M 0,0 L 17,8 L 0,16 L 4,8 Z", () => SendAi());
        send.ToolTip = "Enviar (Ctrl+Intro)";
        var cancel = ComposerButton("Cancelar", "M 0,0 H 16 V 16 H 0 Z", () => aiRequest?.Cancel());
        cancel.ToolTip = "Cancelar consulta";

        var composeGrid = new Grid();
        composeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        composeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Place(composeGrid, question, 0);
        Place(composeGrid, placeholder, 0);
        Place(composeGrid, send, 1);
        Place(composeGrid, cancel, 1);
        var composer = new Border
        {
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13), Padding = new Thickness(7), Child = composeGrid
        };
        composer.IsKeyboardFocusWithinChanged += (_, _) => composer.BorderBrush = composer.IsKeyboardFocusWithin ? Accent : Line;
        question.TextChanged += (_, _) =>
        {
            placeholder.Visibility = question.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!applyingDraft) chat.Draft = question.Text;
        };
        Add(footer, composer, 7);
        var dictate = DictateButton(question);
        Add(footer, dictate, 5);
        var transfer = Action("Continuar en nueva conversación", () => CreateThread(true), true);
        Add(footer, transfer, 5);
        var status = Text("", 12, Accent);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Add(footer, status, 4);
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);

        var rows = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
        var transcript = new ScrollViewer
        {
            Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 7)
        };
        AutomationProperties.SetName(transcript, "Historial de consultas");
        dock.Children.Add(transcript);
        question.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true;
            if (send.IsEnabled) SendAi();
        };

        updateAiPanel = scrollToEnd =>
        {
            var thread = chat.Thread;
            areaLabel.Text = chat.Area.Name;
            applyingList = true;
            threadList.ItemsSource = chat.Threads.OrderByDescending(t => t.Updated).ToArray();
            threadList.SelectedValue = thread.Id;
            applyingList = false;
            if (question.Text != chat.Draft)
            {
                applyingDraft = true;
                question.Text = chat.Draft;
                applyingDraft = false;
            }
            var busyHere = ReferenceEquals(requesting, chat) && requestingThread == thread.Id;
            var isClosed = thread.Summary is not null;
            question.IsEnabled = chat.Available && !busyHere;
            send.IsEnabled = chat.Available && aiRequest is null && !isClosed;
            send.Visibility = busyHere ? Visibility.Collapsed : Visibility.Visible;
            cancel.Visibility = busyHere ? Visibility.Visible : Visibility.Collapsed;
            restart.IsEnabled = chat.Available && !busyHere && (thread.Turns.Count > 0 || chat.Threads.Count > 1);
            newThread.IsEnabled = chat.Available;
            composer.Visibility = isClosed ? Visibility.Collapsed : Visibility.Visible;
            dictate.Visibility = composer.Visibility;
            dictate.IsEnabled = question.IsEnabled;
            transfer.Visibility = isClosed ? Visibility.Visible : Visibility.Collapsed;
            var percent = Math.Min(100, AiThreadContext.Size(thread) * 100L / AiThreadContext.Budget);
            contextLabel.Text = isClosed ? "Cerrada" : $"Contexto {percent}%";
            status.Text = chat.Status.Length > 0 ? chat.Status
                : chat.Messages.GetValueOrDefault(thread.Id) is { Length: > 0 } message ? message
                : aiRequest is not null && !busyHere ? "Hay una consulta en otra conversación."
                : !isClosed && string.IsNullOrWhiteSpace(aiSettings.EffectiveKey) ? "La conexión de IA no está disponible en este equipo." : "";
            rows.Children.Clear();
            if (thread.Context is not null) Add(rows, ChatMessage("Resumen de la conversación anterior", thread.Context, Tint, true), 10);
            if (thread.Turns.Count == 0 && !isClosed)
                Add(rows, Text("Busca estudios en I+D y pulsa «Preguntar a la IA», o pega un resumen de PubMed y pide una explicación en español.", 14, Muted), 12);
            if (thread.Turns.Count > chat.VisibleTurns)
                Add(rows, Action("Ver preguntas anteriores", () =>
                {
                    chat.VisibleTurns += 15;
                    updateAiPanel?.Invoke(false);
                }), 8);
            foreach (var turn in thread.Turns.TakeLast(chat.VisibleTurns))
            {
                Add(rows, ChatMessage("Tú", turn.Question, Tint), 8);
                if (turn.Answer is null) continue;
                var answer = ChatMessage("Respuesta de la IA", turn.Answer, Surface, true);
                if (!demo && chat.Area.Key == Area.Key && answer.Child is StackPanel body)
                {
                    var keep = Action("Guardar en I+D", () => SaveAnswer(turn), false, "");
                    keep.ToolTip = "Guarda esta explicación como ficha en I+D para releerla o llevarla a la consulta";
                    keep.Margin = new Thickness(0, 6, 0, 0);
                    body.Children.Add(keep);
                }
                Add(rows, answer, 14);
            }
            if (thread.Summary is not null)
                Add(rows, ChatMessage("Resumen de traspaso · extractos", thread.Summary, Tint, true), 10);
            Dispatcher.BeginInvoke(() =>
            {
                if (scrollToEnd) transcript.ScrollToEnd();
                else transcript.ScrollToTop();
            }, DispatcherPriority.Loaded);
        };
        updateAiPanel(true);
        return new Border
        {
            Width = 338, Background = Rail, BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = dock
        };
    }

    /// <summary>
    /// El Markdown sencillo que devuelve la IA, como texto con formato: títulos (#), viñetas (-, *, •), listas numeradas,
    /// citas (>), **negrita** y `código`. Las tablas se muestran en letra de ancho fijo. Lo demás queda como texto.
    /// </summary>
    internal static FlowDocument MarkdownDocument(string text, Brush foreground)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = foreground,
            TextAlignment = TextAlignment.Left
        };
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^([-*_]\s*){3,}$")) continue;
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 6) };
            var heading = System.Text.RegularExpressions.Regex.Match(trimmed, @"^(#{1,6})\s+(.*)$");
            var bullet = System.Text.RegularExpressions.Regex.Match(trimmed, @"^[-*•]\s+(.*)$");
            var numbered = System.Text.RegularExpressions.Regex.Match(trimmed, @"^(\d{1,3}[.)])\s+(.*)$");
            var indent = Math.Min(line.Length - trimmed.Length, 8) * 7;
            if (heading.Success)
            {
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.FontSize = heading.Groups[1].Length <= 2 ? 16 : 15;
                paragraph.Margin = new Thickness(0, 6, 0, 4);
                AddInline(paragraph, heading.Groups[2].Value.Replace("**", ""));
            }
            else if (trimmed.StartsWith('|'))
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^\|[\s:|-]+\|?$")) continue;
                paragraph.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                paragraph.FontSize = 12.5;
                paragraph.Margin = new Thickness(0, 0, 0, 2);
                AddInline(paragraph, trimmed);
            }
            else if (bullet.Success || numbered.Success)
            {
                paragraph.Margin = new Thickness(14 + indent, 0, 0, 4);
                paragraph.TextIndent = -12;
                paragraph.Inlines.Add(new Run(bullet.Success ? "•  " : numbered.Groups[1].Value + " "));
                AddInline(paragraph, bullet.Success ? bullet.Groups[1].Value : numbered.Groups[2].Value);
            }
            else if (trimmed.StartsWith('>'))
            {
                paragraph.FontStyle = FontStyles.Italic;
                paragraph.Margin = new Thickness(10, 0, 0, 6);
                AddInline(paragraph, trimmed.TrimStart('>', ' '));
            }
            else AddInline(paragraph, trimmed);
            document.Blocks.Add(paragraph);
        }
        return document;

        static void AddInline(Paragraph paragraph, string value)
        {
            // **negrita** y `código`; un ** sin pareja se deja tal cual.
            foreach (System.Text.RegularExpressions.Match part in
                     System.Text.RegularExpressions.Regex.Matches(value, @"\*\*(.+?)\*\*|`([^`]+)`|[^*`]+|[*`]"))
            {
                if (part.Groups[1].Success) paragraph.Inlines.Add(new Bold(new Run(part.Groups[1].Value)));
                else if (part.Groups[2].Success)
                    paragraph.Inlines.Add(new Run(part.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas") });
                else paragraph.Inlines.Add(new Run(part.Value));
            }
        }
    }

    private static Button ComposerButton(string name, string shape, Action action)
    {
        var button = Action(name, action, true);
        button.Width = 38;
        button.Height = 38;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(5, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Bottom;
        button.Content = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(shape), Fill = Brushes.White, Width = 15, Height = 15, Stretch = Stretch.Uniform
        };
        return button;
    }

    private static Border ChatMessage(string label, string value, Brush background, bool markdown = false)
    {
        var message = new StackPanel();
        Add(message, Text(label, 12, Accent, true), 4);
        if (markdown)
        {
            // Solo lectura pero seleccionable y copiable, como el cuadro de texto que sustituye.
            var rich = new RichTextBox
            {
                Document = MarkdownDocument(value, Ink), IsReadOnly = true, IsDocumentEnabled = false,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), Background = background, Foreground = Ink,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            AutomationProperties.SetName(rich, label);
            Add(message, rich);
        }
        else
        {
            var body = Input(value, label, true);
            body.IsReadOnly = true;
            body.MinHeight = 0;
            body.BorderThickness = new Thickness(0);
            body.Padding = new Thickness(0);
            body.Background = background;
            Add(message, body);
        }
        var card = Card(message);
        card.Background = background;
        card.Padding = new Thickness(10);
        return card;
    }

    private AiConversation ConversationFor(HealthArea area)
    {
        if (!conversations.TryGetValue(area.Key, out var current))
        {
            current = new AiConversation(rootStore.ForArea(area), area);
            try { current.Threads = current.Storage.LoadConversations(); }
            catch (Exception)
            {
                current.Available = false;
                current.Status = "No se pudo leer el historial guardado de este cuaderno.";
            }
            if (current.Threads.Count == 0) current.Threads.Add(EmptyThread());
            current.Selected = current.Threads.MaxBy(t => t.Updated)!.Id;
            conversations.Add(area.Key, current);
        }
        return current;
    }

    private void SetAiArea(HealthArea area)
    {
        chat = ConversationFor(area);
        updateAiPanel?.Invoke(true);
    }

    private void DeleteConversation()
    {
        var current = chat;
        var thread = current.Thread;
        if (ReferenceEquals(requesting, current) && requestingThread == thread.Id) return;
        if (MessageBox.Show(this, $"¿Borrar «{thread.Title}» de {current.Area.Name} también en los dispositivos sincronizados?", "Borrar conversación",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try
        {
            var threads = current.Threads.Where(t => t.Id != thread.Id).ToList();
            if (threads.Count == 0) threads.Add(EmptyThread());
            current.Storage.DeleteChat(thread.Id, threads);
            current.Threads = threads;
            current.Drafts.Remove(thread.Id);
            current.Messages.Remove(thread.Id);
            current.Selected = threads.MaxBy(t => t.Updated)!.Id;
            current.VisibleTurns = 15;
            current.Status = "";
            _ = SyncChats(current);
        }
        catch (Exception) { current.Messages[thread.Id] = "No se pudo borrar la conversación."; }
        updateAiPanel?.Invoke(true);
    }

    private static AiThread EmptyThread(string? context = null) =>
        new(Guid.NewGuid(), "Nueva conversación", DateTimeOffset.UtcNow, [], context);

    private void CreateThread(bool carrySummary)
    {
        if (!chat.Available) return;
        var previous = chat.Thread;
        var draft = carrySummary ? chat.Draft : "";
        var thread = EmptyThread(carrySummary ? previous.Summary : null);
        try
        {
            var threads = chat.Threads.Append(thread).ToList();
            chat.Storage.SaveConversations(threads);
            chat.Threads = threads;
            chat.Selected = thread.Id;
            chat.Draft = draft;
            chat.VisibleTurns = 15;
            chat.Status = "";
            if (thread.Context is not null) _ = SyncChats(chat);
            updateAiPanel?.Invoke(true);
            aiComposer?.Focus();
        }
        catch (Exception)
        {
            chat.Messages[previous.Id] = "No se pudo crear la conversación.";
            updateAiPanel?.Invoke(false);
        }
    }

    private static void SaveThread(AiConversation conversation, AiThread thread)
    {
        var threads = conversation.Threads.Select(item => item.Id == thread.Id ? thread : item).ToList();
        conversation.Storage.SaveConversations(threads);
        conversation.Threads = threads;
    }

    private void AskAboutAdvance(Advance advance)
    {
        if (chat.Thread.Summary is not null)
        {
            chat.Messages[chat.Selected] = "Elige Continuar en nueva conversación para consultar este avance.";
            updateAiPanel?.Invoke(true);
            return;
        }
        if (chat.Draft.Length == 0 && !(ReferenceEquals(requesting, chat) && requestingThread == chat.Selected))
            chat.Draft = $"Explícame este estudio en español sencillo. Dime a quién se estudió, qué encontraron y qué límites tiene.\n{advance.Title}\n{advance.Link}\n\nResumen para analizar: ";
        updateAiPanel?.Invoke(false);
        aiComposer?.Focus();
        if (aiComposer is not null) aiComposer.CaretIndex = aiComposer.Text.Length;
    }

    /// <summary>Lleva un estudio de Europe PMC a la IA: en una conversación nueva si la actual ya tiene preguntas o texto.</summary>
    private void AskAboutStudy(Study study)
    {
        if (!chat.Available) return;
        if (aiRequest is not null && ReferenceEquals(requesting, chat) && requestingThread == chat.Selected)
        {
            chat.Messages[chat.Selected] = "Espera a que termine la consulta en curso.";
            updateAiPanel?.Invoke(false);
            return;
        }
        if (chat.Thread.Turns.Count > 0 || chat.Thread.Summary is not null || chat.Draft.Trim().Length > 0)
        {
            var previous = chat.Selected;
            CreateThread(false);
            if (chat.Selected == previous) return; // no se pudo crear: no se pisa lo que había escrito
        }
        chat.Draft = study.Prompt();
        updateAiPanel?.Invoke(false);
        aiComposer?.Focus();
        if (aiComposer is not null) aiComposer.CaretIndex = 0;
    }

    private async void SendAi()
    {
        if (aiRequest is not null || !chat.Available) return;
        var current = chat;
        var thread = current.Thread;
        if (thread.Summary is not null) return;
        var prompt = current.Draft.Trim();
        var key = aiSettings.EffectiveKey;
        if (string.IsNullOrWhiteSpace(key) || !OpenRouterClient.ValidKey(key) || !OpenRouterClient.ValidModel(aiSettings.Model))
        {
            current.Messages[thread.Id] = "La conexión de IA no está disponible en este equipo.";
            updateAiPanel?.Invoke(false);
            return;
        }
        if (prompt.Length is 0 or > 18000)
        {
            current.Messages[thread.Id] = "Escribe una pregunta de hasta 18.000 caracteres.";
            updateAiPanel?.Invoke(false);
            return;
        }
        if (AiThreadContext.Size(thread, prompt) > AiThreadContext.Budget)
        {
            if (thread.Turns.Count == 0)
                current.Messages[thread.Id] = "La pregunta no cabe en el contexto. Reduce su tamaño y vuelve a intentarlo.";
            else
                CloseThread(current, thread, "Contexto completo. Continúa en una conversación nueva.");
                _ = SyncChats(current);
            updateAiPanel?.Invoke(true);
            return;
        }
        var history = AiThreadContext.Messages(thread);
        var turn = new AiTurn(Guid.NewGuid(), prompt, null);
        var pending = thread with
        {
            Title = thread.Turns.Count == 0 ? AiThreadContext.Title(prompt) : thread.Title,
            Turns = [.. thread.Turns, turn], Updated = DateTimeOffset.UtcNow
        };
        try { SaveThread(current, pending); }
        catch (Exception)
        {
            current.Messages[thread.Id] = "No se pudo guardar la pregunta en este equipo.";
            updateAiPanel?.Invoke(false);
            return;
        }
        current.Draft = "";
        current.Messages[thread.Id] = "Esperando respuesta…";
        requesting = current;
        requestingThread = thread.Id;
        using var request = new CancellationTokenSource();
        aiRequest = request;
        updateAiPanel?.Invoke(true);
        var answered = false;
        try
        {
            if (current.Area.NeedsGeneratedBrief && aiBriefs?.ContainsKey(current.Area.Key) == false)
            {
                current.Messages[thread.Id] = "Preparando el contexto de este cuaderno…";
                updateAiPanel?.Invoke(true);
                try { await EnsureBrief(current.Area, key, request.Token); }
                catch (Exception) when (!request.IsCancellationRequested) { /* Sigue con el contexto de serie. */ }
                current.Messages[thread.Id] = "Esperando respuesta…";
                updateAiPanel?.Invoke(true);
            }
            var answer = await OpenRouterClient.Default.AskAsync(key, aiSettings.Model, history, prompt, request.Token, BriefFor(current.Area));
            answered = true;
            var completed = pending with { Turns = [.. pending.Turns.SkipLast(1), turn with { Answer = answer }], Updated = DateTimeOffset.UtcNow };
            if (AiThreadContext.Size(completed) >= AiThreadContext.Budget)
            {
                CloseThread(current, completed, "Contexto completo. Continúa en una conversación nueva.");
                return;
            }
            try
            {
                SaveThread(current, completed);
                current.Messages.Remove(thread.Id);
            }
            catch (Exception) { KeepUnsaved(current, completed, "La respuesta se recibió, pero todavía no se ha podido guardar."); }
        }
        catch (AiContextException) { CloseThread(current, pending, "El modelo alcanzó su límite de contexto. Puedes continuar en una conversación nueva."); }
        catch (OperationCanceledException) { current.Messages[thread.Id] = request.IsCancellationRequested ? "Consulta cancelada." : "OpenRouter tardó demasiado en responder."; }
        catch (HttpRequestException) { current.Messages[thread.Id] = aiSettings.UsesServer ? "No se pudo conectar con el servidor de IA. Comprueba que Tailscale está activado." : "No se pudo conectar con OpenRouter. Revisa tu conexión."; }
        catch (InvalidOperationException ex) { current.Messages[thread.Id] = ex.Message; }
        catch (Exception) { current.Messages[thread.Id] = "No se pudo completar la consulta."; }
        finally
        {
            if (!answered) current.Drafts[thread.Id] = prompt;
            aiRequest = null;
            requesting = null;
            requestingThread = null;
            _ = SyncChats(current);
            updateAiPanel?.Invoke(ReferenceEquals(current, chat));
        }
    }

    private static void CloseThread(AiConversation conversation, AiThread thread, string note)
    {
        var closed = thread with { Summary = AiThreadContext.Summarize(thread), Updated = DateTimeOffset.UtcNow };
        try
        {
            SaveThread(conversation, closed);
            conversation.Messages[thread.Id] = note;
        }
        catch (Exception) { KeepUnsaved(conversation, closed, "La conversación se cerró, pero el resumen todavía no se ha podido guardar."); }
    }

    private static void KeepUnsaved(AiConversation conversation, AiThread thread, string note)
    {
        conversation.Threads = conversation.Threads.Select(item => item.Id == thread.Id ? thread : item).ToList();
        conversation.Messages[thread.Id] = note;
    }
}
