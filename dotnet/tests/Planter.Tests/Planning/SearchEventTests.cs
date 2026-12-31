using System.Linq;

using Planter.Planning;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// The hand-written members of the event types: structural equality where a record holds arrays,
/// and the rule that a node has both a parent and a move or neither.
/// </summary>
public class SearchEventTests
{
    private static readonly Fact Selected = new("log", new Variable("log"));

    // Each call builds new arrays, so equality by array reference would fail.
    private static Fact[] Facts(params string[] functors) => [.. functors.Select(static functor => new Fact(functor))];

    private static Term[] Arguments(params string[] values) => [.. values.Select(static value => (Term)Constant.Of(value))];

    private static Regressed Move() => new(Selected, "Chop", Arguments("oak", "axe"), Facts("a", "b"));

    private static NodeCreated Created() => new(3, 1, Move(), Facts("p", "q"), 5, 2, 1);

    [Fact]
    public void Regressed_WithEqualContents_IsEqualAndHashesAlike()
    {
        Assert.Equal<SearchMove>(Move(), Move());
        Assert.True(Move() == Move());
        Assert.Equal(Move().GetHashCode(), Move().GetHashCode());
    }

    [Fact]
    public void Regressed_DifferingInAnyField_IsNotEqual()
    {
        Regressed[] others =
        [
            new(new Fact("log"), "Chop", Arguments("oak", "axe"), Facts("a", "b")),
            new(Selected, "Fell", Arguments("oak", "axe"), Facts("a", "b")),
            new(Selected, "Chop", Arguments("axe", "oak"), Facts("a", "b")),
            new(Selected, "Chop", Arguments("oak"), Facts("a", "b")),
            new(Selected, "Chop", Arguments("oak", "axe"), Facts("b", "a")),
            new(Selected, "Chop", Arguments("oak", "axe"), Facts("a")),
        ];

        Assert.All(others, static other => Assert.NotEqual<SearchMove>(Move(), other));
        Assert.False(Move().Equals(null));
    }

    [Fact]
    public void NodeCreated_WithEqualContents_IsEqualAndHashesAlike()
    {
        Assert.Equal<SearchEvent>(Created(), Created());
        Assert.True(Created() == Created());
        Assert.Equal(Created().GetHashCode(), Created().GetHashCode());

        var root = new NodeCreated(0, null, null, Facts("p"), 0, 1, 0);
        var sameRoot = new NodeCreated(0, null, null, Facts("p"), 0, 1, 0);
        Assert.Equal(root, sameRoot);
        Assert.Equal(root.GetHashCode(), sameRoot.GetHashCode());
    }

    [Fact]
    public void NodeCreated_DifferingInAnyField_IsNotEqual()
    {
        var otherMove = new Resolved(Selected, new GroundFact("log", Constant.Of("oak")));
        NodeCreated[] others =
        [
            new(4, 1, Move(), Facts("p", "q"), 5, 2, 1),
            new(3, 2, Move(), Facts("p", "q"), 5, 2, 1),
            new(3, 1, otherMove, Facts("p", "q"), 5, 2, 1),
            new(3, null, null, Facts("p", "q"), 5, 2, 1),
            new(3, 1, Move(), Facts("q", "p"), 5, 2, 1),
            new(3, 1, Move(), Facts("p"), 5, 2, 1),
            new(3, 1, Move(), Facts("p", "q"), 6, 2, 1),
            new(3, 1, Move(), Facts("p", "q"), 5, 3, 1),
            new(3, 1, Move(), Facts("p", "q"), 5, 2, 2),
        ];

        Assert.All(others, static other => Assert.NotEqual<SearchEvent>(Created(), other));
        Assert.False(Created().Equals(null));
    }

    [Fact]
    public void Constructors_CopyTheirLists()
    {
        var open = Facts("p", "q");
        var arguments = Arguments("oak", "axe");
        var supplied = Facts("a", "b");
        var created = new NodeCreated(3, 1, new Regressed(Selected, "Chop", arguments, supplied), open, 5, 2, 1);

        open[0] = supplied[0] = new Fact("changed");
        arguments[0] = Constant.Of("changed");

        Assert.Equal(Created(), created);
    }

    [Fact]
    public void NodeCreated_WithOnlyOneOfParentAndMove_Throws()
    {
        Assert.Throws<ArgumentException>("move", () => new NodeCreated(1, 0, null, Facts("p"), 0, 1, 0));
        Assert.Throws<ArgumentException>("move", () => new NodeCreated(1, null, Move(), Facts("p"), 0, 1, 0));
    }
}