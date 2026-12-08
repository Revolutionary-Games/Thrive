namespace Test.Utils;

using System;
using Godot;

/// <summary>
///   Helpers for sending key inputs through the real <see cref="InputManager"/> in tests. The receiving objects
///   don't need to be in the scene tree, but they need to be registered with
///   <see cref="InputManager.RegisterReceiver"/>.
/// </summary>
public static class InputTestHelpers
{
    public const double FRAME_DELTA = 0.1;

    /// <summary>
    ///   Presses the first key bound to an action, runs input processing for some frames and then releases the key
    /// </summary>
    /// <param name="action">The input action to press</param>
    /// <param name="frames">How many frames to keep the key down</param>
    /// <param name="shiftPressed">Whether the key event has the shift modifier set</param>
    public static void HoldAction(string action, int frames = 3, bool shiftPressed = false)
    {
        var keyEvent = CreateKeyEventForAction(action);
        keyEvent.ShiftPressed = shiftPressed;
        keyEvent.Pressed = true;
        InputManager.ForwardInput(keyEvent);

        ProcessFrames(frames);

        keyEvent.Pressed = false;
        InputManager.ForwardInput(keyEvent);

        // One more frame to make sure releasing actually stopped the input
        ProcessFrames(1);
    }

    public static void ProcessFrames(int frames)
    {
        var inputManager = ((SceneTree)Engine.GetMainLoop()).Root.GetNode<InputManager>("InputManager");

        for (int i = 0; i < frames; ++i)
            inputManager._Process(FRAME_DELTA);
    }

    public static InputEventKey CreateKeyEventForAction(string action)
    {
        foreach (var inputEvent in InputMap.ActionGetEvents(action))
        {
            if (inputEvent is InputEventKey key)
            {
                return new InputEventKey
                {
                    Keycode = key.Keycode,
                    PhysicalKeycode = key.PhysicalKeycode,
                };
            }
        }

        throw new ArgumentException($"No keyboard key is bound to '{action}'", nameof(action));
    }

    /// <summary>
    ///   Unregisters the input receivers and resets held input states so that a test doesn't affect other tests
    /// </summary>
    public static void UnregisterReceivers(params object[] receivers)
    {
        foreach (var receiver in receivers)
            InputManager.UnregisterReceiver(receiver);

        InputManager.OnFocusLost();
    }

    /// <summary>
    ///   Applies the default controls for the duration of a test so that the tests don't depend on the controls
    ///   saved in the local settings. The previously applied controls are restored on dispose.
    /// </summary>
    public sealed class TemporaryControls : IDisposable
    {
        private readonly InputDataList previousControls = Settings.GetCurrentlyAppliedControls();

        private TemporaryControls(params (string Action, Key Key)[] rebinds)
        {
            Settings.GetDefaultControls().ApplyToGodotInputMap();

            foreach (var (action, key) in rebinds)
            {
                InputMap.ActionEraseEvents(action);
                InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
            }
        }

        public static TemporaryControls Defaults()
        {
            return new TemporaryControls();
        }

        /// <summary>
        ///   Default controls but with the editor pan actions rebound to keys that nothing else uses in the editors
        /// </summary>
        public static TemporaryControls DefaultsWithReboundEditorPanKeys()
        {
            return new TemporaryControls(("e_pan_left", Key.J), ("e_pan_right", Key.L), ("e_pan_up", Key.I),
                ("e_pan_down", Key.K));
        }

        public void Dispose()
        {
            previousControls.ApplyToGodotInputMap();
        }
    }
}
