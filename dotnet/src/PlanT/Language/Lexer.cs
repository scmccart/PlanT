using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace PlanT.Language;

/// <summary>One reserved word: <c>operator</c>, <c>cost</c>, <c>needs</c>, <c>adds</c>, <c>drops</c>, <c>true</c>, or <c>false</c>.</summary>
internal enum Keyword
{
    Operator,
    Cost,
    Needs,
    Adds,
    Drops,
    True,
    False,
}

/// <summary>What a <see cref="Token"/> is; <see cref="Token"/>'s other fields carry its value.</summary>
internal enum TokenKind
{
    /// <summary>An identifier that is not a reserved word; <see cref="Token.Text"/> holds it.</summary>
    Identifier,

    /// <summary>A reserved word; <see cref="Token.Keyword"/> holds it.</summary>
    Keyword,

    /// <summary><c>?name</c>; <see cref="Token.Text"/> holds the name without the <c>?</c>.</summary>
    Variable,

    /// <summary>A number with neither a fraction nor an exponent; <see cref="Token.Integer"/> holds it.</summary>
    Integer,

    /// <summary>Any other number, finite by construction; <see cref="Token.Double"/> holds it.</summary>
    Double,

    /// <summary>A quoted string, non-blank by construction; <see cref="Token.Text"/> holds its value.</summary>
    String,

    /// <summary><c>?-</c>.</summary>
    Query,

    LeftParen,
    RightParen,
    Comma,
    Period,

    /// <summary>The end of the text.</summary>
    End,
}

/// <summary>A token and the position of its first code point.</summary>
internal readonly record struct Token(
    TokenKind Kind,
    Position Position,
    string Text = "",
    Keyword Keyword = default,
    long Integer = 0,
    double Double = 0)
{
    /// <summary>How the token reads in an error message.</summary>
    public string Describe() => Kind switch
    {
        TokenKind.Identifier => $"identifier '{Text}'",
        TokenKind.Keyword => $"reserved word '{Lexicon.Word(Keyword)}'",
        TokenKind.Variable => $"variable '?{Text}'",
        TokenKind.Integer => $"number '{Integer.ToString(CultureInfo.InvariantCulture)}'",
        TokenKind.Double => $"number '{Double.ToString(CultureInfo.InvariantCulture)}'",
        TokenKind.String => $"string \"{Text}\"",
        TokenKind.Query => "'?-'",
        TokenKind.LeftParen => "'('",
        TokenKind.RightParen => "')'",
        TokenKind.Comma => "','",
        TokenKind.Period => "'.'",
        _ => "the end of the text",
    };
}

/// <summary>The language's fixed vocabulary: the reserved words, and what counts as an identifier.</summary>
internal static class Lexicon
{
    /// <summary>The reserved words, matched exactly and case-sensitively.</summary>
    public static IReadOnlyList<string> ReservedWords { get; } =
        ["operator", "cost", "needs", "adds", "drops", "true", "false"];

    public static string Word(Keyword keyword) => ReservedWords[(int)keyword];

    public static bool TryKeyword(string word, out Keyword keyword)
    {
        for (var index = 0; index < ReservedWords.Count; index++)
        {
            if (string.Equals(ReservedWords[index], word, StringComparison.Ordinal))
            {
                keyword = (Keyword)index;
                return true;
            }
        }

        keyword = default;
        return false;
    }

    public static bool IsReserved(string word) => TryKeyword(word, out _);

    /// <summary>
    /// The code points a blank string consists of: the 25 with the Unicode White_Space property,
    /// as <c>docs/designs/language.md</c>, "Strings", lists them. Fixed here rather than read from
    /// the runtime's Unicode table, so the rule is the same in every implementation and version.
    /// </summary>
    public static IReadOnlyList<int> BlankCodePoints => BlankList;

    private static readonly int[] BlankList =
    [
        0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x0020, 0x0085, 0x00A0, 0x1680,
        0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A,
        0x2028, 0x2029, 0x202F, 0x205F, 0x3000,
    ];

    /// <summary>
    /// Empty, or only code points on <see cref="BlankCodePoints"/>. A quoted string that is blank
    /// fails to load (<c>blankString</c>), and a string constant that is blank fails to write
    /// (<c>unwritableString</c>). <see cref="Terms.StringConstant"/> rejects only the empty
    /// string, so this check, not the constructor, is the rule in .NET.
    /// </summary>
    /// <remarks>
    /// Every listed code point is a single UTF-16 unit and none is a surrogate, so testing the
    /// units gives the code-point answer: a string holding any surrogate is not blank.
    /// </remarks>
    public static bool IsBlank(string value)
    {
        foreach (var c in value)
        {
            if (Array.IndexOf(BlankList, (int)c) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>An ASCII letter followed by ASCII letters, ASCII digits, or <c>_</c>.</summary>
    public static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || !char.IsAsciiLetter(text[0]))
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The on-demand lexer over one text: Unicode code points in, one token at a time out.
/// </summary>
/// <remarks>
/// Every rule here is <c>docs/designs/language.md</c>, "Lexical Rules". The lexer iterates code
/// points (<see cref="Rune"/>s), never UTF-16 code units, so columns and string contents agree with
/// every other implementation; an unpaired surrogate counts as one code point. It runs only when
/// the parser asks for the next token, so a lexical error later in the text can never preempt a
/// syntax error earlier in it. An error that comes from a token's own text is raised when that
/// token is read, before the parser decides whether the token belongs where it stands.
/// </remarks>
internal sealed class Lexer
{
    private const int EndOfText = -1;

    private readonly string _text;

    // The text decoded once into code points, and each code point's UTF-16 offset (plus the
    // text's length at the end), so a string token can copy its code points' original UTF-16
    // units — an unpaired surrogate decodes to U+FFFD but must keep its own unit in a value.
    private readonly Rune[] _runes;
    private readonly int[] _offsets;
    private int _index;
    private int _line = 1;
    private int _column = 1;

    /// <summary>Starts lexing <paramref name="text"/>. A single leading U+FEFF is skipped and occupies no column.</summary>
    public Lexer(string text)
    {
        _text = text;
        var runes = new List<Rune>(text.Length);
        var offsets = new List<int>(text.Length + 1);
        var offset = 0;
        while (offset < text.Length)
        {
            // An unpaired surrogate decodes as U+FFFD consuming one unit: one code point.
            Rune.DecodeFromUtf16(text.AsSpan(offset), out var rune, out var consumed);
            runes.Add(rune);
            offsets.Add(offset);
            offset += Math.Max(consumed, 1);
        }

        offsets.Add(text.Length);
        _runes = [.. runes];
        _offsets = [.. offsets];
        _index = _runes.Length > 0 && _runes[0].Value == 0xFEFF ? 1 : 0;
    }

    private Position CurrentPosition => new(_line, _column);

    /// <summary>
    /// Lexes the next token, or the first lexical error at or after the current point. After the
    /// end of the text every call returns an <see cref="TokenKind.End"/> token.
    /// </summary>
    public bool TryNext(out Token token, [NotNullWhen(false)] out LoadError? error)
    {
        SkipWhitespaceAndComments();
        var position = CurrentPosition;
        var c = Peek(0);
        error = null;

        switch (c)
        {
            case EndOfText:
                token = new Token(TokenKind.End, position);
                return true;
            case >= 'a' and <= 'z' or >= 'A' and <= 'Z':
                var word = Word();
                token = Lexicon.TryKeyword(word, out var keyword)
                    ? new Token(TokenKind.Keyword, position, Keyword: keyword)
                    : new Token(TokenKind.Identifier, position, word);
                return true;
            case >= '0' and <= '9':
                return TryNumber(position, out token, out error);
            case '-' when IsAsciiDigit(Peek(1)):
                return TryNumber(position, out token, out error);
            case '?':
                return TryQueryOrVariable(position, out token, out error);
            case '"':
                return TryString(position, out token, out error);
            case ':' when Peek(1) == '-':
                token = default;
                error = new LoadError(
                    LoadErrorKind.RulesNotSupported,
                    position,
                    "':-' is reserved for a future rule form; rules are not supported.");
                return false;
            case '(':
                token = Punctuation(TokenKind.LeftParen, position);
                return true;
            case ')':
                token = Punctuation(TokenKind.RightParen, position);
                return true;
            case ',':
                token = Punctuation(TokenKind.Comma, position);
                return true;
            case '.':
                token = Punctuation(TokenKind.Period, position);
                return true;
            default:
                token = default;
                error = UnexpectedCharacter(position);
                return false;
        }
    }

    private static bool IsAsciiDigit(int c) => c is >= '0' and <= '9';

    private static bool IsAsciiLetter(int c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private static bool IsWordCharacter(int c) => IsAsciiLetter(c) || IsAsciiDigit(c) || c == '_';

    /// <summary>The code point <paramref name="offset"/> places ahead, or <see cref="EndOfText"/>.</summary>
    private int Peek(int offset)
    {
        var index = _index + offset;
        return index < _runes.Length ? _runes[index].Value : EndOfText;
    }

    private bool IsLoneSurrogateAt(int index) =>
        _offsets[index + 1] - _offsets[index] == 1 && char.IsSurrogate(_text[_offsets[index]]);

    /// <summary>Takes one code point, advancing the line or the column.</summary>
    private void Bump()
    {
        if (_index >= _runes.Length)
        {
            return;
        }

        if (_runes[_index].Value == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }

        _index++;
    }

    /// <summary>The text from code point <paramref name="start"/> up to the current one.</summary>
    private string Slice(int start) => _text[_offsets[start].._offsets[_index]];

    private void SkipWhitespaceAndComments()
    {
        while (true)
        {
            switch (Peek(0))
            {
                case ' ' or '\t' or '\r' or '\n':
                    Bump();
                    break;
                case '/' when Peek(1) == '/':
                    while (Peek(0) is not (EndOfText or '\n'))
                    {
                        Bump();
                    }

                    break;
                default:
                    return;
            }
        }
    }

    private Token Punctuation(TokenKind kind, Position position)
    {
        Bump();
        return new Token(kind, position);
    }

    /// <summary>The longest run of ASCII letters, ASCII digits, and <c>_</c> from here.</summary>
    private string Word()
    {
        var start = _index;
        while (IsWordCharacter(Peek(0)))
        {
            Bump();
        }

        return Slice(start);
    }

    private bool TryQueryOrVariable(Position position, out Token token, [NotNullWhen(false)] out LoadError? error)
    {
        var next = Peek(1);
        if (next == '-')
        {
            Bump();
            Bump();
            token = new Token(TokenKind.Query, position);
            error = null;
            return true;
        }

        if (IsAsciiLetter(next))
        {
            Bump();
            var name = Word();
            if (Lexicon.IsReserved(name))
            {
                token = default;
                error = new LoadError(
                    LoadErrorKind.ReservedWord,
                    position,
                    $"'{name}' is a reserved word and cannot name a variable.");
                return false;
            }

            token = new Token(TokenKind.Variable, position, name);
            error = null;
            return true;
        }

        token = default;
        error = UnexpectedCharacter(position);
        return false;
    }

    private void Digits()
    {
        while (IsAsciiDigit(Peek(0)))
        {
            Bump();
        }
    }

    /// <summary>A number, from its first code point: a digit, or a <c>-</c> the caller saw a digit after.</summary>
    private bool TryNumber(Position position, out Token token, [NotNullWhen(false)] out LoadError? error)
    {
        var start = _index;
        if (Peek(0) == '-')
        {
            Bump();
        }

        Digits();

        var isDouble = false;

        // A fraction only when a digit follows the `.`; otherwise the `.` ends the clause.
        if (Peek(0) == '.' && IsAsciiDigit(Peek(1)))
        {
            isDouble = true;
            Bump();
            Digits();
        }

        // An exponent only when complete: `E` or `e`, an optional sign, at least one digit.
        if (Peek(0) is 'E' or 'e')
        {
            var sign = Peek(1) is '+' or '-' ? 1 : 0;
            if (IsAsciiDigit(Peek(1 + sign)))
            {
                isDouble = true;
                Bump();
                if (sign == 1)
                {
                    Bump();
                }

                Digits();
            }
        }

        var text = Slice(start);

        // No run-on into a name, checked before the value.
        if (IsAsciiLetter(Peek(0)) || Peek(0) == '_')
        {
            token = default;
            error = new LoadError(
                LoadErrorKind.MalformedNumber,
                position,
                $"The number '{text}' runs directly into a name.");
            return false;
        }

        if (isDouble)
        {
            // .NET's double parsing is correctly rounded (nearest, ties to even); an overflow
            // parses as an infinity and an underflow as a zero of the literal's sign.
            var value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (!double.IsFinite(value))
            {
                token = default;
                error = new LoadError(
                    LoadErrorKind.NumberOutOfRange,
                    position,
                    $"The number '{text}' is too large for a double.");
                return false;
            }

            token = new Token(TokenKind.Double, position, Double: value);
            error = null;
            return true;
        }

        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
        {
            token = default;
            error = new LoadError(
                LoadErrorKind.IntegerOutOfRange,
                position,
                $"The integer '{text}' does not fit in 64 signed bits.");
            return false;
        }

        token = new Token(TokenKind.Integer, position, Integer: integer);
        error = null;
        return true;
    }

    /// <summary>A quoted string: its extent, then its escapes, then its value.</summary>
    private bool TryString(Position open, out Token token, [NotNullWhen(false)] out LoadError? error)
    {
        Bump();
        var value = new StringBuilder();
        Position? invalidEscape = null;
        while (true)
        {
            var position = CurrentPosition;
            var c = Peek(0);
            if (c == EndOfText)
            {
                token = default;
                error = new LoadError(
                    LoadErrorKind.UnterminatedString, open, "The text ends inside this string.");
                return false;
            }

            if (c == '"')
            {
                Bump();
                break;
            }

            if (c == '\\')
            {
                // A backslash takes the code point after it. If the text ends right after the
                // backslash, the next turn of the loop reports the unterminated string.
                Bump();
                var escaped = Peek(0);
                if (escaped is '"' or '\\')
                {
                    value.Append((char)escaped);
                    Bump();
                }
                else if (escaped != EndOfText)
                {
                    invalidEscape ??= position;
                    Bump();
                }

                continue;
            }

            // Copy the code point's own UTF-16 units, so an unpaired surrogate stays itself.
            value.Append(_text, _offsets[_index], _offsets[_index + 1] - _offsets[_index]);
            Bump();
        }

        if (invalidEscape is { } escapePosition)
        {
            token = default;
            error = new LoadError(
                LoadErrorKind.InvalidEscape,
                escapePosition,
                "Only '\\\"' and '\\\\' are escapes; write a line break as itself.");
            return false;
        }

        var text = value.ToString();
        if (Lexicon.IsBlank(text))
        {
            token = default;
            error = new LoadError(
                LoadErrorKind.BlankString, open, "A string must not be empty or whitespace only.");
            return false;
        }

        token = new Token(TokenKind.String, open, text);
        error = null;
        return true;
    }

    private LoadError UnexpectedCharacter(Position position)
    {
        // Name the code point by its own value; an unpaired surrogate is named as itself, not as
        // the U+FFFD it decodes to.
        var codePoint = IsLoneSurrogateAt(_index) ? _text[_offsets[_index]] : _runes[_index].Value;
        var shown = IsLoneSurrogateAt(_index) || Rune.IsControl(_runes[_index])
            ? string.Empty
            : $"'{_runes[_index]}' ";
        return new LoadError(
            LoadErrorKind.UnexpectedCharacter,
            position,
            $"Unexpected character {shown}(U+{codePoint:X4}).");
    }
}