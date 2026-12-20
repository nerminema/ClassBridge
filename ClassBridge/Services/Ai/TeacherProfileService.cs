using System.Text;
using System.Text.Json.Nodes;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services.Ai;

// What the assistant knows about one teacher: how they write, and what
// they asked it to remember.
public sealed class TeacherProfileService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    OpenRouterClient ai,
    ILogger<TeacherProfileService> logger)
{
    private const int MemoryLimit = 4000;
    private static readonly TimeSpan StyleRefresh = TimeSpan.FromDays(7);

    public sealed record Profile(string? StyleSummary, List<string> Samples, List<string> Memory);

    public async Task<Profile> GetAsync(string userId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        var row = await context.TeacherAiProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId);
        var samples = await SamplesAsync(context, userId, 5, 220);
        return new Profile(row?.StyleSummary, samples, Lines(row?.Memory));
    }

    // Summarises the teacher's writing once a week, from their own words.
    public async Task RefreshStyleIfStaleAsync(string userId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        var row = await context.TeacherAiProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (row?.StyleUpdatedAtUtc > DateTime.UtcNow - StyleRefresh) return;

        var samples = await SamplesAsync(context, userId, 40, 400);
        if (samples.Count < 3) return;

        var prompt = new StringBuilder()
            .AppendLine("Here are messages and announcements a teacher wrote to students and parents.")
            .AppendLine("Describe their writing style in at most 120 words so another writer can imitate it: ")
            .AppendLine("language and dialect (for example Egyptian Arabic, Modern Standard Arabic, English, or a mix), ")
            .AppendLine("formality, how they greet and sign off, typical phrases, emoji and punctuation habits, sentence length.")
            .AppendLine("Do not repeat names or private details from the messages. Reply with the description only.")
            .AppendLine();
        foreach (var sample in samples) prompt.Append("- ").AppendLine(sample.ReplaceLineEndings(" "));

        try
        {
            var reply = await ai.ChatAsync(
                [new JsonObject { ["role"] = "user", ["content"] = prompt.ToString() }], null, cancellationToken);
            var summary = reply["content"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrWhiteSpace(summary)) return;

            row ??= context.TeacherAiProfiles.Add(new TeacherAiProfile { UserId = userId }).Entity;
            row.StyleSummary = summary.Length > 2000 ? summary[..2000] : summary;
            row.StyleUpdatedAtUtc = DateTime.UtcNow;
            row.UpdatedAtUtc = DateTime.UtcNow;
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (AiUnavailableException ex)
        {
            // The style can wait for the next conversation.
            logger.LogInformation("Style refresh skipped: {Reason}", ex.Message);
        }
    }

    public async Task<string> RememberAsync(string userId, string note)
    {
        note = note.ReplaceLineEndings(" ").Trim();
        if (note.Length == 0) return "Nothing to remember.";
        if (note.Length > 300) note = note[..300];

        await using var context = await contextFactory.CreateDbContextAsync();
        var row = await context.TeacherAiProfiles.SingleOrDefaultAsync(p => p.UserId == userId)
                  ?? context.TeacherAiProfiles.Add(new TeacherAiProfile { UserId = userId }).Entity;

        var lines = Lines(row.Memory);
        lines.RemoveAll(line => line.Equals(note, StringComparison.OrdinalIgnoreCase));
        lines.Add(note);
        // The oldest notes go first when the memory is full.
        while (string.Join('\n', lines).Length > MemoryLimit) lines.RemoveAt(0);

        row.Memory = string.Join('\n', lines);
        row.UpdatedAtUtc = DateTime.UtcNow;
        await context.SaveChangesAsync();
        return "Saved.";
    }

    public async Task ForgetAsync(string userId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        await context.TeacherAiProfiles.Where(p => p.UserId == userId).ExecuteDeleteAsync();
        await context.TeacherActivities.Where(a => a.UserId == userId).ExecuteDeleteAsync();
    }

    private static async Task<List<string>> SamplesAsync(ApplicationDbContext context, string userId, int count, int maxLength)
    {
        var messages = await context.ConversationMessages
            .Where(m => m.SenderUserId == userId && m.Body.Length >= 15)
            .OrderByDescending(m => m.SentAtUtc)
            .Select(m => m.Body)
            .Take(count)
            .ToListAsync();
        var announcements = await context.Announcements
            .Where(a => a.CreatedByUserId == userId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => a.Body)
            .Take(Math.Max(2, count / 4))
            .ToListAsync();

        return messages.Concat(announcements)
            .Select(text => text.Length > maxLength ? text[..maxLength] + "…" : text)
            .Take(count)
            .ToList();
    }

    private static List<string> Lines(string? memory) =>
        string.IsNullOrWhiteSpace(memory)
            ? []
            : memory.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
