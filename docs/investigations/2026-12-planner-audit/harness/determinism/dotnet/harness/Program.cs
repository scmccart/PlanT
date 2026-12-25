// Determinism audit (scratch only): load a .plant file, plan its first goal, print the outcome.
// usage: harness <file.plant> [maxIterations|-] [maxPlanLength|-]
using System.Globalization;
using System.Text.RegularExpressions;
using PlanT.Language;
using PlanT.Planning;

var loaded = DocumentLoader.Load(File.ReadAllText(args[0]));
if (!loaded.IsSuccess) { Console.Error.WriteLine("load failed"); return 2; }
var doc = loaded.Value;
var options = new PlannerOptions();
if (args.Length > 1 && args[1] != "-") options = options with { MaxIterations = int.Parse(args[1], CultureInfo.InvariantCulture) };
if (args.Length > 2 && args[2] != "-") options = options with { MaxPlanLength = int.Parse(args[2], CultureInfo.InvariantCulture) };
var result = Planner.Plan(doc.State, doc.Schemas, doc.Goals[0].Goal, options);
if (result.IsSuccess)
{
    var s = result.Value;
    Console.WriteLine($"OUT ok cost={s.Plan.TotalCost.Value.ToString(CultureInfo.InvariantCulture)} nodes={s.Diagnostics.NodesExpanded} plan=[{string.Join("; ", s.Plan.Steps)}]");
}
else
{
    var f = result.Error;
    var line = $"OUT FAIL {f.Kind} nodes={f.Diagnostics.NodesExpanded} closest=[{string.Join(", ", f.Diagnostics.ClosestGoalSet)}] partial_len={f.Diagnostics.ClosestPartialPlanLength}";
    Console.WriteLine(Regex.Replace(line, "#[0-9]+", "#N"));
}
return 0;
