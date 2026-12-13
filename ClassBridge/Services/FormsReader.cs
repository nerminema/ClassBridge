using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Google.Apis.Auth.OAuth2;

namespace ClassBridge.Services;

internal sealed class FormsReader(IHttpClientFactory clients, string? teacherToken = null)
{
    private GoogleCredential? credential;

    internal sealed record Form(string ResponderUri, Settings Settings, Item[]? Items);
    internal sealed record Settings(string? EmailCollectionType, Quiz? QuizSettings);
    internal sealed record Quiz(bool IsQuiz);
    internal sealed record Item(string? Title, Single? QuestionItem, Group? QuestionGroupItem);
    internal sealed record Single(Question Question);
    internal sealed record Group(Question[] Questions);
    internal sealed record Question(string QuestionId, Grading? Grading, Row? RowQuestion);
    internal sealed record Row(string? Title);
    internal sealed record Grading(decimal PointValue);
    internal sealed record Response(string ResponseId, string? RespondentEmail, DateTimeOffset LastSubmittedTime,
        decimal? TotalScore, Dictionary<string, Answer>? Answers);
    internal sealed record Answer(Texts? TextAnswers, Uploads? FileUploadAnswers);
    internal sealed record Texts(Text[]? Answers);
    internal sealed record Text(string Value);
    internal sealed record Uploads(Upload[]? Answers);
    internal sealed record Upload(string FileName);
    private sealed record Page(Response[]? Responses, string? NextPageToken);

    internal static bool Matches(string? url, string? responder)
    {
        static string? Id(string? link)
        {
            var m = Regex.Match(link ?? "",
                @"\Ahttps://docs\.google\.com/forms/(?:u/[0-9]+/)?d/((?:e/)?[A-Za-z0-9_-]+)/viewform/?(?:[?#].*)?\z");
            return m.Success ? m.Groups[1].Value : null;
        }
        return Id(url) is string id && id == Id(responder);
    }

    private async Task<T> Read<T>(string path, CancellationToken ct) where T : class
    {
        var token = teacherToken;
        if (token == null)
        {
            credential ??= (await GoogleCredential.GetApplicationDefaultAsync(ct)).CreateScoped(
                "https://www.googleapis.com/auth/forms.body.readonly",
                "https://www.googleapis.com/auth/forms.responses.readonly");
            token = await ((ITokenAccess)credential).GetAccessTokenForRequestAsync(null, ct);
        }
        using var client = clients.CreateClient("ClassBridgeForms");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://forms.googleapis.com/v1/forms/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct) ?? throw new InvalidDataException();
    }

    internal Task<Form> GetForm(string id, CancellationToken ct) => Read<Form>(id, ct);

    internal async Task<List<Response>> Responses(string id, CancellationToken ct)
    {
        var result = new List<Response>();
        string? token = null;
        do
        {
            var page = await Read<Page>(id + "/responses?pageSize=200" +
                (token == null ? "" : "&pageToken=" + Uri.EscapeDataString(token)), ct);
            result.AddRange(page.Responses ?? []);
            token = page.NextPageToken;
        } while (!string.IsNullOrEmpty(token));
        return result;
    }

    internal static (string Text, decimal? Score) Convert(Form form, Response response, decimal max)
    {
        var labels = new Dictionary<string, string>();
        decimal points = 0;
        foreach (var item in form.Items ?? [])
        {
            Question[] questions = item.QuestionItem is { } one ? [one.Question] :
                item.QuestionGroupItem?.Questions ?? [];
            foreach (var q in questions)
            {
                labels[q.QuestionId] = (item.Title ?? q.QuestionId) +
                    (q.RowQuestion?.Title is string row ? " / " + row : "");
                points += q.Grading?.PointValue ?? 0;
            }
        }

        var lines = new List<string> { "Google Forms" };
        foreach (var (id, answer) in response.Answers ?? new Dictionary<string, Answer>())
        {
            var values = (answer.TextAnswers?.Answers ?? []).Select(a => a.Value)
                .Concat((answer.FileUploadAnswers?.Answers ?? []).Select(a => "[File] " + a.FileName));
            lines.Add(labels.GetValueOrDefault(id, id) + ": " + string.Join(", ", values));
        }
        var text = string.Join("\n", lines);
        if (text.Length > 8000) throw new InvalidDataException("Response exceeds the homework limit.");
        decimal? score = null;
        if (form.Settings.QuizSettings?.IsQuiz == true && response.TotalScore is decimal raw &&
            points > 0 && raw >= 0 && raw <= points)
            score = Math.Round(raw * max / points, 2, MidpointRounding.AwayFromZero);
        return (text, score);
    }
}

