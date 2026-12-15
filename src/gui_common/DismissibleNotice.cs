/// <summary>
///   Types of notices that can be dismissed. When adding new values only add at the end to make settings loading
///   from previous versions work
/// </summary>
public enum DismissibleNotice
{
    NoModsActiveButInstalled,
    ThanksForBuying,
    LowPerformanceWarning,
    MicrobeMovementMode,
    ModContainsCode,
}
