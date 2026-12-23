using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClassBridge.Services.Ai;

namespace ClassBridge.Services.Ebooks;

// One written answer space and the printed text just above it.
public sealed record UploadCandidate(string Key, string Context, double HeightFraction);

// Decides which written answer spaces should let a student upload a photo or
// PDF of their working: long problems (physics, maths, chemistry) where the
// answer is a calculation or a drawing, not a few words. The site's AI reads
// the question and decides; when it is busy or not set up, a simple word and
// symbol check decides instead. The teacher can change every choice.
public sealed partial class EbookUploadAdvisor(OpenRouterClient ai, ILogger<EbookUploadAdvisor> logger)
{
    private const int MaxItems = 60;

    public async Task<Dictionary<string, bool>> DecideAsync(
        IReadOnlyList<UploadCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        var result = candidates.ToDictionary(item => item.Key, Heuristic);

        if (candidates.Count == 0 || !await ai.IsConfiguredAsync(cancellationToken))
        {
            return result;
        }

        var items = new JsonArray();

        foreach (var candidate in candidates.Take(MaxItems))
        {
            items.Add(new JsonObject
            {
                ["id"] = candidate.Key,
                ["text_above_the_answer_space"] = candidate.Context,
                ["answer_space_height_percent_of_page"] = Math.Round(candidate.HeightFraction * 100)
            });
        }

        var prompt =
            "A teacher turned a school worksheet into an interactive ebook. Each item is a written " +
            "answer space on a page, with the printed text just above it (it may also hold the end " +
            "of an earlier question, and Arabic or English; the text may be out of order).\n" +
            "Decide for each item whether students should be able to upload a photo or PDF of their " +
            "handwritten working. Say true for long problems whose answer is a calculation, a " +
            "derivation, a proof, a diagram, a graph or a table of working: physics, maths and " +
            "chemistry problems, \"solve\", \"calculate\", \"find\", \"prove\", \"draw\", \"balance the " +
            "equation\". Say false for answers that are words or a sentence: definitions, " +
            "explanations, short answers, \"give a reason\", \"what is\", \"name\", or when the text " +
            "does not look like a question.\n" +
            "Reply with only a JSON array, no other text, like " +
            "[{\"id\":\"p1-3\",\"upload\":true}].\n\n" +
            items.ToJsonString();

        try
        {
            var reply = await ai.ChatAsync(
                [new JsonObject { ["role"] = "user", ["content"] = prompt }],
                null,
                cancellationToken);

            foreach (var element in ParseArray(reply["content"]?.GetValue<string>()))
            {
                if (element.ValueKind == JsonValueKind.Object &&
                    element.TryGetProperty("id", out var id) &&
                    id.ValueKind == JsonValueKind.String &&
                    element.TryGetProperty("upload", out var upload) &&
                    upload.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                    result.ContainsKey(id.GetString()!))
                {
                    result[id.GetString()!] = upload.GetBoolean();
                }
            }
        }
        catch (AiUnavailableException exception)
        {
            logger.LogInformation("Upload review by the AI skipped: {Reason}", exception.Message);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            logger.LogWarning(exception, "The AI answer about uploads could not be read");
        }

        return result;
    }

    // When the AI cannot be asked: working-out words or maths symbols in the
    // text above, or a tall answer space.
    internal static bool Heuristic(UploadCandidate candidate)
    {
        var text = candidate.Context.ToLowerInvariant();

        return WorkingWords().IsMatch(text) ||
               MathSymbols().Matches(text).Count >= 2 ||
               candidate.HeightFraction >= 0.22;
    }

    [GeneratedRegex(
        @"\b(solve|calculate|compute|find the|prove|show that|derive|draw|sketch|plot|balance|simplify|evaluate|determine)\b|احسب|حل |أثبت|اثبت|ارسم|اوجد|أوجد|جد |بسّط|بسط|اشتق|رتب المعادلة|وازن",
        RegexOptions.IgnoreCase)]
    private static partial Regex WorkingWords();

    [GeneratedRegex(@"[=+×÷√∫∑π^/]|\d\s*[a-z]\b|\b[a-z]\s*=")]
    private static partial Regex MathSymbols();

    // The reply may wrap the array in a code fence or add a sentence.
    private static List<JsonElement> ParseArray(string? content)
    {
        var text = content ?? string.Empty;
        var start = text.IndexOf('[');
        var end = text.LastIndexOf(']');

        if (start < 0 || end <= start)
        {
            return [];
        }

        using var document = JsonDocument.Parse(text[start..(end + 1)]);

        return document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.EnumerateArray().Select(item => item.Clone()).ToList()
            : [];
    }
}
