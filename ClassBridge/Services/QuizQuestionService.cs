using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuizQuestionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizQuestionService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuizQuestionsResponse?> GetQuestionsAsync(
        ClaimsPrincipal user,
        int quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        return await BuildResponseAsync(context, workspaceId, quizId);
    }

    public async Task<QuestionDetails?> GetQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            questionId);
    }

    public async Task<QuestionDetails?> CreateQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        Validate(request);

        var quizExists = await context.Quizzes.AnyAsync(quiz =>
            quiz.Id == quizId &&
            quiz.WorkspaceId == workspaceId &&
            !quiz.IsArchived);

        if (!quizExists)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        var lastOrder = await context.QuizQuestions
            .Where(question => question.QuizId == quizId)
            .Select(question => (int?)question.SortOrder)
            .MaxAsync() ?? 0;

        var newQuestion = new QuizQuestion
        {
            WorkspaceId = workspaceId,
            QuizId = quizId,
            SortOrder = lastOrder + 1,
            CreatedAtUtc = DateTime.UtcNow
        };

        Apply(newQuestion, request);

        foreach (var option in BuildOptions(request))
        {
            newQuestion.Options.Add(option);
        }

        context.QuizQuestions.Add(newQuestion);
        await context.SaveChangesAsync();

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            newQuestion.Id);
    }

    public async Task<QuestionDetails?> UpdateQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        Validate(request);

        var existing = await context.QuizQuestions
            .Include(question => question.Options)
            .FirstOrDefaultAsync(question =>
                question.Id == questionId &&
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId);

        if (existing is null)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        Apply(existing, request);
        existing.UpdatedAtUtc = DateTime.UtcNow;

        // The options are replaced as a whole.
        context.QuizQuestionOptions.RemoveRange(existing.Options.ToList());

        foreach (var option in BuildOptions(request))
        {
            option.QuestionId = existing.Id;
            context.QuizQuestionOptions.Add(option);
        }

        await context.SaveChangesAsync();

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            questionId);
    }

    public async Task<bool> DeleteQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        var existing = await context.QuizQuestions
            .Include(question => question.Options)
            .FirstOrDefaultAsync(question =>
                question.Id == questionId &&
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId);

        if (existing is null)
        {
            return false;
        }

        await EnsureUnlockedAsync(context, quizId);

        context.QuizQuestionOptions.RemoveRange(existing.Options.ToList());
        context.QuizQuestions.Remove(existing);

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<QuizQuestionsResponse?> MoveQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId,
        bool up)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, quizId);

        var questions = await context.QuizQuestions
            .Where(question =>
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();

        var index = questions.FindIndex(question => question.Id == questionId);

        if (index < 0)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        var target = up ? index - 1 : index + 1;

        if (target >= 0 && target < questions.Count)
        {
            (questions[index], questions[target]) =
                (questions[target], questions[index]);
        }

        for (var position = 0; position < questions.Count; position++)
        {
            questions[position].SortOrder = position + 1;
        }

        await context.SaveChangesAsync();

        return await BuildResponseAsync(context, workspaceId, quizId);
    }

    // The lessons that have bank questions left for this quiz, or for a
    // quiz that does not exist yet.
    public async Task<List<BankLessonOption>> GetBankLessonsAsync(
        ClaimsPrincipal user,
        int? quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ForQuizAsync(context, user, quizId);

        return await AvailableItems(context, scope, quizId)
            .GroupBy(item => new
            {
                item.LessonId,
                item.Lesson.Title,
                item.Lesson.GroupId,
                GroupName = item.Lesson.Group!.Name
            })
            .Select(group => new BankLessonOption
            {
                LessonId = group.Key.LessonId,
                Title = group.Key.Title,
                GroupId = group.Key.GroupId,
                GroupName = group.Key.GroupName,
                Available = group.Count()
            })
            .OrderBy(lesson => lesson.Title)
            .ThenBy(lesson => lesson.LessonId)
            .ToListAsync();
    }

    // Picks questions of a lesson's bank at random and copies them, with
    // their answers, to the end of the quiz.
    public async Task<QuizQuestionsResponse?> AddFromBankAsync(
        ClaimsPrincipal user,
        int quizId,
        AddBankQuestionsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ForQuizAsync(context, user, quizId);
        var workspaceId = scope.WorkspaceId;

        var quizExists = await context.Quizzes.AnyAsync(quiz =>
            quiz.Id == quizId &&
            quiz.WorkspaceId == workspaceId &&
            !quiz.IsArchived);

        if (!quizExists)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        var available = await AvailableItems(context, scope, quizId)
            .Where(item => item.LessonId == request.LessonId)
            .Select(item => item.Id)
            .ToArrayAsync();

        if (available.Length == 0)
        {
            throw new ValidationException(
                "This lesson has no bank questions left for this quiz.");
        }

        if (available.Length < request.Count)
        {
            throw new ValidationException(
                $"This lesson has only {available.Length} bank question(s) " +
                "that are not in the quiz yet.");
        }

        Random.Shared.Shuffle(available);

        var chosen = available.Take(request.Count).ToList();

        var items = await context.QuestionBankItems
            .AsNoTracking()
            .Include(item => item.Options)
            .Where(item => chosen.Contains(item.Id))
            .ToListAsync();

        var order = await context.QuizQuestions
            .Where(question => question.QuizId == quizId)
            .MaxAsync(question => (int?)question.SortOrder) ?? 0;

        foreach (var item in items.OrderBy(item => chosen.IndexOf(item.Id)))
        {
            context.QuizQuestions.Add(
                CopyOf(item, workspaceId, quizId, ++order));
        }

        await context.SaveChangesAsync();

        return await BuildResponseAsync(context, workspaceId, quizId);
    }

    // The questions students got wrong most often, worst first. The same
    // bank question used in several quizzes is counted as one question.
    public async Task<List<MissedQuestion>> GetMostMissedAsync(
        ClaimsPrincipal user,
        int take,
        List<int>? groupIds = null)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;

        var finished = context.QuizAttempts.Where(attempt =>
            attempt.WorkspaceId == workspaceId &&
            !attempt.Quiz.IsArchived &&
            (attempt.Status == AttemptStatus.Graded ||
             attempt.Status == AttemptStatus.AwaitingMarking));

        // An assistant sees only their own groups.
        if (!scope.IsOwner)
        {
            groupIds = groupIds is { Count: > 0 }
                ? groupIds.Intersect(scope.GroupIds).ToList()
                : scope.GroupIds;

            if (groupIds.Count == 0)
            {
                return [];
            }
        }

        // No groups chosen means the whole workspace.
        if (groupIds is { Count: > 0 })
        {
            finished = finished.Where(attempt =>
                attempt.Quiz.GroupId != null && groupIds.Contains(attempt.Quiz.GroupId.Value));
        }

        var attempts = await finished
            .GroupBy(attempt => attempt.QuizId)
            .Select(group => new { QuizId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.QuizId, entry => entry.Count);

        if (attempts.Count == 0)
        {
            return [];
        }

        var takers = (await finished
                .Select(attempt => new { attempt.QuizId, attempt.StudentId })
                .Distinct()
                .ToListAsync())
            .ToLookup(entry => entry.QuizId, entry => entry.StudentId);

        // Wrong means less than half of the points.
        var answers = await finished
            .SelectMany(attempt => attempt.Answers)
            .GroupBy(answer => answer.QuestionId)
            .Select(group => new
            {
                QuestionId = group.Key,
                Right = group.Sum(answer =>
                    answer.PointsAwarded != null &&
                    answer.PointsAwarded * 2 >= answer.Question.Points ? 1 : 0),
                Waiting = group.Sum(answer =>
                    answer.PointsAwarded == null ? 1 : 0)
            })
            .ToDictionaryAsync(entry => entry.QuestionId);

        var quizIds = attempts.Keys.ToList();

        var questions = await (
            from question in context.QuizQuestions
            where question.WorkspaceId == workspaceId &&
                  quizIds.Contains(question.QuizId)
            join item in context.QuestionBankItems
                on question.BankItemId equals (int?)item.Id into items
            from item in items.DefaultIfEmpty()
            select new
            {
                question.Id,
                question.QuizId,
                QuizTitle = question.Quiz.Title,
                question.Text,
                question.BankItemId,
                LessonId = item == null ? (int?)null : item.LessonId,
                LessonTitle = item == null ? null : item.Lesson.Title,
                Number = item == null ? (int?)null : item.Number
            }).ToListAsync();

        return questions
            .GroupBy(question => question.BankItemId is { } bankId
                ? (Bank: true, Id: bankId)
                : (Bank: false, question.Id))
            .Select(group =>
            {
                var newest = group.MaxBy(question => question.Id)!;
                var wrong = 0;
                var marked = 0;

                foreach (var question in group)
                {
                    answers.TryGetValue(question.Id, out var counts);

                    // An answer waiting for its mark is neither right nor
                    // wrong. A question left empty is wrong.
                    var judged = attempts[question.QuizId] - (counts?.Waiting ?? 0);

                    marked += judged;
                    wrong += judged - (counts?.Right ?? 0);
                }

                return new MissedQuestion
                {
                    Text = newest.Text,
                    LessonId = newest.LessonId,
                    LessonTitle = newest.LessonTitle,
                    BankNumber = newest.Number,
                    QuizId = newest.QuizId,
                    QuizTitle = newest.QuizTitle,
                    QuizCount = group
                        .Select(question => question.QuizId)
                        .Distinct()
                        .Count(),
                    WrongCount = wrong,
                    AnswerCount = marked,
                    StudentCount = group.SelectMany(question => takers[question.QuizId]).Distinct().Count()
                };
            })
            .Where(question => question.WrongCount > 0)
            .OrderByDescending(question => question.WrongCount)
            .ThenByDescending(question =>
                (double)question.WrongCount / question.AnswerCount)
            .ThenBy(question => question.Text)
            .Take(Math.Clamp(take, 1, 20))
            .ToList();
    }

    // An assistant draws only on the banks of their groups' lessons.
    private static IQueryable<QuestionBankItem> AvailableItems(
        ApplicationDbContext context,
        StaffScope scope,
        int? quizId)
    {
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        return context.QuestionBankItems
            .Where(item =>
                item.WorkspaceId == workspaceId &&
                !item.IsArchived &&
                !item.Lesson.IsArchived &&
                (all || groups.Contains(item.Lesson.GroupId ?? 0)) &&
                (quizId == null || !context.QuizQuestions.Any(question =>
                    question.QuizId == quizId &&
                    question.WorkspaceId == workspaceId &&
                    question.BankItemId == item.Id)));
    }

    private static QuizQuestion CopyOf(
        QuestionBankItem item,
        int workspaceId,
        int quizId,
        int order)
    {
        return new QuizQuestion
        {
            WorkspaceId = workspaceId,
            QuizId = quizId,
            BankItemId = item.Id,
            SortOrder = order,
            Type = item.Type,
            Text = item.Text,
            Points = item.DefaultPoints,
            CreatedAtUtc = DateTime.UtcNow,

            // The model answer also becomes an "include:" line, so answers
            // close to it are marked without waiting for the teacher.
            ModelAnswer = item.Type == QuestionType.Written
                ? AnswerMatcher.WithInclude(item.ModelAnswer, 4000)
                : null,
            Options = item.Options
                .OrderBy(option => option.SortOrder)
                .ThenBy(option => option.Id)
                .Select((option, index) => new QuizQuestionOption
                {
                    Text = item.Type == QuestionType.FillBlank
                        ? AnswerMatcher.AsInclude(option.Text, 1000)
                        : option.Text,
                    MatchText = option.MatchText,
                    IsCorrect = option.IsCorrect,
                    SortOrder = index + 1
                })
                .ToList()
        };
    }

    // Once a student has attempted the quiz, its questions are locked,
    // so the marks of the students never change after they are calculated.
    private static async Task EnsureUnlockedAsync(
        ApplicationDbContext context,
        int quizId)
    {
        var hasAttempts = await context.QuizAttempts
            .AnyAsync(attempt => attempt.QuizId == quizId);

        if (hasAttempts)
        {
            throw new ValidationException(
                "This quiz already has student attempts, " +
                "so its questions can no longer be changed.");
        }
    }

    private static async Task<QuizQuestionsResponse?> BuildResponseAsync(
        ApplicationDbContext context,
        int workspaceId,
        int quizId)
    {
        var quiz = await context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == quizId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (quiz is null)
        {
            return null;
        }

        var questions = await context.QuizQuestions
            .AsNoTracking()
            .Include(question => question.Options)
            .Where(question =>
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();

        return new QuizQuestionsResponse
        {
            QuizId = quiz.Id,
            QuizTitle = quiz.Title,
            TotalPoints = questions.Sum(question => question.Points),
            Questions = questions.Select(ToDetails).ToList()
        };
    }

    private static async Task<QuestionDetails?> FindDetailsAsync(
        ApplicationDbContext context,
        int workspaceId,
        int quizId,
        int questionId)
    {
        var question = await context.QuizQuestions
            .AsNoTracking()
            .Include(item => item.Options)
            .FirstOrDefaultAsync(item =>
                item.Id == questionId &&
                item.QuizId == quizId &&
                item.WorkspaceId == workspaceId);

        return question is null ? null : ToDetails(question);
    }

    private static void Validate(SaveQuestionRequest request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }

    private static void Apply(
        QuizQuestion question,
        SaveQuestionRequest request)
    {
        question.Type = request.Type;
        question.Text = request.Text.Trim();
        question.Points = request.Points;

        // The model answer is for written questions only.
        question.ModelAnswer =
            request.Type == QuestionType.Written &&
            !string.IsNullOrWhiteSpace(request.ModelAnswer)
                ? request.ModelAnswer.Trim()
                : null;
    }

    private static List<QuizQuestionOption> BuildOptions(
        SaveQuestionRequest request)
    {
        var source = request.Options ?? new List<QuestionOptionDto>();

        if (request.Type == QuestionType.TrueFalse)
        {
            var trueIsCorrect = source[0].IsCorrect;

            return new List<QuizQuestionOption>
            {
                new QuizQuestionOption
                {
                    Text = "True",
                    IsCorrect = trueIsCorrect,
                    SortOrder = 1
                },
                new QuizQuestionOption
                {
                    Text = "False",
                    IsCorrect = !trueIsCorrect,
                    SortOrder = 2
                }
            };
        }

        // In these types every entry is a correct answer by itself.
        var allCorrect =
            request.Type == QuestionType.FillBlank ||
            request.Type == QuestionType.Matching ||
            request.Type == QuestionType.Ordering;

        return source
            .Select((option, index) => new QuizQuestionOption
            {
                Text = option.Text.Trim(),
                MatchText = request.Type == QuestionType.Matching
                    ? option.MatchText!.Trim()
                    : null,
                IsCorrect = allCorrect || option.IsCorrect,
                SortOrder = index + 1
            })
            .ToList();
    }

    private static QuestionDetails ToDetails(QuizQuestion question)
    {
        return new QuestionDetails
        {
            Id = question.Id,
            QuizId = question.QuizId,
            Type = question.Type,
            Text = question.Text,
            Points = question.Points,
            SortOrder = question.SortOrder,
            ModelAnswer = question.ModelAnswer,
            Options = question.Options
                .OrderBy(option => option.SortOrder)
                .ThenBy(option => option.Id)
                .Select(option => new QuestionOptionDto
                {
                    Text = option.Text,
                    MatchText = option.MatchText,
                    IsCorrect = option.IsCorrect
                })
                .ToList()
        };
    }

    // The teacher, or an assistant of the quiz's group.
    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int quizId) =>
        (await StaffAccess.ForQuizAsync(context, user, quizId)).WorkspaceId;
}