using System.Linq;

namespace Planter.Planning.Forward;

// How several facts together are priced.
internal enum Estimate
{
    // By their dearest member. Never more than the true cost.
    Max,

    // By the sum of their members. Can be too high.
    Sum,
}

// Works out estimates (design "Forward Progression", "The estimates"): how much is still to be paid
// from a state, with deletes ignored. Its lists are kept from state to state only to save
// allocating them.
internal sealed class Estimator(Problem problem, Estimate estimate)
{
    // The least price found so far for each fact, or infinity. A price itself is always finite.
    private readonly double[] _prices = new double[problem.FactCount];

    // How many preconditions of each step have no settled price yet.
    private readonly int[] _missing = new int[problem.Steps.Length];

    // The steps with no changeable precondition.
    private readonly Step[] _free = [.. problem.Steps.Where(static step => step.Needs.Length == 0)];

    private readonly PriorityQueue<int, double> _queue = new();

    // The estimate for a state, or null when the goal cannot be reached from it.
    //
    // Facts are settled cheapest first. A step costs at least as much as each fact it needs, so a
    // fact's price is final when it leaves the queue, and it is the price of a finite chain of
    // steps from the state. The work stops when every goal condition has its price.
    public double? Of(int[] state)
    {
        Array.Fill(_prices, double.PositiveInfinity);
        for (var step = 0; step < _missing.Length; step++)
        {
            _missing[step] = problem.Steps[step].Needs.Length;
        }

        _queue.Clear();

        var goal = new double?[problem.Conditions.Length];
        var unpriced = 0;
        for (var condition = 0; condition < goal.Length; condition++)
        {
            if (problem.Conditions[condition].Always)
            {
                goal[condition] = 0;
            }
            else
            {
                unpriced++;
            }
        }

        foreach (var fact in state)
        {
            Offer(fact, 0);
        }

        foreach (var step in _free)
        {
            Apply(step);
        }

        while (unpriced > 0)
        {
            if (!_queue.TryDequeue(out var fact, out var price))
            {
                return null;
            }

            if (price > _prices[fact])
            {
                continue; // a cheaper offer has already been settled
            }

            foreach (var condition in problem.ConditionsOf[fact])
            {
                if (goal[condition] is null)
                {
                    goal[condition] = price;
                    unpriced--;
                }
            }

            foreach (var step in problem.NeededBy[fact])
            {
                if (--_missing[step] == 0)
                {
                    Apply(problem.Steps[step]);
                }
            }
        }

        var total = 0.0;
        foreach (var price in goal)
        {
            total = Together(estimate, total, price!.Value);
        }

        return total;
    }

    // The price of several facts together, taken in declared order and starting from 0.
    public static double Together(Estimate estimate, double sum, double price) =>
        estimate == Forward.Estimate.Max ? Math.Max(sum, price) : ForwardSearch.AddCapped(sum, price);

    // Offers the effects of a step whose preconditions all have their prices.
    private void Apply(Step step)
    {
        var needs = 0.0;
        foreach (var fact in step.Needs)
        {
            needs = Together(estimate, needs, _prices[fact]);
        }

        var price = ForwardSearch.AddCapped(needs, step.Cost);
        foreach (var fact in step.Adds)
        {
            Offer(fact, price);
        }
    }

    private void Offer(int fact, double price)
    {
        if (price < _prices[fact])
        {
            _prices[fact] = price;
            _queue.Enqueue(fact, price);
        }
    }
}