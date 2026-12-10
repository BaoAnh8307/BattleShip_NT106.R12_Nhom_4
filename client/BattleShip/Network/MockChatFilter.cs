using System.Text;
using System.Text.RegularExpressions;

namespace BattleShip.Network;

internal static class MockChatFilter
{
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+");
    private static readonly Regex FormatCharacter = new(@"\p{Cf}");
    private static readonly Regex Blocked = LoadBlocklist();

    public static string Moderate(string text)
    {
        text = text.Trim();
        if (text.Length is 0 or > ChatMessage.MaxLength || text.Any(IsLineControl))
            throw new ServerErrorException("INVALID_PARAMS",
                $"Tin nhắn phải có một dòng, từ 1 đến {ChatMessage.MaxLength} ký tự.");

        return Blocked.IsMatch(Words(text)) ? "bạn có khỏe không?" : text;
    }

    private static bool IsLineControl(char value) =>
        char.IsControl(value) || value is '\u2028' or '\u2029';

    private static string Words(string text) => string.Join(" ",
        Word.Matches(FormatCharacter.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), ""))
            .Select(match => match.Value));

    private static Regex LoadBlocklist()
    {
        using var stream = typeof(MockChatFilter).Assembly.GetManifestResourceStream("BattleShip.ChatBlocklist")
            ?? throw new InvalidOperationException("Thiếu danh sách từ cấm.");
        using var reader = new StreamReader(stream);
        var terms = new HashSet<string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.TrimStart().StartsWith('#')) continue;
            var term = Words(line);
            if (term.Length > 0) terms.Add(Regex.Escape(term));
        }
        return new Regex(terms.Count == 0 ? "(?!)" : $@"(?:^| )(?:{string.Join("|", terms)})(?: |$)");
    }
}