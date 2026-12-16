using System.Text;

namespace PokeDsStudio.Core.Text;

/// <summary>
/// Gen 4 character codes (DPPt/HGSS), in the order of the glyphs of the game font. The font follows the usual character
/// sets: Japanese kana, full-width forms, Latin letters in Latin-1 order, then Hangul in KS X 1001 order. When two
/// glyphs look the same (full width and half width), the second one gets a close character, so that every code keeps a
/// different character.
/// </summary>
internal static class Gen4Characters
{
    private const int KoreanCodePage = 949;

    /// <summary>All known codes with their character. When a character appears twice, the first code is preferred.</summary>
    public static IEnumerable<(ushort Code, char Character)> All()
    {
        return Sequence(0x0001, "\u3000")
            .Concat(Sequence(0x0002, Range('ぁ', 'ん', "ゎゐゑ")))
            .Concat(Sequence(0x0052, Range('ァ', 'ン', "ヮヰヱ")))
            .Concat(Sequence(0x00A2, Range('０', '９') + Range('Ａ', 'Ｚ') + Range('ａ', 'ｚ')))
            .Concat(Sequence(0x00E1, "！？、。⋯・／「」『』（）㊚㊛＋－⊗⊘＝～：；．，♤♧♡♢☆◎○□△◇＠♫％☼☔☰❄☋♔♕☊⇗⇘☾¥♈♉♊♋♌♍♎♏←↑↓→‣＆"))
            .Concat(Sequence(0x0121, Range('0', '9') + Range('A', 'Z') + Range('a', 'z')))
            .Concat(Sequence(0x015F, Range('À', 'ÿ') + "ŒœŞşªº¹²³$¡¿!?,.…·/‘’“”„《》()♂♀+-*#=&~:;♠♣♥♦★◉●■▲◆@♪%☀☁☂☃☺♚♛☹↗↘☽ ⁴₧₦\u2009"))
            .Concat(Sequence(0x01E8, "°_＿"))
            .Concat(Sequence(0x0400, Hangul()))
            .Concat(Sequence(0x0D31, Range('ᄀ', 'ᄒ') + "ᅡᅢᅣᅤᅥᅦᅧᅨᅩᅭᅮᅲᅳᅵ"))
            .Concat(Sequence(0x0D61, "뢔쌰쎼쓔쬬"));
    }

    private static IEnumerable<(ushort Code, char Character)> Sequence(int first, string characters)
    {
        return characters.Select((c, i) => ((ushort)(first + i), c));
    }

    private static string Range(char first, char last, string skipped = "")
    {
        return new string([.. Enumerable.Range(first, last - first + 1).Select(c => (char)c).Where(c => !skipped.Contains(c))]);
    }

    /// <summary>The 2350 Hangul syllables of KS X 1001 (rows 16 to 40, 94 characters each).</summary>
    private static string Hangul()
    {
        Encoding korean = CodePagesEncodingProvider.Instance.GetEncoding(KoreanCodePage)
            ?? throw new InvalidOperationException("Jeu de caractères coréen introuvable.");
        byte[] bytes = [.. Enumerable.Range(0xB0, 25).SelectMany(row => Enumerable.Range(0xA1, 94).SelectMany(column => new[] { (byte)row, (byte)column }))];
        return korean.GetString(bytes);
    }
}
