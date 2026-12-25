using System;
using Godot;

/// <summary>
///   Attribute for a method, that gets repeatedly called when the defined key is pressed.
///   Can be applied multiple times.
/// </summary>
/// <example>
///   [RunOnKey("g_cheat_glucose")]
///   public void CheatGlucose(double delta)
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class RunOnKeyAttribute : InputAttribute
{
    /// <summary>
    ///   When an input action starts with this, it's not a Godot action but a mouse motion we handle in a custom way
    /// </summary>
    public const string CAPTURED_MOUSE_AS_AXIS_PREFIX = "captured_mouse:";

    protected object[]? cachedMethodCallParameters;

    /// <summary>
    ///   Cached name for unused axis. This seems like it doesn't affect hot reload thankfully.
    ///   Due to concerns about preventing Godot hot reload this was not initially cached but now is.
    /// </summary>
    private static readonly StringName UnusedAxisName = new("unused");

    /// <summary>
    ///   Priming comes to effect when an input gets pressed for less than one frame
    ///   (when the release input gets detected before OnProcess could be called)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Also used by <see cref="RunOnKeyDownWithRepeatAttribute"/> to report to axis that it was down or repeated.
    ///   </para>
    /// </remarks>
    private bool primed;

    private KeyModifierMask heldModifiers;

    public RunOnKeyAttribute(string inputName)
    {
        if (inputName.StartsWith(CAPTURED_MOUSE_AS_AXIS_PREFIX))
        {
            InputName = UnusedAxisName;

            // TODO: maybe split this actively
            MultiPartInputName = CAPTURED_MOUSE_AS_AXIS_PREFIX;
        }
        else
        {
            InputName = inputName;
            MultiPartInputName = null;
        }
    }

    /// <summary>
    ///   Whether the key is currently held down or not
    /// </summary>
    public bool HeldDown { get; protected set; }

    /// <summary>
    ///   The internal godot input name. Except in some cases, <see cref="CAPTURED_MOUSE_AS_AXIS_PREFIX"/>.
    /// </summary>
    /// <example>ui_select</example>
    public StringName InputName { get; }

    public string? MultiPartInputName { get; }

    /// <summary>
    ///   If this is set to false the callback method is allowed to be called without the delta value (using 0.0f)
    /// </summary>
    public bool CallbackRequiresElapsedTime { get; set; } = true;

    /// <summary>
    ///   When true the input is primed when it is pressed and can trigger callback after releasing. If there is an
    ///   action very sensitive to this potential last input method call, this can be set to false to disable priming
    ///   and only perform actions if the key is really currently held.
    /// </summary>
    public bool UsesPriming { get; set; } = true;

    /// <summary>
    ///   Should OnInput run the callback method instantly
    /// </summary>
    protected virtual bool CallMethodInOnInput => true;

    /// <summary>
    ///   Reads the current primed or held state and resets the primed state
    /// </summary>
    /// <returns>True when the key is held down or primed</returns>
    public bool ReadHeldOrPrimedAndResetPrimed()
    {
        var result = HeldDown || primed;
        primed = false;
        return result;
    }

    public override bool OnInput(InputEvent @event)
    {
        bool result = false;

        // The manager gives chords priority (key with a modifier).
        // Loose matching still allows ordinary controls while holding modifiers.
        if (@event.IsActionPressed(InputName, false, false))
        {
            if (TrackInputMethod)
                LastUsedInputMethod = InputManager.InputMethodFromInput(@event);

            if (CallMethodInOnInput && !CallbackRequiresElapsedTime)
            {
                if (TrackInputMethod)
                {
                    PrepareMethodParameters(ref cachedMethodCallParameters, 2, 0.0f);
                    cachedMethodCallParameters![1] = LastUsedInputMethod;
                }
                else
                {
                    PrepareMethodParameters(ref cachedMethodCallParameters, 1, 0.0f);
                }

                result = CallMethod(cachedMethodCallParameters!);
            }
            else
            {
                result = true;
            }

            Prime();
            HeldDown = true;
            heldModifiers = @event is InputEventWithModifiers input ?
                InputManager.GetMatchingModifiers(InputName, input, input.GetModifiersMask()).Modifiers :
                0;
        }

        if (HeldDown && (@event.IsActionReleased(InputName, false) || IsRequiredModifierReleased(@event)))
        {
            result = true;
            HeldDown = false;
            heldModifiers = 0;
        }

        return result;
    }

    public override void OnProcess(double delta)
    {
        if (!HeldDown && !primed)
            return;

        primed = false;

        if (!CallMethodInOnInput || CallbackRequiresElapsedTime)
        {
            // Warnings for methods that only trigger here and not early in OnInput allowing ignoring input
            if (TrackInputMethod)
            {
                PrepareMethodParameters(ref cachedMethodCallParameters, 2, delta);
                cachedMethodCallParameters![1] = LastUsedInputMethod;
            }
            else
            {
                PrepareMethodParameters(ref cachedMethodCallParameters, 1, delta);
            }

            CallDelayedMethod(cachedMethodCallParameters!);
        }
        else
        {
            if (TrackInputMethod)
            {
                PrepareMethodParameters(ref cachedMethodCallParameters, 2, delta);
                cachedMethodCallParameters![1] = LastUsedInputMethod;
            }
            else
            {
                PrepareMethodParameters(ref cachedMethodCallParameters, 1, delta);
            }

            CallMethod(cachedMethodCallParameters!);
        }
    }

    public override void FocusLost()
    {
        HeldDown = false;
        primed = false;
        heldModifiers = 0;
    }

    internal override int GetMatchingModifierCount(InputEventWithModifiers input, KeyModifierMask modifiers)
    {
        return InputManager.GetMatchingModifiers(InputName, input, modifiers).Count;
    }

    internal override void OnUnblockedAfterPause()
    {
        base.OnUnblockedAfterPause();

        // HeldDown is kept as it was tracked while paused, so a held key continues to work after the pause

        primed = false;
    }

    protected void Prime()
    {
        // A press while blocked must not trigger a callback once unblocked
        if (!UsesPriming || InputBlocked)
            return;

        primed = true;
    }

    private bool IsRequiredModifierReleased(InputEvent @event)
    {
        if (heldModifiers == 0 || @event is not InputEventKey { Pressed: false } key)
            return false;

        var code = key.Keycode != Key.None ? key.Keycode : key.PhysicalKeycode;
        KeyModifierMask releasedModifier = code switch
        {
            Key.Shift => KeyModifierMask.MaskShift,
            Key.Ctrl => KeyModifierMask.MaskCtrl,
            Key.Alt => KeyModifierMask.MaskAlt,
            Key.Meta => KeyModifierMask.MaskMeta,
            _ => 0,
        };

        return (heldModifiers & releasedModifier) != 0;
    }
}
