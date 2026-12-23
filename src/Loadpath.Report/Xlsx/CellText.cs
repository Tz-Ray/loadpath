using System.Globalization;
using System.Text;

namespace Loadpath.Report.Xlsx;

/// <summary>Makes any text safe to store in a cell.</summary>
internal static class CellText
{
    /// <summary>The most characters Excel accepts in one cell.</summary>
    public const int MaxLength = 32_767;

    /// <summary>
    /// Replaces what XML cannot hold, and cuts off what a cell cannot hold. Line ends become single line feeds.
    /// </summary>
    public static string Clean(string text)
    {
        if (IsPlain(text))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                clean.Append(c).Append(text[++i]);
            }
            else if (c == '\r')
            {
                if (i + 1 == text.Length || text[i + 1] != '\n')
                {
                    clean.Append('\n');
                }
            }
            else
            {
                clean.Append(IsLegal(c) ? c : '\uFFFD');
            }
        }

        if (clean.Length > MaxLength)
        {
            int length = MaxLength - 1;
            clean.Length = char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length;
            clean.Append('…');
        }

        return clean.ToString();
    }

    /// <summary>
    /// Excel reads _x0041_ in a stored text as the character with that code. Identifiers in building files can contain such a
    /// sequence by chance; writing its first underscore as a code itself keeps it as it is.
    /// </summary>
    public static string Encode(string clean)
    {
        int at = clean.IndexOf("_x", StringComparison.Ordinal);
        if (at < 0)
        {
            return clean;
        }

        var encoded = new StringBuilder(clean.Length + 6);
        for (int i = 0; i < clean.Length; i++)
        {
            encoded.Append(IsCode(clean, i) ? "_x005F_" : clean[i]);
        }

        return encoded.ToString();
    }

    /// <summary>Whether Excel would take the text for a formula if somebody typed it into a cell.</summary>
    public static bool LooksLikeFormula(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t';

    private static bool IsCode(string text, int at) =>
        at + 7 <= text.Length && text[at] == '_' && text[at + 1] == 'x' && text[at + 6] == '_'
        && ushort.TryParse(text.AsSpan(at + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    private static bool IsPlain(string text)
    {
        if (text.Length > MaxLength)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c == '\r' || !IsLegal(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether XML 1.0 allows the character on its own, not as half of a surrogate pair.</summary>
    private static bool IsLegal(char c) => c is '\t' or '\n' || (c >= ' ' && !char.IsSurrogate(c) && c is not ('\uFFFE' or '\uFFFF'));
}
