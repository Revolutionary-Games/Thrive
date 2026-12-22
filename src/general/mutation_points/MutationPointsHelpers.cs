/// <summary>
///   Helpers for checking whether editor actions can be afforded with the remaining mutation points
/// </summary>
public static class MutationPointsHelpers
{
    /// <summary>
    ///   Checks if an action with the given cost can be performed
    /// </summary>
    /// <param name="mutationPointsLeft">Remaining MP, which can be slightly negative due to float inaccuracy</param>
    /// <param name="cost">
    ///   Cost of the action relative to the already performed actions. Negative when the action refunds MP.
    /// </param>
    /// <param name="freeBuilding">True when in freebuild, which allows any action</param>
    /// <returns>True if the action is allowed</returns>
    public static bool CanAffordAction(double mutationPointsLeft, double cost, bool freeBuilding)
    {
        // Freebuilding check is here because in freebuild we are allowed to make edits that consume more than the
        // max. MP in a single go, and those wouldn't work without this freebuilding check here.
        if (freeBuilding)
            return true;

        // Actions that don't increase the used MP are always allowed even if the MP is already used up (or is
        // negative). The tiny allowance is for float inaccuracy in calculating the cost of a free action.
        if (cost <= MathUtils.EPSILON)
            return true;

        // MP is allowed to go negative here as with floats the math isn't exact, so it would lead to situations where
        // the player seems like they should be able to afford something but cannot in the end.
        // But that is not done if the cost of the individual action is too low
        return !(mutationPointsLeft < cost + Constants.ALLOWED_MP_OVERSHOOT ||
            (mutationPointsLeft < cost && cost < Constants.SMALL_MP_COST));
    }
}
