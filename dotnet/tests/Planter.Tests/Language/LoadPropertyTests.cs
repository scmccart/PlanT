using System.Globalization;
using System.Text;

using Planter.Language;
using Planter.Numbers;

using Xunit;

namespace Planter.Tests.Language;

/// <summary>
/// Properties of loading over generated text: the domain-language spec's "Loading never throws",
/// and, for every text that loads, that its errors or its written form obey the design. The
/// generator is seeded, so a failure reproduces; each failure message quotes the offending text.
/// </summary>
public class LoadPropertyTests
{
    private const int Runs = 20000;

    // Grammar-ish fragments, chosen to reach every lexer and parser branch, including the edge
    // cases language.md calls out (a period after a number, `?-` versus `?name`, `:-`, `//`, a
    // byte order mark, CR LF, a non-BMP character, and lone surrogates).
    private static readonly string[] Fragments =
    [
        "operator", "cost", "needs", "adds", "drops", "limit", "limit 1 per ?x a(?x)", "limit 2 a(?x), x_1(?x)",
        "per", "true", "false", "?-", "?", "?x", "?cost", ":-", ":",
        "//", "/", "(", ")", "()", ",", ".", "-", "\"", "\\", "\\n", "\\\"", "\"a b\"", "\"\"", "\" \"",
        "0", "-0", "-0.0", "4", "4.", "4.5", "4.5.", "1E", "1e+", "1E-400", "1E309", "9223372036854775807",
        "+", "<", "<=", ">", ">=", "=", "?x-1", "?- a(?x), ?x < 4", "operator S needs a(?x), ?x>=1 adds a(?x -1+2.5)",
        "9223372036854775808", "-9223372036854775808", "2.5e-3", "007", "x1", "_a", "Chop", "mature", "oak3",
        " ", "  ", "\t", "\n", "\r\n", "\r", " ", " ", "﻿", "🌲", "é", "\uD800", "\uDC00", ";",
    ];

    private static readonly string[] Names = ["a", "b", "mature", "log", "hasAxe", "at", "Chop", "warm", "x_1"];

    private static readonly string[] KeyNames = ["?k", "?l"];

    [Fact]
    public void LoadingArbitraryText_NeverThrows_AndObeysTheErrorPolicies()
    {
        var random = new Random(20261113);
        var loaded = 0;
        var failed = 0;
        var limited = 0;
        var compared = 0;
        var computed = 0;

        for (var run = 0; run < Runs; run++)
        {
            var text = Generate(random);
            var result = default(Result<Document, LoadErrors>);
            var thrown = Record.Exception(() => result = DocumentLoader.Load(text));
            Assert.True(thrown is null, $"loading {Escape(text)} threw {thrown}");

            if (result.IsSuccess)
            {
                loaded++;
                limited += result.Value.Schemas.Limits.Count > 0 ? 1 : 0;
                compared += result.Value.Goals.Any(static goal => goal.Goal.Comparisons.Length > 0) ? 1 : 0;
                computed += result.Value.Schemas.Schemas.Any(
                    static schema => schema.AddList.Any(static effect => effect is ComputedFact)) ? 1 : 0;
                AssertWritesAndReloads(text, result.Value);
            }
            else
            {
                failed++;
                AssertWellFormed(text, result.Error);
            }
        }

        // The generator reaches both outcomes often enough for the properties to mean something.
        Assert.True(loaded > Runs / 20, $"only {loaded} of {Runs} generated texts loaded");
        Assert.True(failed > Runs / 20, $"only {failed} of {Runs} generated texts failed to load");
        Assert.True(limited > Runs / 50, $"only {limited} of {Runs} generated texts loaded with a limit");
        Assert.True(compared > Runs / 50, $"only {compared} of {Runs} generated texts loaded with a comparison in a goal");
        Assert.True(computed > Runs / 50, $"only {computed} of {Runs} generated texts loaded with a sum");
    }

    // A loaded document is always writable, and its canonical text loads back to it.
    private static void AssertWritesAndReloads(string text, Document document)
    {
        var written = DocumentWriter.Write(document);
        Assert.True(written.IsSuccess, $"{Escape(text)} loaded but did not write: {(written.IsSuccess ? "" : written.Error)}");

        var reloaded = DocumentLoader.Load(written.Value);
        Assert.True(reloaded.IsSuccess, $"{Escape(text)} wrote {Escape(written.Value)}, which did not load: {(reloaded.IsSuccess ? "" : reloaded.Error)}");
        Assert.True(reloaded.Value.Equals(document), $"{Escape(text)} wrote {Escape(written.Value)}, which loads to another document");
    }

    // A syntax failure holds exactly one error; a semantic failure holds at least one, sorted and
    // without repeats; every error is positioned inside the text and carries a message.
    private static void AssertWellFormed(string text, LoadErrors errors)
    {
        Assert.True(errors.Count >= 1, $"{Escape(text)} failed with no errors");
        if (errors.Phase == LoadPhase.Syntax)
        {
            Assert.True(errors.Count == 1, $"{Escape(text)} failed with {errors.Count} syntax errors: {errors}");
        }

        var lines = text.Count(static character => character == '\n') + 1;
        foreach (var error in errors)
        {
            Assert.True(error.Kind.Phase() == errors.Phase, $"{Escape(text)}: {error} in a {errors.Phase} failure");
            Assert.True(error.Line >= 1 && error.Line <= lines && error.Column >= 1, $"{Escape(text)}: {error} is outside the text");
            Assert.False(string.IsNullOrWhiteSpace(error.Message), $"{Escape(text)}: {error.Kind.Name()} has no message");
        }

        for (var index = 1; index < errors.Count; index++)
        {
            var (before, after) = (errors[index - 1], errors[index]);
            var order = before.Position.CompareTo(after.Position);
            Assert.True(
                order < 0 || (order == 0 && string.CompareOrdinal(before.Kind.Name(), after.Kind.Name()) < 0),
                $"{Escape(text)}: semantic errors out of order: {errors}");
        }
    }

    // Half the pieces are well-formed clauses, so many texts load; the rest are fragment soup.
    private static string Generate(Random random)
    {
        var text = new StringBuilder();
        var pieces = random.Next(0, 7);
        for (var piece = 0; piece < pieces; piece++)
        {
            if (random.Next(2) == 0)
            {
                text.Append(Clause(random)).Append(random.Next(3) == 0 ? " " : "\n");
            }
            else
            {
                var fragments = random.Next(1, 7);
                for (var fragment = 0; fragment < fragments; fragment++)
                {
                    text.Append(Fragment(random));
                }
            }
        }

        return text.ToString();
    }

    private static string Fragment(Random random)
    {
        switch (random.Next(10))
        {
            case 0:
                // Any code point at all, a lone surrogate included.
                var codePoint = random.Next(0, 0x110000);
                return codePoint is >= 0xD800 and <= 0xDFFF
                    ? ((char)codePoint).ToString()
                    : char.ConvertFromUtf32(codePoint);
            case 1:
                return Pick(random, Names);
            default:
                return Pick(random, Fragments);
        }
    }

    private static string Clause(Random random) => random.Next(7) switch
    {
        5 => $"?- n(?x), {Expression(random)}{Pick(random, ["<", " <= ", ">", " >="])}{Expression(random)}.",
        6 => $"operator {Pick(random, Names)} needs n(?x), {Expression(random)}>={Expression(random)} "
            + $"adds n({Expression(random)}, {Expression(random)}) drops n(?x).",
        0 => Fact(random, ground: true) + ".",
        1 => Operator(random),
        2 => (random.Next(2) == 0 ? "" : Pick(random, Names) + " ") + "?- " + Facts(random, random.Next(0, 3)) + ".",
        3 => Limit(random),
        _ => $"// {Pick(random, Fragments)}",
    };

    // One operand, or several with signs between them, with and without spaces.
    private static string Expression(Random random)
    {
        string[] operands = ["?x", "3", "-1", "4.5", "-0.0", "1E+17", "9223372036854775807"];
        var text = new StringBuilder(Pick(random, operands));
        for (var rest = random.Next(0, 3); rest > 0; rest--)
        {
            text.Append(Pick(random, ["+", "-", " + ", " - ", " -"])).Append(Pick(random, operands));
        }

        return text.ToString();
    }

    // Every pattern holds the whole key, and any other variable is one pattern's own, so the
    // limit registers.
    private static string Limit(Random random)
    {
        var count = Pick(random, ["1", "2", "007", "2147483647"]);
        var key = KeyNames.Take(random.Next(0, 3)).ToArray();
        var patterns = Enumerable.Range(0, random.Next(1, 4)).Select(index =>
        {
            var arguments = (random.Next(2) == 0 ? key.Reverse() : key)
                .Append(random.Next(2) == 0 ? $"?v{index}" : Term(random, ground: true));
            return $"{Pick(random, Names)}({string.Join(", ", arguments)})";
        });
        var per = key.Length == 0 ? "" : " per " + string.Join(", ", random.Next(2) == 0 ? key.Reverse() : key);
        return $"limit {count}{per} {string.Join(", ", patterns.ToList())}.";
    }

    private static string Operator(Random random)
    {
        // A parameter bound by `needs` and used by `adds`, so most operators register.
        var text = new StringBuilder($"operator {Pick(random, Names)}");
        var parameterized = random.Next(2) == 0;
        if (parameterized)
        {
            text.Append("(?p)");
        }

        if (random.Next(3) == 0)
        {
            text.Append(" cost ").Append(Pick(random, ["0", "-0", "1", "2.5", "4.", "1E+17", "-1E-400"]));
        }

        var bound = parameterized ? "needs at(?p)" : random.Next(2) == 0 ? "needs " + Facts(random, 1) : "";
        text.Append(' ').Append(bound);
        text.Append(" adds ").Append(parameterized ? "seen(?p)" : Facts(random, 1));
        if (random.Next(3) == 0)
        {
            text.Append(" drops ").Append(Facts(random, 1));
        }

        return text.Append('.').ToString();
    }

    private static string Facts(Random random, int count) =>
        string.Join(", ", Enumerable.Range(0, count).Select(_ => Fact(random, ground: false)));

    private static string Fact(Random random, bool ground)
    {
        var arguments = random.Next(0, 4);
        if (arguments == 0)
        {
            return Pick(random, Names);
        }

        var terms = Enumerable.Range(0, arguments).Select(_ => Term(random, ground));
        return $"{Pick(random, Names)}({string.Join(", ", terms)})";
    }

    private static string Term(Random random, bool ground) => random.Next(ground ? 7 : 8) switch
    {
        0 => Pick(random, Names),
        1 => Pick(random, ["\"Old Tom\"", "\"cost\"", "\"🌲\"", "\"a\\\"b\"", "\"line\\nbreak\"", "\"tab\tand\rreturn\"", "\"\uD800\""]),
        2 => random.NextInt64(long.MinValue, long.MaxValue).ToString(CultureInfo.InvariantCulture),
        3 => Pick(random, ["4.5", "-0.0", "1E-400", "1E+17", "2.5e-3", "0.1", "123456789.125"]),
        4 => random.NextDouble().ToString("R", CultureInfo.InvariantCulture),
        5 => random.Next(2) == 0 ? "true" : "false",
        6 => "\"" + Pick(random, Names) + "\"",
        _ => "?" + Pick(random, ["x", "tree", "p"]),
    };

    private static string Pick(Random random, string[] items) => items[random.Next(items.Length)];

    private static string Escape(string text)
    {
        var escaped = new StringBuilder("\"");
        foreach (var character in text)
        {
            escaped.Append(character is >= ' ' and <= '~' and not '"' and not '\\'
                ? character.ToString()
                : $"\\u{(int)character:X4}");
        }

        return escaped.Append('"').ToString();
    }
}