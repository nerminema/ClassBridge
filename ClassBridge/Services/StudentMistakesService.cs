using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

// The student's own lost points in published quizzes and marked exercises, plus
// an AI "focus" note. The note is built from question wording and lesson names
// only: no name, id or e-mail of the student leaves the server.
public sealed partial class StudentMistakesService(
    AuthenticationStateProvider authentication,
    IDbContextFactory<ApplicationDbContext> contextFactory,
    OpenRouterClient ai,
    ILogger<StudentMistakesService> logger) : IStudentMistakesGateway
{
    private const int MaxMistakes = 300;

    private static readonly ConcurrentDictionary<string, (string Note, string Motivation)> Cache = new();

    public async Task<StudentMistakesResponse> GetMistakesAsync()
    {
        var userId = await UserIdAsync();
        return new StudentMistakesResponse { Mistakes = await LoadAsync(userId) };
    }

    public async Task<StudentMistakesResponse> GetNoteAsync()
    {
        var userId = await UserIdAsync();
        var mistakes = await LoadAsync(userId);
        var result = new StudentMistakesResponse { Mistakes = mistakes };
        if (mistakes.Count == 0) return result;

        var lessons = mistakes
            .GroupBy(m => string.IsNullOrWhiteSpace(m.LessonTitle) ? m.Source : m.LessonTitle)
            .OrderByDescending(g => g.Count()).Take(6)
            .Select(g => (Lesson: g.Key, Questions: g.Select(m => Shorten(m.Question)).Distinct().Take(5).ToList()))
            .ToList();

        var prompt = new StringBuilder();
        foreach (var (lesson, questions) in lessons)
        {
            prompt.AppendLine($"Lesson: {lesson}");
            foreach (var question in questions) prompt.AppendLine($"- {question}");
        }

        var key = $"{userId}|{Hash(prompt.ToString())}";
        if (Cache.TryGetValue(key, out var cached))
        {
            result.Note = cached.Note;
            result.Motivation = cached.Motivation;
            return result;
        }

        (string Note, string Motivation)? generated = null;
        try
        {
            if (await ai.IsConfiguredAsync()) generated = await AskAsync(prompt.ToString());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The focus note could not be written by the AI.");
        }

        generated ??= (Fallback(lessons), "Every mistake is a clue. Keep going, you are closer than you think!");
        if (Cache.Count > 2000) Cache.Clear();
        Cache[key] = generated.Value;
        result.Note = generated.Value.Note;
        result.Motivation = generated.Value.Motivation;
        return result;
    }

    private async Task<(string Note, string Motivation)?> AskAsync(string topics)
    {
        var messages = new JsonArray
        {
            new JsonObject
            {
                ["role"] = "system",
                ["content"] = """
                    You write a very short study note for a school student, from the questions they lost points on.
                    Rules: name only the TOPICS and skills to review, per lesson. NEVER give an answer, a solution, a correct value or a hint to any question.
                    Keep each lesson to one line of at most 18 words, starting with the lesson name. At most 6 lines.
                    Reply in the language the questions are written in. Plain text, no markdown.
                    Also write one short, warm, motivating sentence (max 14 words), positive and never about the student's mistakes being bad.
                    Return ONLY JSON: {"note":["Lesson: what to review", ...],"motivation":"..."}
                    """
            },
            new JsonObject { ["role"] = "user", ["content"] = topics }
        };

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var reply = await ai.ChatAsync(messages, null, cancel.Token);
        var text = ThinkBlock().Replace(reply["content"]?.GetValue<string>() ?? "", "");
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        using var json = JsonDocument.Parse(text[start..(end + 1)]);
        var lines = json.RootElement.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.Array
            ? note.EnumerateArray().Select(x => x.GetString()?.Replace("**", "").Trim()).Where(x => !string.IsNullOrEmpty(x)).Take(6).ToList()
            : [];
        var motivation = json.RootElement.TryGetProperty("motivation", out var m) ? m.GetString()?.Trim() : null;
        if (lines.Count == 0) return null;

        return (string.Join('\n', lines), string.IsNullOrWhiteSpace(motivation) || motivation.Length > 160
            ? "Every mistake is a clue. Keep going, you are closer than you think!" : motivation);
    }

    private static string Fallback(List<(string Lesson, List<string> Questions)> lessons) =>
        string.Join('\n', lessons.Select(l => $"{l.Lesson}: review {l.Questions.Count} point{(l.Questions.Count == 1 ? "" : "s")}"));

    private async Task<List<StudentMistake>> LoadAsync(string userId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();

        var studentIds = await db.Students.AsNoTracking()
            .Where(s => s.UserId == userId).Select(s => s.Id).ToListAsync();
        if (studentIds.Count == 0) return [];

        var quiz = await (
            from a in db.QuizAttemptAnswers.AsNoTracking()
            where studentIds.Contains(a.Attempt.StudentId)
                && a.Attempt.PublishedAtUtc != null
                && a.PointsAwarded != null
                && a.PointsAwarded < a.Question.Points
            orderby a.Attempt.PublishedAtUtc descending
            select new
            {
                AttemptId = a.AttemptId,
                Title = a.Attempt.Quiz.Title,
                GroupId = a.Attempt.Quiz.GroupId,
                GroupName = a.Attempt.Quiz.Group == null ? null : a.Attempt.Quiz.Group.Name,
                a.Question.BankItemId,
                a.Question.Text,
                a.Question.Points,
                Awarded = a.PointsAwarded!.Value,
                a.TeacherFeedback,
                Date = a.Attempt.PublishedAtUtc!.Value
            }).Take(MaxMistakes).ToListAsync();

        var ebook = await (
            from a in db.EbookAnswers.AsNoTracking()
            where studentIds.Contains(a.Attempt.StudentId)
                && a.Attempt.Status == EbookAttemptStatus.Graded
                && a.PointsAwarded != null
                && a.PointsAwarded < a.Field.Points
            orderby a.Attempt.SubmittedAtUtc descending
            select new
            {
                a.Attempt.EbookId,
                Title = a.Attempt.Ebook.Material.Title,
                LessonId = a.Attempt.Ebook.Material.LessonId,
                LessonTitle = a.Attempt.Ebook.Material.Lesson.Title,
                GroupId = a.Attempt.Ebook.Material.Lesson.GroupId,
                GroupName = a.Attempt.Ebook.Material.Lesson.Group == null ? null : a.Attempt.Ebook.Material.Lesson.Group.Name,
                Question = a.Field.QuestionText,
                Label = a.Field.Label,
                a.Field.Points,
                Awarded = a.PointsAwarded!.Value,
                a.TeacherFeedback,
                Date = a.Attempt.SubmittedAtUtc ?? a.Attempt.StartedAtUtc
            }).Take(MaxMistakes).ToListAsync();

        // Quiz questions copied from the question bank know their lesson.
        var bankIds = quiz.Where(q => q.BankItemId != null).Select(q => q.BankItemId!.Value).Distinct().ToList();
        var lessonOf = await db.QuestionBankItems.AsNoTracking()
            .Where(i => bankIds.Contains(i.Id))
            .Select(i => new { i.Id, i.LessonId, i.Lesson.Title })
            .ToDictionaryAsync(i => i.Id);

        var list = new List<StudentMistake>();
        list.AddRange(quiz.Select(q => new StudentMistake
        {
            Kind = "Quiz",
            Source = q.Title,
            GroupId = q.GroupId ?? 0,
            GroupName = q.GroupName ?? "",
            LessonId = q.BankItemId is int b && lessonOf.TryGetValue(b, out var lesson) ? lesson.LessonId : null,
            LessonTitle = q.BankItemId is int b2 && lessonOf.TryGetValue(b2, out var lesson2) ? lesson2.Title : "",
            Question = q.Text,
            Points = q.Awarded,
            MaxPoints = q.Points,
            Feedback = q.TeacherFeedback,
            DateUtc = q.Date,
            Url = $"/student/attempts/{q.AttemptId}"
        }));
        list.AddRange(ebook.Select(e => new StudentMistake
        {
            Kind = "Exercise",
            Source = e.Title,
            GroupId = e.GroupId ?? 0,
            GroupName = e.GroupName ?? "",
            LessonId = e.LessonId,
            LessonTitle = e.LessonTitle,
            Question = string.IsNullOrWhiteSpace(e.Question) ? (e.Label ?? "Exercise question") : e.Question,
            Points = e.Awarded,
            MaxPoints = e.Points,
            Feedback = e.TeacherFeedback,
            DateUtc = e.Date,
            Url = $"/student/ebooks/{e.EbookId}"
        }));

        return list.OrderByDescending(m => m.DateUtc).Take(MaxMistakes).ToList();
    }

    private async Task<string> UserIdAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null || !user.IsInRole(AppRoles.Student)) throw new UnauthorizedAccessException();
        return id;
    }

    private static string Shorten(string text)
    {
        text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return text.Length <= 160 ? text : text[..160] + "…";
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
