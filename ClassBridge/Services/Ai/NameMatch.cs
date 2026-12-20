using System.Text;

namespace ClassBridge.Services.Ai;

// Finds a person whichever script the name was typed in: "شريف بدوي" finds
// "sherif badawy" and the other way round. Both spellings are reduced to
// their consonants (vowels are not written in Arabic, and Latin spellings of
// them vary), so "sherif badawy" and "شريف بدوي" both become "Srf bd".
public static class NameMatch
{
    private static readonly Dictionary<char, string> Arabic = new()
    {
        ['ب'] = "b", ['ت'] = "t", ['ث'] = "t", ['ج'] = "j", ['خ'] = "K", ['د'] = "d", ['ذ'] = "d",
        ['ر'] = "r", ['ز'] = "z", ['س'] = "s", ['ش'] = "S", ['ص'] = "s", ['ض'] = "d", ['ط'] = "t",
        ['ظ'] = "z", ['غ'] = "G", ['ف'] = "f", ['ق'] = "k", ['ك'] = "k", ['ل'] = "l", ['م'] = "m",
        ['ن'] = "n", ['پ'] = "b", ['چ'] = "S", ['گ'] = "j", ['ڤ'] = "f"
    };

    // Letters that are vowels or soft in either script.
    private const string Weak = "aeiouyw'hاوىيءأإآؤئةهع";

    public static string Key(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var word = new StringBuilder();
        var result = new StringBuilder();
        var lower = text.ToLowerInvariant();

        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i];

            if (c == 'ـ' || (c >= '\u064B' && c <= '\u065F'))
            {
                continue; // tatweel and vowel marks
            }

            if (Arabic.TryGetValue(c, out var mapped))
            {
                Append(word, mapped[0]);
            }
            else if (c is >= 'a' and <= 'z')
            {
                var next = i + 1 < lower.Length ? lower[i + 1] : '\0';

                switch (c)
                {
                    case 's' when next == 'h': Append(word, 'S'); i++; break;
                    case 'k' when next == 'h': Append(word, 'K'); i++; break;
                    case 'g' when next == 'h': Append(word, 'G'); i++; break;
                    case 't' when next == 'h': Append(word, 't'); i++; break;
                    case 'd' when next == 'h': Append(word, 'd'); i++; break;
                    case 'c' when next == 'h': Append(word, 'S'); i++; break;
                    case 'c': Append(word, 'k'); break;
                    case 'q': Append(word, 'k'); break;
                    case 'g': Append(word, 'j'); break;
                    case 'p': Append(word, 'b'); break;
                    case 'v': Append(word, 'f'); break;
                    case 'x': Append(word, 'k'); Append(word, 's'); break;
                    default:
                        if (Weak.IndexOf(c) < 0)
                        {
                            Append(word, c);
                        }
                        break;
                }
            }
            else if (!char.IsLetterOrDigit(c))
            {
                Flush(word, result);
            }
        }

        Flush(word, result);
        return result.ToString().Trim();
    }

    // True when every word typed is found, by consonants, in the name.
    public static bool Matches(string? name, string? query)
    {
        var wanted = Key(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var have = Key(name);

        return wanted.Length > 0
               && wanted.All(part => part.Length >= 2 && have.Contains(part, StringComparison.Ordinal));
    }

    private static void Append(StringBuilder word, char c)
    {
        if (word.Length == 0 || word[^1] != c)
        {
            word.Append(c);
        }
    }

    private static void Flush(StringBuilder word, StringBuilder result)
    {
        if (word.Length > 0)
        {
            result.Append(word).Append(' ');
            word.Clear();
        }
    }
}
