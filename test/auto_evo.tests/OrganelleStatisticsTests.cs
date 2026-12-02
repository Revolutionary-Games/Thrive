using System.Linq;
using GdUnit4;

/// <summary>
///   Tests the Auto-Evo Explorer's organelle statistics against the game configuration.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class OrganelleStatisticsTests
{
    /// <summary>
    ///   Checks that the combined statistics buffers fit on the stack for all built-in organelle definitions,
    ///   so adding organelles that exceed the budget is caught before the explorer is opened.
    /// </summary>
    [TestCase]
    public void BuiltInOrganelleDefinitionsFitStatisticsStackBudget()
    {
        var definitionCount = SimulationParameters.Instance.GetAllOrganelles().Count();
        AutoEvoExploringTool.CheckOrganelleStatisticsStackBudget(definitionCount);
    }
}
