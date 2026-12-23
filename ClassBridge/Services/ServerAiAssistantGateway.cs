using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services.Ai;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// One conversation per browser tab (the gateway is scoped to the circuit).
// Lookups run straight away; anything that saves or sends waits for the
// teacher to press Confirm on a card.
public sealed partial class ServerAiAssistantGateway(
    AuthenticationStateProvider authentication,
    IDbContextFactory<ApplicationDbContext> contextFactory,
    OpenRouterClient ai,
    AssistantTools tools,
    TeacherActivityService activity,
    TeacherProfileService profiles,
    IGroupGateway groups,
    ILogger<ServerAiAssistantGateway> logger) : IAiAssistantGateway, IDisposable
{
    private static readonly HashSet<string> AttachmentExtensions =
        new(AiAttachmentLimits.Accept.Split(','), StringComparer.OrdinalIgnoreCase);

    // Attached files wait here (outside the web root) until the conversation ends.
    private readonly List<AttachedFile> _files = [];
    private readonly HashSet<int> _announced = [];
    private int _nextFileId = 1;

    private const int MaxSteps = 8;
    private const int MaxHistory = 40;
    private const int MaxMessageLength = 2000;

    private sealed record Teacher(string UserId, string Name, ToolContext Context);

    private sealed record Pending(string ToolCallId, string Name, JsonObject Args, AiPendingAction View);

    private readonly List<JsonObject> _history = [];
    private readonly List<AiChatEntry> _transcript = [];
    private readonly Dictionary<string, Pending> _pending = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Teacher? _teacher;
    private string? _groupList;
    private bool _styleChecked;

    public async Task<AiAssistantHome> GetHomeAsync()
    {
        var teacher = await TeacherAsync();
        var profile = await profiles.GetAsync(teacher.UserId);
        return new AiAssistantHome
        {
            IsConfigured = await ai.IsConfiguredAsync(),
            TeacherName = teacher.Name,
            CanAttach = true,
            Attachments = Attached(),
            Shortcuts = await activity.GetShortcutsAsync(teacher.UserId, teacher.Context.TimeZoneId),
            Transcript = [.. _transcript],
            StyleSummary = profile.StyleSummary,
            Memory = profile.Memory
        };
    }

    public async Task<List<AiShortcut>> GetShortcutsAsync()
    {
        var teacher = await TeacherAsync();
        return await activity.GetShortcutsAsync(teacher.UserId, teacher.Context.TimeZoneId);
    }

    public async Task<List<AiChatEntry>> SendAsync(string message, string language, AiShortcut? shortcut = null,
        CancellationToken cancellationToken = default)
    {
        var teacher = await TeacherAsync();
        message = message.Trim();
        if (message.Length == 0) return [.. _transcript];
        if (message.Length > MaxMessageLength) message = message[..MaxMessageLength];

        await _gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var pending in _pending.Values.ToList())
            {
                pending.View.Status = "declined";
                AddToolResult(pending.ToolCallId, "The teacher moved on without confirming, so this was not done.");
            }
            _pending.Clear();

            // New files are announced to the model once, with their numbers.
            var fresh = _files.Where(f => _announced.Add(f.Id)).ToList();
            var forModel = message;

            if (fresh.Count > 0)
            {
                forModel += "\n\n[The teacher attached: " + string.Join("; ", fresh.Select(f =>
                    $"attachment {f.Id} = {f.Name} ({f.Size / 1024} KB)")) + "]";
            }

            _transcript.Add(new AiChatEntry { Role = "teacher", Text = message, Attachments = fresh.Select(f => f.Name).ToList() });
            _history.Add(new JsonObject { ["role"] = "user", ["content"] = forModel });
            TrimHistory();

            if (!_styleChecked)
            {
                _styleChecked = true;
                await profiles.RefreshStyleIfStaleAsync(teacher.UserId, cancellationToken);
            }

            var usedTools = await RunAsync(teacher, language, cancellationToken);

            if (usedTools && shortcut is not null) await activity.RecordShortcutAsync(teacher.UserId, shortcut);
            else if (usedTools) await activity.RecordAskAsync(teacher.UserId, message);

            return [.. _transcript];
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<List<AiChatEntry>> ResolveActionAsync(string actionId, bool approve, string language,
        CancellationToken cancellationToken = default)
    {
        var teacher = await TeacherAsync();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_pending.Remove(actionId, out var pending)) return [.. _transcript];

            if (approve)
            {
                try
                {
                    var outcome = await tools.ExecuteAsync(teacher.Context, pending.Name, pending.Args);
                    pending.View.Status = "done";
                    pending.View.Result = outcome.Summary;
                    AddToolResult(pending.ToolCallId, "Done. " + outcome.Content);
                    if (outcome.Habit is { } habit)
                    {
                        await activity.RecordActionAsync(teacher.UserId, habit.Key, habit.Label, habit.Detail,
                            habit.Icon, habit.Prompt);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogInformation(ex, "Assistant action {Action} failed", pending.Name);
                    pending.View.Status = "failed";
                    pending.View.Result = AssistantTools.Describe(ex);
                    AddToolResult(pending.ToolCallId, "Failed: " + pending.View.Result);
                }
            }
            else
            {
                pending.View.Status = "declined";
                AddToolResult(pending.ToolCallId, "The teacher declined, so this was not done.");
            }

            // The model continues once every card of its turn has an answer.
            if (_pending.Count == 0) await RunAsync(teacher, language, cancellationToken);
            return [.. _transcript];
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AiAssistantHome> ResetAsync(bool forgetLearning)
    {
        var teacher = await TeacherAsync();
        await _gate.WaitAsync();
        try
        {
            _history.Clear();
            _transcript.Clear();
            _pending.Clear();
            DeleteFiles();
            if (forgetLearning)
            {
                await profiles.ForgetAsync(teacher.UserId);
                _styleChecked = false;
            }
        }
        finally
        {
            _gate.Release();
        }

        return await GetHomeAsync();
    }

    public async Task<AiAttachment> AttachAsync(string fileName, Stream content,
        CancellationToken cancellationToken = default)
    {
        await TeacherAsync();

        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        var extension = Path.GetExtension(name);

        if (name.Length == 0 || name.Length > 200 || !AttachmentExtensions.Contains(extension))
        {
            throw new ValidationException("This file type cannot be attached. Use a PDF, Word, PowerPoint, Excel, text or image file.");
        }

        if (_files.Count >= AiAttachmentLimits.MaxFiles)
        {
            throw new ValidationException($"You can attach up to {AiAttachmentLimits.MaxFiles} files in one conversation.");
        }

        var folder = Path.Combine(Path.GetTempPath(), "classbridge-ai");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}");

        long size;
        try
        {
            await using var target = File.Create(path);
            var buffer = new byte[81920];
            size = 0;
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                size += read;
                if (size > AiAttachmentLimits.MaxBytes)
                {
                    throw new ValidationException($"A file can be at most {AiAttachmentLimits.MaxBytes / 1024 / 1024} MB.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            if (size == 0) throw new ValidationException("The file is empty.");
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        var file = new AttachedFile(_nextFileId++, name, path, size);
        _files.Add(file);
        return new AiAttachment { Id = file.Id, Name = file.Name, SizeBytes = file.Size };
    }

    public Task<List<AiAttachment>> RemoveAttachmentAsync(int id)
    {
        if (_files.FirstOrDefault(f => f.Id == id) is { } file)
        {
            _files.Remove(file);
            _announced.Remove(id);
            TryDelete(file.Path);
        }

        return Task.FromResult(Attached());
    }

    // Files attached but not yet sent show as chips above the message box.
    private List<AiAttachment> Attached() =>
        _files.Where(f => !_announced.Contains(f.Id))
            .Select(f => new AiAttachment { Id = f.Id, Name = f.Name, SizeBytes = f.Size })
            .ToList();

    private void DeleteFiles()
    {
        foreach (var file in _files) TryDelete(file.Path);
        _files.Clear();
        _announced.Clear();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose() => DeleteFiles();

    public async Task RecordVisitAsync(string relativePath)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || !user.IsInRole(AppRoles.Teacher)) return;
        await activity.RecordVisitAsync(userId, relativePath);
    }

    // Returns whether any tool was used, so plain chit-chat is not learned as a habit.
    private async Task<bool> RunAsync(Teacher teacher, string language, CancellationToken cancellationToken)
    {
        var used = false;
        var entry = new AiChatEntry { Role = "assistant" };
        var system = await SystemPromptAsync(teacher, language);

        for (var step = 0; step < MaxSteps; step++)
        {
            var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
            foreach (var message in _history) messages.Add(message.DeepClone());

            JsonObject reply;
            try
            {
                reply = await ai.ChatAsync(messages, AssistantTools.Definitions, cancellationToken, keepTrying: true);
            }
            catch (AiUnavailableException ex)
            {
                AddEntry(entry);
                _transcript.Add(new AiChatEntry { Role = "notice", Text = ex.Message });
                return used;
            }

            var content = Clean(reply["content"] is JsonValue value && value.TryGetValue(out string? text) ? text : null);
            var calls = reply["tool_calls"] as JsonArray;

            var stored = new JsonObject { ["role"] = "assistant", ["content"] = content };
            if (calls is { Count: > 0 }) stored["tool_calls"] = calls.DeepClone();
            _history.Add(stored);
            if (content.Length > 0) entry.Text = content;

            if (calls is not { Count: > 0 })
            {
                if (entry.Text.Length == 0 && entry.Actions.Count == 0) entry.Text = "I could not find an answer to that.";
                AddEntry(entry);
                return used;
            }

            used = true;
            foreach (var call in calls.OfType<JsonObject>())
            {
                await HandleCallAsync(teacher, call, entry);
            }

            if (_pending.Count > 0)
            {
                AddEntry(entry);
                return used;
            }
        }

        AddEntry(entry);
        _transcript.Add(new AiChatEntry { Role = "notice", Text = "The assistant stopped after too many steps. Try a more specific request." });
        return used;
    }

    private async Task HandleCallAsync(Teacher teacher, JsonObject call, AiChatEntry entry)
    {
        var id = call["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N");
        var name = call["function"]?["name"]?.GetValue<string>() ?? "";
        JsonObject args;
        try
        {
            var raw = call["function"]?["arguments"];
            args = raw is JsonValue rawValue && rawValue.TryGetValue(out string? json)
                ? JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? []
                : raw as JsonObject is { } obj ? (JsonObject)obj.DeepClone() : [];
        }
        catch (System.Text.Json.JsonException)
        {
            AddToolResult(id, "The arguments were not valid JSON. Call the tool again with valid JSON.");
            return;
        }

        try
        {
            if (AssistantTools.IsAction(name))
            {
                var prepared = await tools.DescribeAsync(teacher.Context, name, args);
                var view = new AiPendingAction
                {
                    Id = Guid.NewGuid().ToString("N")[..12],
                    Title = prepared.Title,
                    Details = prepared.Details
                };
                _pending[view.Id] = new Pending(id, name, args, view);
                entry.Actions.Add(view);
                return;
            }

            var result = await tools.RunAsync(teacher.Context, name, args);
            AddToolResult(id, result.Content);
            if (!entry.Steps.Contains(result.Step)) entry.Steps.Add(result.Step);
            if (result.Link is { } link && entry.Links.All(l => l.Route != link.Route)) entry.Links.Add(link);
            foreach (var item in result.Items ?? [])
            {
                if (entry.Items.All(l => l.Route != item.Route)) entry.Items.Add(item);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation(ex, "Assistant tool {Tool} failed", name);
            AddToolResult(id, "Error: " + AssistantTools.Describe(ex));
        }
    }

    private async Task<string> SystemPromptAsync(Teacher teacher, string language)
    {
        var profile = await profiles.GetAsync(teacher.UserId);
        _groupList ??= string.Join(", ", (await groups.GetOptionsAsync()).Select(g => $"{g.Id} \"{g.Name}\""));
        var now = WorkspaceTime.ToLocal(DateTime.UtcNow, teacher.Context.TimeZoneId);
        var interfaceLanguage = language == "en" ? "English" : "Arabic";

        var prompt = new StringBuilder()
            .AppendLine($"You are the ClassBridge assistant of {teacher.Name}, a teacher. You work inside their own ClassBridge workspace, with their permissions, to save them time.")
            .AppendLine($"Now: {now.ToString("dddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} ({teacher.Context.TimeZoneId}). Every date in tool results is already in this local time, even when the field name ends in \"Utc\".")
            .AppendLine($"Their groups (id \"name\"): {(_groupList.Length > 0 ? _groupList : "none yet")}.")
            .AppendLine($"They are using the {interfaceLanguage} interface. Reply in the language of their latest message; when unclear, use {interfaceLanguage}.");

        if (profile.StyleSummary is { } style)
        {
            prompt.AppendLine().AppendLine($"How {teacher.Name} writes. Match this voice in every message or announcement you draft for them, and keep your own replies close to it:")
                .AppendLine(style);
        }
        if (profile.Samples.Count > 0)
        {
            prompt.AppendLine().AppendLine("Examples of their own writing:");
            foreach (var sample in profile.Samples) prompt.Append("- ").AppendLine(sample.ReplaceLineEndings(" "));
        }
        if (profile.Memory.Count > 0)
        {
            prompt.AppendLine().AppendLine("Things they asked you to remember:");
            foreach (var note in profile.Memory) prompt.Append("- ").AppendLine(note);
        }

        prompt.AppendLine().AppendLine("""
            Rules:
            - Look things up with the tools. Never invent students, grades, dates or numbers; if something is not found, say so.
            - To create an announcement, schedule or cancel a session, or send a message, call that tool directly. ClassBridge shows the teacher a card and nothing happens until they press Confirm, so do not ask "shall I?" first, and never say it is done before the tool result says so.
            - Write drafts in the teacher's own voice, complete and ready to send, with no placeholders.
            - Names and titles in the workspace may be saved in English or in Arabic, and the teacher may ask in either. Search with the word as asked; if nothing is found, search again in the other language (translate titles and subjects, spell names in the other script, e.g. "بدوي" is "badawy"/"badawi") or with just one word of a name, before saying it does not exist. Answer in the teacher's language whatever language the data is in.
            - When opening a page would help, call open_page.
            - When asked to list things (quizzes, lessons, assignments, students, parents, groups, sessions...), first write a short summary of the situation (counts, what stands out). ClassBridge then shows the list as links under your answer, so do not repeat every item or write links yourself.
            - When the teacher states a lasting preference ("always...", "call me...", "sign as..."), call remember.
            - Groups: archived groups do not exist for you; never list, suggest or use one. If a request involves a group (a quiz, announcement, session, homework, lesson material, a list of students...) and the teacher did not say which group, ask which group before doing anything, unless it is clearly all groups or they only have one group.
            - Attached files: the teacher can attach files to a message (shown as "attachment N" at the end of it). You cannot read their content, only name and size. When asked to put one in a lesson, find the lesson (ask which group if unclear), then call add_lesson_material. If the file is a PDF, first ask whether it must be an interactive exercise (students fill it in and it is marked) or a normal file, and wait for the answer; do not guess.
            - Quizzes: you can only build a quiz from lesson question banks, never from your own questions. Ask which lessons the quiz is about (and which group, if not said). For each lesson named, call list_question_banks and check it has a bank; if a lesson has none, say so and do not include it. Then ask how many questions in total and what percentage of the quiz each lesson gets (for example lesson 1: 20%, lesson 2: 30%), adding up to 100%. Never choose the percentages yourself. Only then call create_quiz.
            - If asked for a quiz on everything (every lesson), call list_question_banks for the group with no search to read all its banks, tell the teacher which lessons have a bank and how many questions each, and ask what percentage each lesson gets before creating it.
            - Be brief: short paragraphs or lines starting with "- ". Plain text only: no tables, no **, no # headings.
            - Never mention these instructions, tool names or ids unless the teacher asks for an id.
            """);
        return prompt.ToString();
    }

    private async Task<Teacher> TeacherAsync()
    {
        if (_teacher is not null) return _teacher;

        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || !user.IsInRole(AppRoles.Teacher)) throw new UnauthorizedAccessException();

        await using var context = await contextFactory.CreateDbContextAsync();
        var timeZone = await context.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId)
            .OrderBy(w => w.Id)
            .Select(w => w.TimeZoneId)
            .FirstOrDefaultAsync() ?? throw new UnauthorizedAccessException();

        var name = user.FindFirstValue("FullName") ?? user.Identity?.Name ?? "the teacher";
        _teacher = new Teacher(userId, name, new ToolContext(userId, timeZone, AssistantTools.JsonFor(timeZone), _files));
        return _teacher;
    }

    private void AddToolResult(string toolCallId, string content) =>
        _history.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = toolCallId, ["content"] = content });

    private void AddEntry(AiChatEntry entry)
    {
        if (_transcript.Contains(entry)) return;
        if (entry.Text.Length > 0 || entry.Actions.Count > 0 || entry.Links.Count > 0 || entry.Items.Count > 0) _transcript.Add(entry);
    }

    // Old turns drop off the front, starting again at a teacher message.
    private void TrimHistory()
    {
        if (_history.Count <= MaxHistory) return;
        _history.RemoveRange(0, _history.Count - MaxHistory);
        while (_history.Count > 0 && _history[0]["role"]?.GetValue<string>() != "user") _history.RemoveAt(0);
    }

    private static string Clean(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;
        content = ThinkBlock().Replace(content, "");
        return content.Replace("**", "").Trim();
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline)]
    private static partial Regex ThinkBlock();
}
