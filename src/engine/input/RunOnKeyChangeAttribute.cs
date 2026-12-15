using Godot;

/// <summary>
///   Attribute for a method, that gets called when the defined key is pressed or released.
///   Can be applied multiple times.
/// </summary>
public class RunOnKeyChangeAttribute : RunOnKeyAttribute
{
    /// <summary>
    ///   The held state the callback was last called with. Used to report a change that happened while the
    ///   callback was blocked.
    /// </summary>
    private bool reportedHeldDown;

    public RunOnKeyChangeAttribute(string inputName) : base(inputName)
    {
    }

    protected override bool CallMethodInOnInput => false;

    public override bool OnInput(InputEvent @event)
    {
        var before = HeldDown;
        if (!base.OnInput(@event) || HeldDown == before)
            return false;

        // The callback is skipped while blocked, a change is reported once unblocked if the state still differs
        if (InputBlocked)
            return true;

        // Base doesn't react to key up triggering the input method type change, so we do our own extra check here
        if (TrackInputMethod)
            LastUsedInputMethod = InputManager.InputMethodFromInput(@event);

        return CallWithCurrentState();
    }

    public override void OnProcess(double delta)
    {
    }

    internal override void OnUnblockedAfterPause()
    {
        base.OnUnblockedAfterPause();

        if (HeldDown != reportedHeldDown)
            CallWithCurrentState();
    }

    private bool CallWithCurrentState()
    {
        if (TrackInputMethod)
        {
            PrepareMethodParameters(ref cachedMethodCallParameters, 2, HeldDown);
            cachedMethodCallParameters![1] = LastUsedInputMethod;
        }
        else
        {
            PrepareMethodParameters(ref cachedMethodCallParameters, 1, HeldDown);
        }

        reportedHeldDown = HeldDown;
        return CallMethod(cachedMethodCallParameters!);
    }
}
