using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Services.Ai;

// How many questions of a quiz come from each lesson's question bank, from the
// share (percent) the teacher gave each lesson.
public static class QuizPlan
{
    public sealed record Share(int LessonId, decimal Percent);

    public sealed record Slice(int LessonId, decimal Percent, int Questions);

    // The shares must add up to 100. Rounding uses the largest remainder, so
    // the counts always add up to the total.
    public static List<Slice> Allocate(int totalQuestions, IReadOnlyList<Share> shares)
    {
        if (totalQuestions is < 1 or > 200)
        {
            throw new ValidationException("A quiz needs between 1 and 200 questions.");
        }

        if (shares.Count == 0)
        {
            throw new ValidationException("Say which lessons the quiz is about, and how much of it each lesson gets.");
        }

        if (shares.Select(s => s.LessonId).Distinct().Count() != shares.Count)
        {
            throw new ValidationException("A lesson is listed twice.");
        }

        if (shares.Any(s => s.Percent <= 0))
        {
            throw new ValidationException("Every lesson needs a percentage above 0.");
        }

        var sum = shares.Sum(s => s.Percent);

        if (Math.Abs(sum - 100m) > 0.01m)
        {
            throw new ValidationException($"The percentages add up to {sum:0.##}%, not 100%.");
        }

        var exact = shares.Select(s => (s, Value: totalQuestions * s.Percent / 100m)).ToList();
        var counts = exact.Select(e => (int)Math.Floor(e.Value)).ToArray();
        var left = totalQuestions - counts.Sum();

        foreach (var index in Enumerable.Range(0, exact.Count)
                     .OrderByDescending(i => exact[i].Value - counts[i])
                     .ThenBy(i => i)
                     .Take(left))
        {
            counts[index]++;
        }

        return exact.Select((e, i) => new Slice(e.s.LessonId, e.s.Percent, counts[i])).ToList();
    }
}
