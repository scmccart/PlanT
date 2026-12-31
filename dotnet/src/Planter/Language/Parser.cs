using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

using Planter.Numbers;
using Planter.Operators;
using Planter.Terms;

namespace Planter.Language;

/// <summary>A limit clause's limit and the position of its word <c>limit</c>, where registration errors point.</summary>
internal sealed record LimitClause(Limit Limit, Position Position);

/// <summary>An operator clause's schema and the position of its name, where registration errors point.</summary>
internal sealed record OperatorClause(OperatorSchema Schema, Position NamePosition);

/// <summary>
/// A goal clause, and the position of its name, or of its <c>?-</c> when it is anonymous. Whether a
/// condition binds every variable of the comparisons is for the semantic phase to check.
/// </summary>
internal sealed record GoalClause(
    string? Name,
    IReadOnlyList<Fact> Conditions,
    IReadOnlyList<Comparison> Comparisons,
    Position Position);

/// <summary>Everything a syntactically valid text holds, in clause order.</summary>
internal sealed record ParsedText(
    ImmutableArray<GroundFact> Facts,
    ImmutableArray<LimitClause> Limits,
    ImmutableArray<OperatorClause> Operators,
    ImmutableArray<GoalClause> Goals);

/// <summary>
/// The syntax phase: a recursive-descent parser with one token of lookahead over the on-demand
/// <see cref="Lexer"/>.
/// </summary>
/// <remarks>
/// The first error ends the parse with that single error; there is no recovery. Each rule is the
/// table in <c>docs/designs/language.md</c>, "The syntax phase stops at the first error". Every
/// <c>Try</c> method returns <see langword="false"/> after recording the first error in
/// <see cref="_error"/>, so failure travels as a value and nothing is thrown.
/// </remarks>
internal sealed class Parser
{
    private readonly Lexer _lexer;
    private Token? _lookahead;
    private LoadError? _error;

    private Parser(string text)
    {
        _lexer = new Lexer(text);
    }

    /// <summary>Parses <paramref name="text"/>, or returns the first syntax error in it.</summary>
    public static bool TryParse(
        string text,
        [NotNullWhen(true)] out ParsedText? parsed,
        [NotNullWhen(false)] out LoadError? error)
    {
        var parser = new Parser(text);
        if (parser.TryText(out parsed))
        {
            error = null;
            return true;
        }

        error = parser._error!;
        return false;
    }

    // --- Tokens --------------------------------------------------------------------------------

    /// <summary>The next token, lexing it only if it has not been looked at yet.</summary>
    private bool TryPeek(out Token token)
    {
        if (_lookahead is { } lookahead)
        {
            token = lookahead;
            return true;
        }

        if (!_lexer.TryNext(out token, out var error))
        {
            return Fail(error);
        }

        _lookahead = token;
        return true;
    }

    /// <summary>Takes the next token.</summary>
    private bool TryNext(out Token token)
    {
        if (_lookahead is { } lookahead)
        {
            _lookahead = null;
            token = lookahead;
            return true;
        }

        return _lexer.TryNext(out token, out var error) || Fail(error!);
    }

    /// <summary>Whether the next token is of <paramref name="kind"/>; <see langword="null"/> on a lexical error.</summary>
    private bool? PeekIs(TokenKind kind) => TryPeek(out var token) ? token.Kind == kind : null;

    private bool Fail(LoadError error)
    {
        _error ??= error;
        return false;
    }

    // --- Clauses -------------------------------------------------------------------------------

    private bool TryText([NotNullWhen(true)] out ParsedText? parsed)
    {
        parsed = null;
        var facts = ImmutableArray.CreateBuilder<GroundFact>();
        var limits = ImmutableArray.CreateBuilder<LimitClause>();
        var operators = ImmutableArray.CreateBuilder<OperatorClause>();
        var goals = ImmutableArray.CreateBuilder<GoalClause>();

        while (true)
        {
            if (!TryNext(out var token))
            {
                return false;
            }

            switch (token.Kind)
            {
                case TokenKind.End:
                    parsed = new ParsedText(
                        facts.ToImmutable(), limits.ToImmutable(), operators.ToImmutable(), goals.ToImmutable());
                    return true;

                case TokenKind.Keyword when token.Keyword == Keyword.Limit:
                    if (!TryLimit(token.Position, out var limit))
                    {
                        return false;
                    }

                    limits.Add(limit);
                    break;

                case TokenKind.Keyword when token.Keyword == Keyword.Operator:
                    if (!TryOperator(out var clause))
                    {
                        return false;
                    }

                    operators.Add(clause);
                    break;

                case TokenKind.Query:
                    if (!TryGoal(name: null, token.Position, out var anonymous))
                    {
                        return false;
                    }

                    goals.Add(anonymous);
                    break;

                case TokenKind.Identifier:
                    // One token of lookahead: `?-` makes a named goal, anything else a fact.
                    switch (PeekIs(TokenKind.Query))
                    {
                        case null:
                            return false;
                        case true:
                            TryNext(out _);
                            if (!TryGoal(token.Text, token.Position, out var named))
                            {
                                return false;
                            }

                            goals.Add(named);
                            break;
                        case false:
                            if (!TryFact(token.Text, out var fact))
                            {
                                return false;
                            }

                            facts.Add(fact);
                            break;
                    }

                    break;

                case TokenKind.Keyword:
                    return Fail(ReservedWord(token, "start a clause"));

                default:
                    return Fail(Unexpected(token, "a fact, a limit, an operator, or a goal"));
            }
        }
    }

    // --- Facts and terms -----------------------------------------------------------------------

    /// <summary>
    /// A fact clause after its functor: the arguments, then the period. A clause is known to be a
    /// fact only once its period is read, so groundness is checked last.
    /// </summary>
    private bool TryFact(string functor, [NotNullWhen(true)] out GroundFact? fact)
    {
        fact = null;
        if (!TryArguments<Term>(TryPlainArgument, out var arguments) || !TryNext(out var token))
        {
            return false;
        }

        if (token.Kind != TokenKind.Period)
        {
            return Fail(Unexpected(token, "'.' to end the fact"));
        }

        var constants = new Constant[arguments.Count];
        for (var index = 0; index < arguments.Count; index++)
        {
            var (term, position) = arguments[index];
            if (term is not Constant constant)
            {
                return Fail(new LoadError(
                    LoadErrorKind.NonGroundFact,
                    position,
                    $"A fact must be ground, but it holds the variable '{term}'."));
            }

            constants[index] = constant;
        }

        fact = new GroundFact(functor, constants);
        return true;
    }

    /// <summary>Reads one item of a list, or records the error.</summary>
    private delegate bool ItemReader<T>([NotNullWhen(true)] out T? item)
        where T : class;

    /// <summary>Reads the argument that <paramref name="token"/>, just taken, begins, or records the error.</summary>
    private delegate bool ArgumentReader<T>(Token token, [NotNullWhen(true)] out T? argument)
        where T : class;

    /// <summary>One term in a section, a goal or a limit: a functor, then its optional argument list.</summary>
    private bool TryTerm([NotNullWhen(true)] out Fact? term)
    {
        term = null;
        if (!TryFunctor(out var functor) || !TryArguments<Term>(TryPlainArgument, out var arguments))
        {
            return false;
        }

        term = new Fact(functor, [.. arguments.Select(static argument => argument.Argument)]);
        return true;
    }

    /// <summary>One term in <c>adds</c>, whose arguments may be sums.</summary>
    private bool TryEffect([NotNullWhen(true)] out Effect? effect)
    {
        effect = null;
        if (!TryFunctor(out var functor) || !TryArguments<EffectArgument>(TryEffectArgument, out var arguments))
        {
            return false;
        }

        effect = Effect.Of(functor, [.. arguments.Select(static argument => argument.Argument)]);
        return true;
    }

    private bool TryFunctor([NotNullWhen(true)] out string? functor)
    {
        functor = null;
        if (!TryNext(out var token))
        {
            return false;
        }

        switch (token.Kind)
        {
            case TokenKind.Identifier:
                functor = token.Text;
                return true;
            case TokenKind.Keyword:
                return Fail(ReservedWord(token, "be a functor"));
            default:
                return Fail(Unexpected(token, "a term"));
        }
    }

    /// <summary><c>item { "," item }</c>. The token after the last item is left for the caller.</summary>
    private bool TryList<T>(ItemReader<T> tryItem, [NotNullWhen(true)] out List<T>? items)
        where T : class
    {
        items = null;
        var list = new List<T>();
        while (true)
        {
            if (!tryItem(out var item))
            {
                return false;
            }

            list.Add(item);
            switch (PeekIs(TokenKind.Comma))
            {
                case null:
                    return false;
                case false:
                    items = list;
                    return true;
            }

            TryNext(out _);
        }
    }

    /// <summary><c>term { "," term }</c>, without sums.</summary>
    private bool TryTerms([NotNullWhen(true)] out List<Fact>? terms) => TryList(TryTerm, out terms);

    /// <summary>
    /// The items of <c>needs</c> or of a goal. One that starts with a variable or a number is a
    /// comparison, and any other a term.
    /// </summary>
    private bool TryConditions(
        [NotNullWhen(true)] out List<Fact>? terms, [NotNullWhen(true)] out List<Comparison>? comparisons)
    {
        terms = null;
        comparisons = null;
        if (!TryList<object>(TryCondition, out var items))
        {
            return false;
        }

        terms = [.. items.OfType<Fact>()];
        comparisons = [.. items.OfType<Comparison>()];
        return true;
    }

    private bool TryCondition([NotNullWhen(true)] out object? condition)
    {
        condition = null;
        if (!TryPeek(out var first))
        {
            return false;
        }

        if (IsOperand(first))
        {
            if (!TryComparison(out var comparison))
            {
                return false;
            }

            condition = comparison;
            return true;
        }

        if (!TryTerm(out var term))
        {
            return false;
        }

        condition = term;
        return true;
    }

    // --- Comparisons and sums ------------------------------------------------------------------

    /// <summary>Whether a token can be an operand: a variable or a number.</summary>
    private static bool IsOperand(Token token) =>
        token.Kind is TokenKind.Variable or TokenKind.Integer or TokenKind.Double;

    private bool TryComparison([NotNullWhen(true)] out Comparison? comparison)
    {
        comparison = null;
        if (!TryExpression(out var left) || !TryNext(out var token))
        {
            return false;
        }

        if (token.Kind != TokenKind.Relation)
        {
            return Fail(Unexpected(token, "a sign: '+', '-', '<', '<=', '>' or '>='"));
        }

        if (!TryExpression(out var right))
        {
            return false;
        }

        comparison = new Comparison(left, token.Relation, right);
        return true;
    }

    /// <summary><c>operand { sign operand }</c>. The token after it is left for the caller.</summary>
    private bool TryExpression([NotNullWhen(true)] out Expression? expression)
    {
        expression = null;
        return TryOperand(out var first) && TrySigns(first, out expression);
    }

    /// <summary>The signs and operands after <paramref name="first"/>, which the lexer knows is an operand.</summary>
    private bool TrySigns(Operand first, [NotNullWhen(true)] out Expression? expression)
    {
        expression = null;
        var sum = Expression.Of(first);
        while (true)
        {
            if (!TryPeek(out var token))
            {
                return false;
            }

            if (token.Kind != TokenKind.Sign)
            {
                expression = sum;
                return true;
            }

            TryNext(out _);
            if (!TryOperand(out var operand))
            {
                return false;
            }

            sum = sum.Then(token.Sign, operand);
        }
    }

    /// <summary>Takes an operand, and tells the lexer that a sign may follow it.</summary>
    private bool TryOperand([NotNullWhen(true)] out Operand? operand)
    {
        operand = null;
        if (!TryNext(out var token))
        {
            return false;
        }

        if (!IsOperand(token))
        {
            return Fail(Unexpected(token, "a variable or a number"));
        }

        _lexer.ReadOperand();
        operand = OperandOf(token);
        return true;
    }

    private static Operand OperandOf(Token token) => token.Kind switch
    {
        TokenKind.Variable => Operand.Of(new Variable(token.Text)),
        TokenKind.Integer => Operand.Of(Number.Of(token.Integer)),
        _ => Operand.Of(Number.Of(token.Double)),
    };

    // --- Arguments -----------------------------------------------------------------------------

    /// <summary>An argument outside <c>adds</c>, where a sum is an <c>expressionNotAllowed</c> at its first sign.</summary>
    private bool TryPlainArgument(Token token, [NotNullWhen(true)] out Term? argument)
    {
        if (!TryArgument(token, out argument))
        {
            return false;
        }

        if (!IsOperand(token))
        {
            return true;
        }

        return PeekIs(TokenKind.Sign) switch
        {
            null => false,
            false => true,
            true => Fail(new LoadError(
                LoadErrorKind.ExpressionNotAllowed,
                _lookahead!.Value.Position,
                "A sum may stand only in 'adds' and in a comparison.")),
        };
    }

    /// <summary>An argument in <c>adds</c>.</summary>
    private bool TryEffectArgument(Token token, [NotNullWhen(true)] out EffectArgument? argument)
    {
        argument = null;
        if (!TryArgument(token, out var term))
        {
            return false;
        }

        if (!IsOperand(token))
        {
            argument = EffectArgument.Of(term);
            return true;
        }

        if (!TrySigns(OperandOf(token), out var expression))
        {
            return false;
        }

        argument = EffectArgument.Of(expression);
        return true;
    }

    /// <summary>The variable or constant that <paramref name="token"/> is. After an operand, a sign may follow.</summary>
    private bool TryArgument(Token token, [NotNullWhen(true)] out Term? term)
    {
        term = null;
        switch (token.Kind)
        {
            case TokenKind.Variable:
                term = new Variable(token.Text);
                break;
            case TokenKind.Identifier or TokenKind.String:
                term = new StringConstant(token.Text);
                break;
            case TokenKind.Integer:
                term = new LongConstant(token.Integer);
                break;
            case TokenKind.Double:
                term = new DoubleConstant(token.Double);
                break;
            case TokenKind.Keyword when token.Keyword is Keyword.True or Keyword.False:
                term = new BoolConstant(token.Keyword == Keyword.True);
                break;
            case TokenKind.Keyword:
                return Fail(ReservedWord(token, "be an argument (quote it to make it a string)"));
            default:
                return Fail(Unexpected(token, "an argument"));
        }

        if (IsOperand(token))
        {
            _lexer.ReadOperand();
        }

        return true;
    }

    /// <summary>The parenthesized argument list after a functor, or no arguments when no <c>(</c> follows.</summary>
    private bool TryArguments<T>(
        ArgumentReader<T> tryArgument, [NotNullWhen(true)] out List<(T Argument, Position Position)>? arguments)
        where T : class
    {
        arguments = null;
        switch (PeekIs(TokenKind.LeftParen))
        {
            case null:
                return false;
            case false:
                arguments = [];
                return true;
        }

        TryNext(out _);
        if (!TryRejectEmptyParentheses("a term with no arguments is written as a bare functor"))
        {
            return false;
        }

        var list = new List<(T, Position)>();
        while (true)
        {
            if (!TryNext(out var token) || !tryArgument(token, out var argument))
            {
                return false;
            }

            list.Add((argument, token.Position));

            if (!TryNext(out var after))
            {
                return false;
            }

            switch (after.Kind)
            {
                case TokenKind.Comma:
                    break;
                case TokenKind.RightParen:
                    arguments = list;
                    return true;
                case TokenKind.LeftParen:
                    return Fail(new LoadError(
                        LoadErrorKind.NestedTerm,
                        after.Position,
                        "Terms are flat: an argument is a variable or a constant, never a term."));
                default:
                    return Fail(Unexpected(after, "',' or ')'"));
            }
        }
    }

    /// <summary>After a <c>(</c>: a <c>)</c> straight away is <c>emptyArguments</c> at the <c>)</c>.</summary>
    private bool TryRejectEmptyParentheses(string advice)
    {
        switch (PeekIs(TokenKind.RightParen))
        {
            case null:
                return false;
            case false:
                return true;
        }

        TryNext(out var token);
        return Fail(new LoadError(LoadErrorKind.EmptyArguments, token.Position, $"'()' is not allowed: {advice}."));
    }

    // --- Limits --------------------------------------------------------------------------------

    /// <summary>
    /// A limit clause after the word <c>limit</c>: the count, <c>per</c> and the key variables if
    /// there is a key, then the patterns and the period.
    /// </summary>
    private bool TryLimit(Position position, [NotNullWhen(true)] out LimitClause? clause)
    {
        clause = null;
        if (!TryLimitCount(out var count))
        {
            return false;
        }

        var key = new List<Variable>();
        if (!TryPeek(out var peeked))
        {
            return false;
        }

        if (peeked is { Kind: TokenKind.Keyword, Keyword: Keyword.Per })
        {
            TryNext(out _);
            while (true)
            {
                if (!TryNext(out var variable))
                {
                    return false;
                }

                if (variable.Kind != TokenKind.Variable)
                {
                    return Fail(Unexpected(variable, "a key variable"));
                }

                key.Add(new Variable(variable.Text));
                switch (PeekIs(TokenKind.Comma))
                {
                    case null:
                        return false;
                    case true:
                        TryNext(out _);
                        continue;
                }

                break;
            }
        }

        if (!TryTerms(out var patterns) || !TryNext(out var token))
        {
            return false;
        }

        if (token.Kind != TokenKind.Period)
        {
            return Fail(Unexpected(token, "',' or '.'"));
        }

        clause = new LimitClause(new Limit(count, key, patterns), position);
        return true;
    }

    /// <summary>
    /// The number after <c>limit</c>, judged by form as well as value: an integer literal from 1 to
    /// <see cref="Limit.MaxCount"/>.
    /// </summary>
    private bool TryLimitCount(out int count)
    {
        count = 0;
        if (!TryNext(out var token))
        {
            return false;
        }

        if (token.Kind is not (TokenKind.Integer or TokenKind.Double))
        {
            return Fail(Unexpected(token, "a limit's count"));
        }

        if (token.Kind != TokenKind.Integer || token.Integer < 1 || token.Integer > Limit.MaxCount)
        {
            return Fail(new LoadError(
                LoadErrorKind.InvalidLimit,
                token.Position,
                $"A limit's count is a whole number from 1 to {Limit.MaxCount}."));
        }

        count = (int)token.Integer;
        return true;
    }

    // --- Operators -----------------------------------------------------------------------------

    /// <summary>An operator clause after the word <c>operator</c>.</summary>
    private bool TryOperator([NotNullWhen(true)] out OperatorClause? clause)
    {
        clause = null;
        if (!TryNext(out var nameToken))
        {
            return false;
        }

        switch (nameToken.Kind)
        {
            case TokenKind.Identifier:
                break;
            case TokenKind.Keyword:
                return Fail(ReservedWord(nameToken, "name an operator"));
            default:
                return Fail(Unexpected(nameToken, "an operator name"));
        }

        List<Variable> parameters = [];
        switch (PeekIs(TokenKind.LeftParen))
        {
            case null:
                return false;
            case true:
                TryNext(out _);
                if (!TryParameters(out var list))
                {
                    return false;
                }

                parameters = list;
                break;
        }

        Cost? cost = null;
        List<Fact>? needs = null;
        List<Comparison>? comparisons = null;
        List<Effect>? adds = null;
        List<Fact>? drops = null;
        while (true)
        {
            if (!TryNext(out var token))
            {
                return false;
            }

            if (token.Kind == TokenKind.Period)
            {
                break;
            }

            if (token.Kind != TokenKind.Keyword
                || token.Keyword is not (Keyword.Cost or Keyword.Needs or Keyword.Adds or Keyword.Drops))
            {
                return Fail(Unexpected(token, "a section word or '.'"));
            }

            var used = token.Keyword switch
            {
                Keyword.Cost => cost is not null,
                Keyword.Needs => needs is not null,
                Keyword.Adds => adds is not null,
                _ => drops is not null,
            };
            if (used)
            {
                return Fail(new LoadError(
                    LoadErrorKind.DuplicateSection,
                    token.Position,
                    $"The '{Lexicon.Word(token.Keyword)}' section appears twice in one operator."));
            }

            switch (token.Keyword)
            {
                case Keyword.Cost:
                    if (!TryCost(out var parsedCost))
                    {
                        return false;
                    }

                    cost = parsedCost;
                    break;
                case Keyword.Needs:
                    if (!TryConditions(out needs, out comparisons))
                    {
                        return false;
                    }

                    break;
                case Keyword.Adds:
                    if (!TryList(TryEffect, out adds))
                    {
                        return false;
                    }

                    break;
                default:
                    if (!TryTerms(out drops))
                    {
                        return false;
                    }

                    break;
            }
        }

        var schema = new OperatorSchema(
                nameToken.Text,
                parameters,
                needs ?? [],
                [],
                drops ?? [],
                cost is { } value ? new StaticCost(value) : null)
            .WithComparisons(comparisons ?? [])
            .WithAddList(adds ?? []);
        clause = new OperatorClause(schema, nameToken.Position);
        return true;
    }

    /// <summary>An operator's parameter list after its <c>(</c>, through its <c>)</c>.</summary>
    private bool TryParameters([NotNullWhen(true)] out List<Variable>? parameters)
    {
        parameters = null;
        if (!TryRejectEmptyParentheses("an operator with no parameters has no parameter list"))
        {
            return false;
        }

        var list = new List<Variable>();
        while (true)
        {
            if (!TryNext(out var token))
            {
                return false;
            }

            switch (token.Kind)
            {
                case TokenKind.Variable:
                    list.Add(new Variable(token.Text));
                    break;
                case TokenKind.Identifier or TokenKind.Keyword or TokenKind.Integer or TokenKind.Double or TokenKind.String:
                    return Fail(new LoadError(
                        LoadErrorKind.ParameterNotVariable,
                        token.Position,
                        $"An operator's parameters are variables, but this is {token.Describe()}."));
                default:
                    return Fail(Unexpected(token, "a parameter variable"));
            }

            if (!TryNext(out var after))
            {
                return false;
            }

            switch (after.Kind)
            {
                case TokenKind.Comma:
                    break;
                case TokenKind.RightParen:
                    parameters = list;
                    return true;
                default:
                    return Fail(Unexpected(after, "',' or ')'"));
            }
        }
    }

    /// <summary>
    /// The number after <c>cost</c>, judged by value: finite by construction, and here checked
    /// not negative. <c>-0</c>, <c>-0.0</c>, and a literal that underflows to <c>-0.0</c> are all a
    /// cost of 0, stored as positive zero.
    /// </summary>
    private bool TryCost(out Cost cost)
    {
        cost = default;
        if (!TryNext(out var token))
        {
            return false;
        }

        double value;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                // An integer cost becomes the double of the same value (the nearest one, beyond 2^53).
                value = token.Integer;
                break;
            case TokenKind.Double:
                value = token.Double;
                break;
            default:
                return Fail(Unexpected(token, "a cost"));
        }

        if (value < 0)
        {
            return Fail(new LoadError(LoadErrorKind.InvalidCost, token.Position, "A cost must not be negative."));
        }

        cost = new Cost(value == 0 ? 0.0 : value);
        return true;
    }

    // --- Goals ---------------------------------------------------------------------------------

    /// <summary>A goal clause after its <c>?-</c>: <c>.</c> for the empty goal, or conditions and then <c>.</c>.</summary>
    private bool TryGoal(string? name, Position position, [NotNullWhen(true)] out GoalClause? clause)
    {
        clause = null;
        List<Fact>? conditions = [];
        List<Comparison>? comparisons = [];
        switch (PeekIs(TokenKind.Period))
        {
            case null:
                return false;
            case false when !TryConditions(out conditions, out comparisons):
                return false;
        }

        if (!TryNext(out var token))
        {
            return false;
        }

        if (token.Kind != TokenKind.Period)
        {
            return Fail(Unexpected(token, "',' or '.'"));
        }

        clause = new GoalClause(name, conditions, comparisons, position);
        return true;
    }

    // --- Errors --------------------------------------------------------------------------------

    /// <summary>
    /// The error for a token the grammar does not accept at this place: <c>unexpectedEndOfText</c>
    /// at the end of the text, otherwise <c>unexpectedToken</c> at the token.
    /// </summary>
    private static LoadError Unexpected(Token token, string expected) =>
        token.Kind == TokenKind.End
            ? new LoadError(
                LoadErrorKind.UnexpectedEndOfText,
                token.Position,
                $"The text ends where {expected} is required.")
            : new LoadError(
                LoadErrorKind.UnexpectedToken,
                token.Position,
                $"Expected {expected}, found {token.Describe()}.");

    private static LoadError ReservedWord(Token token, string role) =>
        new(
            LoadErrorKind.ReservedWord,
            token.Position,
            $"'{Lexicon.Word(token.Keyword)}' is a reserved word and cannot {role}.");
}