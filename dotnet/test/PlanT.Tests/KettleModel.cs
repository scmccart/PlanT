using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

internal static class KettleModel
{
    public static (KettleState State, string KettleId) Kettle(KettleState state, string kettleId) => (state, kettleId);

    public static (BurnerState State, string BurnerId) Burner(BurnerState state, string burnerId) => (state, burnerId);

    public static Operator Fill(string kettleId) => new (
        "Fill",
        [Kettle(KettleState.Empty, kettleId)],
        [Kettle(KettleState.Filled, kettleId)],
        [Kettle(KettleState.Empty, kettleId)]
    );

    public static Operator Boil(string kettleId, string burnerId) => new (
        "Boil",
        [Kettle(KettleState.Filled, kettleId), Burner(BurnerState.On, burnerId)],
        [Kettle(KettleState.Boiling, kettleId)],
        []
    );

    public static Operator Light(string burnerId) => new (
        "Light",
        [Burner(BurnerState.Off, burnerId)],
        [Burner(BurnerState.On, burnerId)],
        [Burner(BurnerState.Off, burnerId)]
    );

    public enum KettleState
    {
        Empty,
        Filled,
        Boiling
    }

    public enum BurnerState
    {
        Off,
        On
    }
}

/// <summary>
/// Convenience type alias for kettle patterns
/// </summary>
internal class KettlePattern : Pattern<KettleState, (KettleState, string)>
{
    public KettlePattern(KettleState state, string kettleId) 
        : base(state, kettleId, Kettle) { }

    public KettlePattern(KettleState state, Variable<string> kettleId) 
        : base(state, kettleId, Kettle) { }
}

/// <summary>
/// Convenience type alias for burner patterns
/// </summary>
internal class BurnerPattern : Pattern<BurnerState, (BurnerState, string)>
{
    public BurnerPattern(BurnerState state, string burnerId) 
        : base(state, burnerId, Burner) { }

    public BurnerPattern(BurnerState state, Variable<string> burnerId) 
        : base(state, burnerId, Burner) { }
}
