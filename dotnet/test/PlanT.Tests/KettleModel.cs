using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PlanT.Tests;
internal static class KettleModel
{
    public record Kettle(KettleState state);

    public enum KettleState
    {
        Empty,
        Filled,
        Boiling
    }

    //public static readonly Operator FillKettle = new(
    //    "Fill Kettle", 
    //    [new Kettle(KettleState.Empty)], 
    //    [new Kettle(KettleState.Filled)], 
    //    [new Kettle(KettleState.Empty)]);
}
