using System.Globalization;
using System.Text;

using Planter.Language;

using Xunit;

namespace Planter.Tests.Language;

/// <summary>
/// The lexer against docs/designs/language.md, "Lexical Rules" — the same cases as the Rust
/// lexer's spike tests (domain-language task 2.2): the period-versus-decimal rule, exponents, a
/// number running into a name, <c>?-</c> versus <c>?name</c>, <c>:-</c>, <c>//</c>, the leading
/// U+FEFF, and code-point columns, plus the .NET-only rule that an unpaired UTF-16 surrogate is
/// one code point.
/// </summary>
/// <remarks>
/// Tokens are compared as short strings (<c>Identifier:f</c>, <c>Integer:4</c>, <c>Period</c>, ...)
/// because the lexer's token types are internal and cannot appear in a public test signature.
/// </remarks>
public class LexerTests
{
    // --- Helpers -------------------------------------------------------------------------------

    private static string Render(Token token) => token.Kind switch
    {
        TokenKind.Identifier => $"Identifier:{token.Text}",
        TokenKind.Keyword => $"Keyword:{Lexicon.Word(token.Keyword)}",
        TokenKind.Variable => $"Variable:{token.Text}",
        TokenKind.Integer => $"Integer:{token.Integer.ToString(CultureInfo.InvariantCulture)}",
        TokenKind.Double => $"Double:{(token.Double == 0 ? "0" : token.Double.ToString("R", CultureInfo.InvariantCulture))}",
        TokenKind.String => $"String:{token.Text}",
        TokenKind.Sign => $"Sign:{Lexicon.Symbol(token.Sign)}",
        TokenKind.Relation => $"Relation:{Lexicon.Symbol(token.Relation)}",
        _ => token.Kind.ToString(),
    };

    /// <summary>Every token of <paramref name="text"/> up to and including End, with positions, or the first lexical error.</summary>
    private static (List<(string Token, int Line, int Column)>? Tokens, LoadError? Error) Lex(string text)
    {
        var lexer = new Lexer(text);
        var tokens = new List<(string, int, int)>();
        while (true)
        {
            if (!lexer.TryNext(out var token, out var error))
            {
                return (null, error);
            }

            tokens.Add((Render(token), token.Position.Line, token.Position.Column));
            if (token.Kind == TokenKind.End)
            {
                return (tokens, null);
            }
        }
    }

    private static string[] Kinds(string text)
    {
        var (tokens, error) = Lex(text);
        Assert.True(tokens is not null, $"'{text}' failed to lex: {error}");
        return [.. tokens.Select(static token => token.Token)];
    }

    private static (LoadErrorKind Kind, int Line, int Column) Error(string text)
    {
        var (tokens, error) = Lex(text);
        Assert.True(error is not null, $"'{text}' lexed without error: {string.Join(", ", tokens ?? [])}");
        return (error.Kind, error.Line, error.Column);
    }

    // --- Relations and signs -------------------------------------------------------------------

    [Fact]
    public void Relations_AreTheLongestMatch_WhereverTheyStand()
    {
        Assert.Equal(
            ["Relation:<", "Relation:<=", "Relation:>", "Relation:>=", "Variable:x", "Relation:<=", "Integer:-1", "End"],
            Kinds("< <= > >= ?x<=-1"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("="));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("< ="));
    }

    [Fact]
    public void PlusAndMinus_AreSignsOnlyInTheTokenAfterAnOperand()
    {
        Assert.Equal(["Variable:x", "Integer:-1", "End"], Kinds("?x -1"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 4), Error("?x + 1"));

        var lexer = new Lexer("?x // why\n -1 -2");
        string Next() => lexer.TryNext(out var token, out var error) ? Render(token) : error.Kind.Name();
        Assert.Equal("Variable:x", Next());
        lexer.ReadOperand();
        Assert.Equal("Sign:-", Next());
        Assert.Equal("Integer:1", Next());
        Assert.Equal("Integer:-2", Next());
        Assert.Equal("End", Next());
    }

    // --- The period-versus-decimal rule --------------------------------------------------------

    [Fact]
    public void APeriodAfterAnIntegerCost_EndsTheClause() =>
        Assert.Equal(["Keyword:cost", "Integer:4", "Period", "End"], Kinds("cost 4."));

    [Fact]
    public void APeriodAfterADecimalCost_EndsTheClause() =>
        Assert.Equal(["Keyword:cost", "Double:4.5", "Period", "End"], Kinds("cost 4.5."));

    [Fact]
    public void TwoClauses_NeedNoWhitespaceAfterAPeriod() =>
        Assert.Equal(
            [
                "Identifier:f", "LeftParen", "Integer:1", "RightParen", "Period",
                "Identifier:g", "LeftParen", "Integer:2", "RightParen", "Period", "End",
            ],
            Kinds("f(1).g(2)."));

    [Fact]
    public void APeriodNotFollowedByADigit_EndsTheNumber_EvenBeforeAnExponent() =>
        Assert.Equal(["Integer:1", "Period", "Identifier:e5", "End"], Kinds("1.e5"));

    [Fact]
    public void APeriod_NeverStartsANumber() =>
        Assert.Equal(["Period", "Integer:5", "End"], Kinds(".5"));

    [Fact]
    public void OnlyOneFraction_IsTaken() =>
        Assert.Equal(["Double:4.5", "Period", "Integer:6", "End"], Kinds("4.5.6"));

    // --- Exponents ---------------------------------------------------------------------------

    [Theory]
    [InlineData("1E5", "Double:100000")]
    [InlineData("1e5", "Double:100000")]
    [InlineData("1E+17", "Double:1E+17")]
    [InlineData("2.5e-3", "Double:0.0025")]
    [InlineData("-1E-5", "Double:-1E-05")]
    public void ACompleteExponent_InEitherCaseAndWithEitherSign_MakesADouble(string text, string expected) =>
        Assert.Equal([expected, "End"], Kinds(text));

    [Theory]
    [InlineData("2E")]
    [InlineData("2E+")]
    [InlineData("2e-x")]
    public void AnIncompleteExponent_IsNotTaken_AndThenRunsIntoAName(string text) =>
        Assert.Equal((LoadErrorKind.MalformedNumber, 1, 1), Error(text));

    // --- A number may not run into a name ------------------------------------------------------

    [Theory]
    [InlineData("count(logs, 3rd)", 13)]
    [InlineData("x -3rd", 3)]
    [InlineData("3_", 1)]
    [InlineData("4.5x", 1)]
    [InlineData("1E5e", 1)]
    public void ANumberRunningIntoALetterOrUnderscore_IsMalformedAtItsFirstCodePoint(string text, int column) =>
        Assert.Equal((LoadErrorKind.MalformedNumber, 1, column), Error(text));

    [Fact]
    public void ANumber_MayBeFollowedDirectlyByPunctuation()
    {
        Assert.Equal(["Integer:3", "RightParen", "End"], Kinds("3)"));
        Assert.Equal(["Integer:3", "Comma", "End"], Kinds("3,"));
    }

    // --- Number typing -------------------------------------------------------------------------

    [Fact]
    public void Integers_Are64Bit_WithLeadingZerosAndSign()
    {
        Assert.Equal(["Integer:7", "End"], Kinds("007"));
        Assert.Equal(["Integer:0", "End"], Kinds("-0"));
        Assert.Equal(
            ["Integer:-9223372036854775808", "Integer:9223372036854775807", "End"],
            Kinds("-9223372036854775808 9223372036854775807"));
    }

    [Fact]
    public void AnIntegerOutside64SignedBits_IsOutOfRangeAtItsFirstCodePoint()
    {
        Assert.Equal((LoadErrorKind.IntegerOutOfRange, 1, 1), Error("9223372036854775808"));
        Assert.Equal((LoadErrorKind.IntegerOutOfRange, 1, 3), Error("x -9223372036854775809"));
    }

    [Fact]
    public void ADoubleConvertingToAnInfinity_IsOutOfRange()
    {
        Assert.Equal((LoadErrorKind.NumberOutOfRange, 1, 1), Error("1E309"));
        Assert.Equal((LoadErrorKind.NumberOutOfRange, 1, 3), Error("x -1E309"));
    }

    [Fact]
    public void ADoubleUnderflowingToZero_IsNotAnError()
    {
        Assert.Equal(["Double:0", "End"], Kinds("1E-400"));
        Assert.Equal(["Double:0", "End"], Kinds("-1E-400"));
        Assert.Equal(["Double:0", "End"], Kinds("-0.0"));
    }

    [Fact]
    public void Doubles_RoundToNearest()
    {
        Assert.Equal(["Double:0.1", "End"], Kinds("0.1"));
        Assert.Equal(["Double:1.7976931348623157E+308", "End"], Kinds("1.7976931348623157E+308"));
        Assert.Equal(["Double:5E-324", "End"], Kinds("5E-324"));
    }

    // --- `-`, `?`, `:`, `/` ----------------------------------------------------------------------

    [Theory]
    [InlineData("-x")]
    [InlineData("- 1")]
    [InlineData("-")]
    public void AMinus_MustStartANumber(string text) =>
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error(text));

    [Fact]
    public void AQuestionMark_IsTheQueryTokenOrAVariable()
    {
        Assert.Equal(["Query", "End"], Kinds("?-"));
        Assert.Equal(["Query", "Identifier:x", "End"], Kinds("?-x"));
        Assert.Equal(["Variable:tree", "End"], Kinds("?tree"));
        Assert.Equal(["Variable:the_log2", "End"], Kinds("?the_log2"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("? x"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("?_x"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("?1"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("?"));
    }

    [Fact]
    public void ColonMinus_IsRulesNotSupportedAtTheColon()
    {
        Assert.Equal((LoadErrorKind.RulesNotSupported, 1, 13), Error("canChop(?t) :- mature(?t)"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error(":x"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error(":"));
    }

    [Fact]
    public void TwoSlashesBeginAComment_AndOneIsUnexpected()
    {
        Assert.Equal(["Identifier:a", "Identifier:c", "End"], Kinds("a // b ; :- \"\nc"));
        Assert.Equal(["Identifier:a", "End"], Kinds("a // last comment, no line feed"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("a / b"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("/"));
    }

    // --- Identifiers and reserved words --------------------------------------------------------

    [Fact]
    public void Identifiers_AreAscii_AndEndAtTheFirstOtherCodePoint()
    {
        Assert.Equal(
            ["Identifier:fire_wood", "Identifier:log_1", "Identifier:X9", "End"],
            Kinds("fire_wood log_1 X9"));

        // `café`: the identifier is `caf`, and `é` is then an unexpected character.
        var lexer = new Lexer("café");
        Assert.True(lexer.TryNext(out var token, out _));
        Assert.Equal("Identifier:caf", Render(token));
        Assert.False(lexer.TryNext(out _, out var error));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 4), (error.Kind, error.Line, error.Column));
    }

    [Theory]
    [InlineData("_x")]
    [InlineData("é")]
    [InlineData(";")]
    public void AnUnderscoreOrNonAsciiLetter_CannotBeginAToken(string text) =>
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error(text));

    [Fact]
    public void ReservedWords_MatchExactlyAndCaseSensitively()
    {
        Assert.Equal(
            [
                "Keyword:operator", "Keyword:cost", "Keyword:needs", "Keyword:adds",
                "Keyword:drops", "Keyword:limit", "Keyword:per", "Keyword:true", "Keyword:false", "End",
            ],
            Kinds("operator cost needs adds drops limit per true false"));
        Assert.Equal(
            ["Identifier:Cost", "Identifier:costs", "Identifier:TRUE", "Identifier:operators", "End"],
            Kinds("Cost costs TRUE operators"));
    }

    [Fact]
    public void AVariableNamedByAReservedWord_IsReservedWordAtTheQuestionMark()
    {
        Assert.Equal((LoadErrorKind.ReservedWord, 1, 3), Error("f(?cost)"));
        Assert.Equal((LoadErrorKind.ReservedWord, 1, 1), Error("?true"));
        Assert.Equal(["Variable:costs", "End"], Kinds("?costs"));
    }

    // --- Whitespace ----------------------------------------------------------------------------

    [Fact]
    public void Whitespace_IsSpaceTabCarriageReturnAndLineFeedOnly()
    {
        Assert.Equal(["Identifier:a", "End"], Kinds(" \t\r\n a"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 2), Error("a\u00A0b"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 2), Error("a\u000Cb"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 2), Error("a\u000Bb"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 2), Error("a\u2003b"));
    }

    // --- Positions -----------------------------------------------------------------------------

    [Fact]
    public void AToken_IsPositionedAtItsFirstCodePoint()
    {
        var (tokens, _) = Lex("at( agent ,\n  camp )");
        Assert.Equal(
            [
                ("Identifier:at", 1, 1),
                ("LeftParen", 1, 3),
                ("Identifier:agent", 1, 5),
                ("Comma", 1, 11),
                ("Identifier:camp", 2, 3),
                ("RightParen", 2, 8),
                ("End", 2, 9),
            ],
            tokens);
    }

    [Fact]
    public void Columns_CountCodePoints_SoANonBmpCharacterIsOneColumn()
    {
        // U+1F332 is one code point, two UTF-16 units, and four UTF-8 bytes.
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 16), Error("label(tree, \"🌲\"; x)"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 5), Error("\"é\" ;"));
    }

    [Fact]
    public void AnUnpairedSurrogate_IsOneCodePoint()
    {
        // .NET strings can hold an unpaired surrogate; it counts as one code point, outside a
        // string it is an unexpected character, and inside one it is kept as itself.
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("a \uD800 b"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 5), Error("\"\uDC00\" ;"));
        Assert.Equal(["String:x\uD800", "End"], Kinds("\"x\uD800\""));
    }

    [Fact]
    public void ACarriageReturn_IsOneColumn_AndNeverALineBreak()
    {
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 3, 3), Error("a\r\nb\r\nc\r;"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("a\r;"));
    }

    [Fact]
    public void ATab_IsOneColumn() =>
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("\t\t;"));

    [Fact]
    public void ASingleLeadingBom_IsSkipped_AndOccupiesNoColumn()
    {
        Assert.Equal([("Identifier:a", 1, 1), ("End", 1, 2)], Lex("\uFEFFa").Tokens);
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 9), Error("\uFEFFat(agent; camp)"));
        Assert.Equal([("End", 1, 1)], Lex("\uFEFF").Tokens);
    }

    [Fact]
    public void ABomAnywhereElse_IsAnUnexpectedCharacter()
    {
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 1), Error("\uFEFF\uFEFFa"));
        Assert.Equal((LoadErrorKind.UnexpectedCharacter, 1, 3), Error("a \uFEFF"));

        // Inside a string or a comment it is an ordinary code point.
        Assert.Equal(["String:\uFEFFx", "End"], Kinds("\"\uFEFFx\""));
        Assert.Equal(["Identifier:a", "End"], Kinds("// \uFEFF\na"));
    }

    [Fact]
    public void TheEndOfTheText_IsWhereTheNextCodePointWouldBe()
    {
        Assert.Equal([("End", 1, 1)], Lex(string.Empty).Tokens);
        Assert.Equal([("Identifier:a", 1, 1), ("End", 2, 1)], Lex("a\n").Tokens);
        Assert.Equal([("Identifier:ab", 1, 1), ("End", 1, 3)], Lex("ab").Tokens);
        Assert.Equal([("Identifier:a", 1, 1), ("End", 2, 1)], Lex("a\r\n").Tokens);
    }

    [Fact]
    public void AfterTheEnd_EveryCallReturnsEnd()
    {
        var lexer = new Lexer("a");
        Assert.True(lexer.TryNext(out _, out _));
        Assert.True(lexer.TryNext(out var first, out _));
        Assert.True(lexer.TryNext(out var second, out _));
        Assert.Equal(TokenKind.End, first.Kind);
        Assert.Equal(first, second);
    }

    // --- Strings -------------------------------------------------------------------------------

    [Fact]
    public void AString_TakesItsTextAsItStands_ExceptThreeEscapes()
    {
        Assert.Equal(["String:Old Tom", "End"], Kinds("\"Old Tom\""));
        Assert.Equal(["String:say \"hi\" \\ bye", "End"], Kinds("\"say \\\"hi\\\" \\\\ bye\""));
        Assert.Equal(["String:C:\\plant\\", "End"], Kinds("\"C:\\\\plant\\\\\""));
        Assert.Equal(["String:Keep out.\nNo chopping.", "End"], Kinds("\"Keep out.\\nNo chopping.\""));
        Assert.Equal(["String:\\n is a line feed", "End"], Kinds("\"\\\\n is a line feed\""));
        Assert.Equal(["String:// not a comment, ?x :- f(g).", "End"], Kinds("\"// not a comment, ?x :- f(g).\""));
        Assert.Equal(["String:0042", "End"], Kinds("\"0042\""));
    }

    [Fact]
    public void AString_KeepsARawTabAndCarriageReturn() =>
        Assert.Equal(
            [("String:tab\there\rand", 1, 1), ("Identifier:x", 1, 16), ("End", 1, 17)],
            Lex("\"tab\there\rand\" x").Tokens);

    [Fact]
    public void AnUnknownEscape_IsInvalidAtTheBackslash()
    {
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 21), Error("note(sign, \"Keep out\\tNo chopping\")"));
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 2), Error("\"\\t\""));
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 2), Error("\"\\r\""));
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 2), Error("\"\\N\""));
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 2), Error("\"\\\r\""));

        // The first invalid escape is reported.
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 11), Error("\"ok \\\\ \\n \\a \\b\""));
    }

    [Fact]
    public void AnUnterminatedString_IsPositionedAtItsOpeningQuote()
    {
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 3), Error("x \"Old Tom)."));

        // An escaped quote never closes the string.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"abc\\\""));

        // A backslash at the very end has no code point to pair with.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"abc\\"));

        // The extent is checked before the escapes.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"bad \\t escape"));
    }

    [Fact]
    public void ALineFeed_EndsAString_AsTheEndOfTheTextDoes()
    {
        // A string closes on the line it opens on, even when a quote follows on a later line.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 3), Error("x \"Keep out.\nNo.\" x"));
        Assert.Equal((LoadErrorKind.UnterminatedString, 2, 3), Error("a.\nb \"\n\""));

        // A carriage return does not end it, so CRLF line endings are caught at the line feed.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"Keep out.\r\nNo.\""));

        // A backslash just before the line feed does not take it.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"Keep out.\\\nNo.\""));

        // The extent is decided before the escapes: a bad escape on the line is not reported.
        Assert.Equal((LoadErrorKind.UnterminatedString, 1, 1), Error("\"bad \\t escape\n\""));
    }

    [Fact]
    public void ABlankString_IsPositionedAtItsOpeningQuote()
    {
        Assert.Equal((LoadErrorKind.BlankString, 1, 3), Error("x \"\""));
        Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error("\" \t\r \""));
        Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error("\"\r\""));

        // Blankness is checked after the escapes are read, so an escaped line feed is blank.
        Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error("\"\\n\""));
        Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error("\" \\n \""));

        // Escapes are checked before blankness.
        Assert.Equal((LoadErrorKind.InvalidEscape, 1, 3), Error("\" \\t \""));
    }

    [Fact]
    public void EveryCodePointOnTheBlankList_MakesABlankString()
    {
        // docs/designs/planner.md, Symbols: a fixed list, the term model's blank rule, and not the
        // runtime's Unicode table. A line feed reaches a value only through its escape.
        Assert.Equal(25, Terms.SymbolTests.WhiteSpace.Count);
        foreach (var codePoint in Terms.SymbolTests.WhiteSpace)
        {
            var written = codePoint == '\n' ? "\\n" : char.ConvertFromUtf32(codePoint);
            Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error($"\"{written}\""));
        }

        Assert.Equal((LoadErrorKind.BlankString, 1, 1), Error("\"\u00A0 \u3000\t\""));
    }

    [Fact]
    public void CodePointsOffTheBlankList_AreNotBlank()
    {
        // Zero width space, the Mongolian vowel separator (White_Space before Unicode 6.3), and
        // the byte order mark look blank but are not on the list.
        Assert.Equal(["String:\u200B", "End"], Kinds("\"\u200B\""));
        Assert.Equal(["String:\u180E", "End"], Kinds("\"\u180E\""));
        Assert.Equal(["String:\uFEFF", "End"], Kinds("\"\uFEFF\""));
    }

    [Fact]
    public void ControlCharactersOffTheBlankList_AreNotBlank()
    {
        // U+001C to U+001F do not have the White_Space property.
        Assert.Equal(["String:\x001C", "End"], Kinds("\"\x001C\""));
        Assert.Equal(["String:\x001C\x001D\x001E\x001F", "End"], Kinds("\"\x001C\x001D\x001E\x001F\""));
    }

    [Fact]
    public void NonAsciiTextInAString_IsTakenAsItStands() =>
        Assert.Equal(["String:café 🌲", "End"], Kinds("\"café 🌲\""));
}