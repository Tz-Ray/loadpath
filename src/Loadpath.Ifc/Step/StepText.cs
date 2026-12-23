using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Loadpath.Ifc;

/// <summary>Decodes the text between the quotes of a STEP string (ISO 10303-21, clause 6.4.3).</summary>
internal static class StepText
{
    public static string Decode(ReadOnlySpan<byte> raw)
    {
        if (raw.IndexOfAnyExceptInRange((byte)' ', (byte)'~') < 0 && !raw.Contains((byte)'\\'))
        {
            return Encoding.ASCII.GetString(raw);
        }

        var text = new StringBuilder(raw.Length);
        Encoding page = Encoding.Latin1;
        int at = 0;
        while (at < raw.Length)
        {
            ReadOnlySpan<byte> rest = raw[at..];
            if (rest[0] == '\\')
            {
                at += Escape(rest, text, ref page);
            }
            else if (rest[0] >= 0x80)
            {
                at += Unescaped(rest, text);
            }
            else
            {
                // Line breaks inside a string only fold the file; they are not part of the text.
                if (rest[0] is not ((byte)'\r' or (byte)'\n'))
                {
                    text.Append((char)rest[0]);
                }

                at++;
            }
        }

        // Half a surrogate pair is no character: a round trip turns it into the replacement character.
        return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text.ToString()));
    }

    /// <summary>Handles one control directive and returns its length. An unknown one is kept as it stands.</summary>
    private static int Escape(ReadOnlySpan<byte> rest, StringBuilder text, ref Encoding page)
    {
        if (rest.StartsWith(@"\\"u8))
        {
            text.Append('\\');
            return 2;
        }

        if (rest.StartsWith(@"\S\"u8) && rest.Length > 3)
        {
            text.Append(page.GetString([(byte)(rest[3] | 0x80)]));
            return 4;
        }

        if (rest.Length > 3 && rest[1] == 'P' && rest[2] is >= (byte)'A' and <= (byte)'I' && rest[3] == '\\')
        {
            // \PA\ to \PI\ choose ISO 8859-1 to 8859-9, which are Windows code pages 28591 to 28599.
            page = CodePagesEncodingProvider.Instance.GetEncoding(28591 + rest[2] - 'A') ?? Encoding.Latin1;
            return 4;
        }

        if (rest.StartsWith(@"\X\"u8) && rest.Length >= 5 && Hex(rest.Slice(3, 2)) is int code)
        {
            text.Append((char)code);
            return 5;
        }

        if (rest.StartsWith(@"\X2\"u8))
        {
            return Wide(rest, 4, text);
        }

        if (rest.StartsWith(@"\X4\"u8))
        {
            return Wide(rest, 8, text);
        }

        text.Append('\\');
        return 1;
    }

    /// <summary>Characters of four or eight hexadecimal digits each, up to the closing <c>\X0\</c>.</summary>
    private static int Wide(ReadOnlySpan<byte> rest, int digits, StringBuilder text)
    {
        int at = 4;
        while (at + digits <= rest.Length && Hex(rest.Slice(at, digits)) is int code)
        {
            text.Append(digits == 4 ? ((char)code).ToString() : Rune.IsValid(code) ? new Rune(code).ToString() : "\uFFFD");
            at += digits;
        }

        return rest[at..].StartsWith(@"\X0\"u8) ? at + 4 : at;
    }

    /// <summary>Bytes above 127 are not allowed in older files but common: usually UTF-8, otherwise Latin-1.</summary>
    private static int Unescaped(ReadOnlySpan<byte> rest, StringBuilder text)
    {
        int length = rest.IndexOfAnyInRange((byte)0, (byte)0x7F);
        ReadOnlySpan<byte> run = length < 0 ? rest : rest[..length];
        text.Append((Utf8.IsValid(run) ? Encoding.UTF8 : Encoding.Latin1).GetString(run));
        return run.Length;
    }

    private static int? Hex(ReadOnlySpan<byte> digits) =>
        int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code) ? code : null;
}
