using Newtonsoft.Json;

public interface IStrategyStageHUD : IStageHUD
{
    [JsonIgnore]
    public bool Paused { get; }

    public void PauseButtonPressed(bool paused);

    /// <summary>
    ///   Sets the fast (speed) mode state, the stage uses this state to determine how fast the game should run
    /// </summary>
    public void ApplySpeedMode(bool fastModeEnabled);

    public bool GetCurrentSpeedMode();

    public void UpdateResourceDisplay(SocietyResourceStorage resourceStorage);

    public void OpenResearchScreen();

    public void UpdateScienceSpeed(float speed);
    public void UpdateResearchProgress(TechnologyProgress? currentResearch);
}
