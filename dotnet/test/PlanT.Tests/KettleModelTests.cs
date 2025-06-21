namespace PlanT.Tests;

using static PlanT.Tests.KettleModel;

public class KettleModelTests
{
    [Fact]
    public void CanFillKettle()
    {
        const string KETTLE_ID = "kettle1";

        var kettle = Kettle(KettleState.Empty, KETTLE_ID);

        var fill = Fill(KETTLE_ID);

        var planner = new Planner(
            [kettle],
            [fill]
        );

        var plan = planner.Plan([kettle with { State = KettleState.Filled }]);

        plan.ShouldSatisfyAllConditions(
            p => p.ShouldNotBeEmpty(),
            p => p.ShouldContain(step => step.Operators.Any(op => op.Name == "Fill"))
        );
    }

    [Fact]
    public void CanBoilKettle()
    {
        const string KETTLE_ID = "kettle1";
        const string BURNER_ID = "burner1";

        var kettle = Kettle(KettleState.Empty, KETTLE_ID);
        var burner = Burner(BurnerState.Off, BURNER_ID);

        var fill = Fill(KETTLE_ID);
        var light = Light(BURNER_ID);
        var boil = Boil(KETTLE_ID, BURNER_ID);

        var planner = new Planner(
            [kettle, burner],
            [fill, light, boil]
        );

        var plan = planner.Plan([kettle with { State = KettleState.Boiling }]);

        plan.ShouldSatisfyAllConditions(
            p => p.ShouldNotBeEmpty(),
            p => p.ShouldContain(step => step.Operators.Any(op => op.Name == "Boil"))
        );
    }
}