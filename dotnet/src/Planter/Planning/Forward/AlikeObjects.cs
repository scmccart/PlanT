using System.Linq;

using Planter.Terms;

namespace Planter.Planning.Forward;

// Interchangeable objects (design "Forward Progression", "Interchangeable objects"): objects that
// differ in name only, so that a step on one of them stands for the same step on the others. A
// member is numbered across all groups.
internal sealed class AlikeObjects
{
    // Stands for the member itself in a fact that names it. No constant has either number.
    private const int Blank = -1;

    // Stands for any other candidate, in a signature.
    private const int Other = -2;

    // Each group's members, in the canonical order of constants.
    private readonly (int First, int End)[] _groups;

    // The number of each member, by its constant.
    private readonly Dictionary<int, int> _memberOf;

    // A number for each fact with a member blanked out everywhere it occurs.
    private readonly Dictionary<int[], int> _blanked = new(IntArrayComparer.Instance);

    // For each fact that was listed, the members it names. With each comes the number of the fact
    // with that member blanked out: two members' numbers are equal exactly when the blanked facts
    // are.
    private readonly List<(int Member, int Blanked)[]> _mentions = [];

    private AlikeObjects((int First, int End)[] groups, Dictionary<int, int> memberOf)
    {
        _groups = groups;
        _memberOf = memberOf;
    }

    // No groups.
    public static AlikeObjects None() => new([], []);

    // Finds the groups. priced lists the constants that a cost function is given. numeric says
    // whether anything compares or computes numbers, so that no number is like another.
    public static Result<AlikeObjects, PlanningFailureKind> Detect(
        FactTable facts,
        Operator[] operators,
        Pattern[] goal,
        IEnumerable<int> priced,
        bool numeric,
        Planner.SearchBounds bounds)
    {
        var candidate = new bool[facts.Constants.Count];
        for (var fact = 0; fact < facts.StartCount; fact++)
        {
            foreach (var constant in facts.ArgsOf(fact))
            {
                candidate[constant] = !(numeric && facts.Constants[constant] is LongConstant or DoubleConstant);
            }
        }

        var inGoal = goal.SelectMany(static pattern => pattern.Args).Where(static arg => arg >= 0);
        foreach (var constant in operators.SelectMany(static op => op.Named).Concat(inGoal).Concat(priced))
        {
            candidate[constant] = false;
        }

        var grouped = Group(facts, candidate, bounds);
        if (!grouped.IsSuccess)
        {
            return Result.Failure<AlikeObjects, PlanningFailureKind>(grouped.Error);
        }

        var memberOf = new Dictionary<int, int>();
        var ranges = new List<(int First, int End)>();
        foreach (var group in grouped.Value)
        {
            var first = memberOf.Count;
            foreach (var constant in group)
            {
                memberOf.Add(constant, memberOf.Count);
            }

            ranges.Add((first, memberOf.Count));
        }

        return Result.Success<AlikeObjects, PlanningFailureKind>(new AlikeObjects([.. ranges], memberOf));
    }

    // The member among a step's values, when they hold exactly one distinct member.
    public int? MemberOf(ReadOnlySpan<int> values)
    {
        int? only = null;
        foreach (var value in values)
        {
            if (_memberOf.TryGetValue(value, out var member))
            {
                if (only is int known && known != member)
                {
                    return null;
                }

                only = member;
            }
        }

        return only;
    }

    // Takes in the next fact of the search. Facts are listed in the order of their numbers there.
    public void List(int functor, ReadOnlySpan<int> args)
    {
        if (_memberOf.Count == 0)
        {
            _mentions.Add([]);
            return;
        }

        var found = new List<(int Member, int Blanked)>();
        foreach (var constant in args)
        {
            if (!_memberOf.TryGetValue(constant, out var member) || found.Exists(f => f.Member == member))
            {
                continue;
            }

            int[] key = [functor, .. args];
            for (var position = 1; position < key.Length; position++)
            {
                if (key[position] == constant)
                {
                    key[position] = Blank;
                }
            }

            if (!_blanked.TryGetValue(key, out var number))
            {
                number = _blanked.Count;
                _blanked.Add(key, number);
            }

            found.Add((member, number));
        }

        _mentions.Add([.. found]);
    }

    // Which members a step may name in this state: each group's first member in every situation. A
    // member's situation is the set of changeable facts of the state that name it, with the member
    // blanked out.
    public bool[] FirstInSituation(int[] state)
    {
        var first = new bool[_memberOf.Count];
        if (_memberOf.Count == 0)
        {
            return first;
        }

        var situations = new List<int>[_memberOf.Count];
        for (var member = 0; member < situations.Length; member++)
        {
            situations[member] = [];
        }

        foreach (var fact in state)
        {
            foreach (var (member, blanked) in _mentions[fact])
            {
                situations[member].Add(blanked);
            }
        }

        var seen = new HashSet<int[]>(IntArrayComparer.Instance);
        foreach (var (start, end) in _groups)
        {
            seen.Clear();
            for (var member = start; member < end; member++)
            {
                situations[member].Sort();
                first[member] = seen.Add([.. situations[member]]);
            }
        }

        return first;
    }

    // Groups of two or more candidates that are alike, each in the canonical order of constants.
    // Being alike carries over from pair to pair, so a candidate is compared with one member of a
    // group.
    private static Result<List<List<int>>, PlanningFailureKind> Group(
        FactTable facts, bool[] candidate, Planner.SearchBounds bounds)
    {
        var namedIn = new List<int>[candidate.Length];
        for (var constant = 0; constant < namedIn.Length; constant++)
        {
            namedIn[constant] = [];
        }

        for (var fact = 0; fact < facts.StartCount; fact++)
        {
            foreach (var constant in facts.ArgsOf(fact))
            {
                var list = namedIn[constant];
                if (candidate[constant] && (list.Count == 0 || list[^1] != fact))
                {
                    list.Add(fact);
                }
            }
        }

        var candidates = Enumerable.Range(0, candidate.Length).Where(c => candidate[c]).ToList();
        candidates.Sort((a, b) => ConditionOrder.CompareConstants(facts.Constants[a], facts.Constants[b]));

        var groups = new List<List<int>>();

        // Two alike candidates have equal signatures, so only the groups with a candidate's own
        // signature are worth comparing it with.
        var bySignature = new Dictionary<int[], List<int>>(IntArrayComparer.Instance);
        foreach (var constant in candidates)
        {
            if (bounds.CheckCandidate() is PlanningFailureKind stop)
            {
                return Result.Failure<List<List<int>>, PlanningFailureKind>(stop);
            }

            var parts = namedIn[constant]
                .Select(fact =>
                {
                    var part = (int[])facts.Fact(fact).Clone();
                    for (var position = 1; position < part.Length; position++)
                    {
                        var other = part[position];
                        part[position] = other == constant ? Blank : candidate[other] ? Other : other;
                    }

                    return part;
                })
                .ToList();
            parts.Sort(static (a, b) => a.AsSpan().SequenceCompareTo(b));

            // A functor's number fixes its arity, so the parts laid end to end stay apart.
            int[] signature = [.. parts.SelectMany(static part => part)];
            if (!bySignature.TryGetValue(signature, out var similar))
            {
                similar = [];
                bySignature.Add(signature, similar);
            }

            var known = similar.FindIndex(group => AreAlike(facts, namedIn, groups[group][0], constant));
            if (known >= 0)
            {
                groups[similar[known]].Add(constant);
            }
            else
            {
                similar.Add(groups.Count);
                groups.Add([constant]);
            }
        }

        groups.RemoveAll(static group => group.Count < 2);
        return Result.Success<List<List<int>>, PlanningFailureKind>(groups);
    }

    // Whether swapping the two in every start fact gives the same set of facts. A swap undoes
    // itself, so it is enough that every fact it changes becomes a start fact.
    private static bool AreAlike(FactTable facts, List<int>[] namedIn, int a, int b)
    {
        foreach (var fact in namedIn[a].Concat(namedIn[b]))
        {
            var swapped = (int[])facts.Fact(fact).Clone();
            for (var position = 1; position < swapped.Length; position++)
            {
                var constant = swapped[position];
                swapped[position] = constant == a ? b : constant == b ? a : constant;
            }

            if (!facts.IsStartFact(swapped))
            {
                return false;
            }
        }

        return true;
    }
}