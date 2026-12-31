using System.Text;

using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Terms;

/// <summary>
/// The term model's symbol rules (<c>docs/designs/planner.md</c>, "Symbols", and the
/// <c>unification</c> spec): a functor, a variable name, or a string constant is never blank, and
/// a variable name never begins with <c>?</c>.
/// </summary>
public class SymbolTests
{
    /// <summary>
    /// planner.md's fixed list of the 25 code points with the Unicode White_Space property, restated
    /// here so the tests judge the code against the design, not against the code's own copy. The
    /// lexer's tests use it too.
    /// </summary>
    internal static IReadOnlyList<int> WhiteSpace { get; } =
    [
        0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x0020, 0x0085, 0x00A0, 0x1680,
        0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A,
        0x2028, 0x2029, 0x202F, 0x205F, 0x3000,
    ];

    /// <summary>Every public way to build a symbol, so each rule is checked for all of them.</summary>
    public static TheoryData<string> Kinds => ["functor", "ground functor", "variable", "string", "string via Of"];

    private static object Build(string kind, string value) => kind switch
    {
        "functor" => new Fact(value),
        "ground functor" => new GroundFact(value),
        "variable" => new Variable(value),
        "string" => new StringConstant(value),
        "string via Of" => Constant.Of(value),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of symbol."),
    };

    private static string Symbol(string kind, object built) => built switch
    {
        Fact fact => fact.Functor,
        Variable variable => variable.Name,
        StringConstant constant => constant.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of symbol."),
    };

    // --- Symbols are never blank ---------------------------------------------------------------

    [Fact]
    public void TheListHas25CodePoints_AllDistinct() =>
        Assert.Equal(25, WhiteSpace.Distinct().Count());

    [Fact]
    public void IsBlank_AgreesWithTheList_ForEveryCodePoint()
    {
        for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (Rune.IsValid(codePoint))
            {
                var text = char.ConvertFromUtf32(codePoint);
                Assert.True(
                    WhiteSpace.Contains(codePoint) == Symbols.IsBlank(text),
                    $"U+{codePoint:X4}: on the list {WhiteSpace.Contains(codePoint)}, blank {Symbols.IsBlank(text)}");
            }
        }
    }

    [Fact]
    public void IsBlank_IsTrueForEmpty_AndForAnyRunOfListedCodePoints()
    {
        Assert.True(Symbols.IsBlank(string.Empty));
        Assert.True(Symbols.IsBlank(null));
        Assert.True(Symbols.IsBlank(string.Concat(WhiteSpace.Select(char.ConvertFromUtf32))));
        Assert.False(Symbols.IsBlank(" \x00A0x\x3000"));

        // A lone surrogate is a code point off the list.
        Assert.False(Symbols.IsBlank("\uD800"));
        Assert.False(Symbols.IsBlank(" \uDC00 "));
    }

    [Fact]
    public void TheList_IsExactlyDotNetsWhiteSpace_OnThisRuntime()
    {
        // The rule is the fixed list, never the runtime's table. This shows the two agree on this
        // runtime, including U+001C to U+001F, which neither counts, so moving the functor and
        // variable-name checks off string.IsNullOrWhiteSpace changed no answer here.
        for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (Rune.IsValid(codePoint))
            {
                Assert.Equal(WhiteSpace.Contains(codePoint), Rune.IsWhiteSpace(new Rune(codePoint)));
            }
        }

        for (var unit = 0; unit <= 0xFFFF; unit++)
        {
            Assert.Equal(WhiteSpace.Contains(unit), char.IsWhiteSpace((char)unit));
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void AnEmptySymbol_FailsConstruction(string kind)
    {
        var exception = Assert.Throws<ArgumentException>(() => Build(kind, string.Empty));

        Assert.Contains("empty", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void AWhitespaceOnlySymbol_FailsConstruction(string kind)
    {
        foreach (var value in new[] { " ", "   ", "\t", "\n", "\r\n", " \t\r\n " })
        {
            Assert.Throws<ArgumentException>(() => Build(kind, value));
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ANoBreakSpace_FailsConstruction(string kind) =>
        Assert.Throws<ArgumentException>(() => Build(kind, "\x00A0"));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryCodePointOnTheList_FailsConstruction(string kind)
    {
        foreach (var codePoint in WhiteSpace)
        {
            Assert.Throws<ArgumentException>(() => Build(kind, char.ConvertFromUtf32(codePoint)));
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void U001C_IsNotWhiteSpace_SoItBuildsASymbol(string kind)
    {
        Assert.Equal("\u001C", Symbol(kind, Build(kind, "\u001C")));

        // U+001D to U+001F, the zero width space, and the Mongolian vowel separator are not on the
        // list either.
        foreach (var value in new[] { "\x001D", "\x001E", "\x001F", "\x200B", "\x180E", "\xFEFF" })
        {
            Assert.Equal(value, Symbol(kind, Build(kind, value)));
        }
    }

    [Fact]
    public void WhitespaceBesideOtherText_IsKeptExactlyAsGiven()
    {
        Assert.Equal("Old Tom", new StringConstant("Old Tom").Value);
        Assert.Equal("  Old Tom  ", new StringConstant("  Old Tom  ").Value);
        Assert.Equal("\tx\n", Constant.Of("\tx\n").Value);
        Assert.Equal(" has axe ", new Fact(" has axe ").Functor);
        Assert.Equal(" tree", new Variable(" tree").Name);
    }

    // --- A variable name does not begin with the variable marker -------------------------------

    [Fact]
    public void AVariableNameWithALeadingMarker_FailsConstruction_NamingTheLeadingMarker()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Variable("?tree"));

        Assert.Equal("name", exception.ParamName);
        Assert.Contains("leading '?'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("?tree", exception.Message, StringComparison.Ordinal);

        // Told apart from the blank-symbol failure.
        var blank = Assert.Throws<ArgumentException>(() => new Variable(" "));
        Assert.DoesNotContain("'?'", blank.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("empty", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("?")]
    [InlineData("??tree")]
    [InlineData("? ")]
    public void AnyNameWhoseFirstCodePointIsTheMarker_FailsConstruction(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Variable(name));

        Assert.Contains("leading '?'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AVariableNameWithoutTheMarker_BuildsAndRendersWithIt()
    {
        var tree = new Variable("tree");

        Assert.Equal("tree", tree.Name);
        Assert.Equal("?tree", tree.ToString());
    }

    [Theory]
    [InlineData("is?done")]
    [InlineData("done?")]
    [InlineData(" ?x")]
    public void AMarkerInsideAName_IsAllowed(string name) =>
        Assert.Equal(name, new Variable(name).Name);

    [Fact]
    public void RenamedCopies_AreUnaffected()
    {
        var tree = new Variable("tree");
        var mature = new Fact("mature", tree);

        var renamed = Renaming.CreateFresh().Apply(mature);

        var fresh = Assert.IsType<Variable>(renamed.Arguments[0]);
        Assert.NotEqual(tree, fresh);
        Assert.Equal("tree", fresh.Name);
        Assert.NotEqual(0, fresh.Generation);
        Assert.False(fresh.Name.StartsWith('?'));
        Assert.Equal($"?tree#{fresh.Generation}", fresh.ToString());

        // A renamed copy can be renamed again.
        var again = Renaming.CreateFresh().Rename(fresh);
        Assert.Equal("tree", again.Name);
        Assert.NotEqual(fresh.Generation, again.Generation);
    }
}