using System;
using System.Collections.Generic;
using GdUnit4;
using Godot;
using Test.Utils;
using static GdUnit4.Assertions;

/// <summary>
///   Checks that input attributes blocked by a pause don't run their callbacks while paused, but still track held keys
///   so that a key held through a pause keeps working once the game resumes
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class PausedInputTests
{
    private const string PAUSE_LOCK = nameof(PausedInputTests);

    [TestCase]
    public void HeldAxisKeyContinuesAfterResume()
    {
        Run(receiver =>
        {
            Send(Receiver.AXIS_NEGATIVE_KEY, true);
            InputTestHelpers.ProcessFrames(1);
            AssertThat(receiver.AxisValues).ContainsExactly(-1.0f);

            Pause();
            InputTestHelpers.ProcessFrames(3);
            AssertThat(receiver.AxisValues).HasSize(1);

            Resume();
            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.AxisValues).ContainsExactly(-1.0f, -1.0f, -1.0f);

            Send(Receiver.AXIS_NEGATIVE_KEY, false);
            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.AxisValues).HasSize(3);
        });
    }

    [TestCase]
    public void AxisKeyPressedWhilePausedWorksAfterResume()
    {
        Run(receiver =>
        {
            Pause();
            Send(Receiver.AXIS_POSITIVE_KEY, true);
            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.AxisValues).IsEmpty();

            Resume();
            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.AxisValues).ContainsExactly(1.0f, 1.0f);

            Send(Receiver.AXIS_POSITIVE_KEY, false);
            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.AxisValues).HasSize(2);
        });
    }

    [TestCase]
    public void HeldKeyReleasedWhilePausedStaysReleased()
    {
        Run(receiver =>
        {
            Send(Receiver.HELD_KEY, true);
            InputTestHelpers.ProcessFrames(1);
            AssertThat(receiver.HeldCalls).IsEqual(1);

            Pause();
            Send(Receiver.HELD_KEY, false);
            Resume();

            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.HeldCalls).IsEqual(1);
        });
    }

    [TestCase]
    public void PressWhilePausedOnlyRunsCallbacksForStillHeldKeysAfterResume()
    {
        Run(receiver =>
        {
            Pause();
            Send(Receiver.HELD_KEY, true);
            Send(Receiver.DOWN_KEY, true);
            InputTestHelpers.ProcessFrames(2);

            AssertThat(receiver.HeldCalls).IsEqual(0);
            AssertThat(receiver.DownCalls).IsEqual(0);

            Resume();
            InputTestHelpers.ProcessFrames(2);

            // The key is held, so it works, but the one time press callback is not ran late
            AssertThat(receiver.HeldCalls).IsEqual(2);
            AssertThat(receiver.DownCalls).IsEqual(0);

            Send(Receiver.HELD_KEY, false);
            Send(Receiver.DOWN_KEY, false);
        });
    }

    [TestCase]
    public void QuickPressWhilePausedIsNotBufferedForResume()
    {
        Run(receiver =>
        {
            Pause();
            Send(Receiver.HELD_KEY, true);
            Send(Receiver.HELD_KEY, false);
            Resume();

            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.HeldCalls).IsEqual(0);
        });
    }

    [TestCase]
    public void KeyChangeWhilePausedIsReportedOnResume()
    {
        Run(receiver =>
        {
            Send(Receiver.CHANGE_KEY, true);
            AssertThat(receiver.Changes).ContainsExactly(true);

            Pause();
            Send(Receiver.CHANGE_KEY, false);
            AssertThat(receiver.Changes).ContainsExactly(true);

            Resume();
            AssertThat(receiver.Changes).ContainsExactly(true, false);
        });
    }

    [TestCase]
    public void KeyChangeIsNotReportedOnResumeWhenStateIsTheSame()
    {
        Run(receiver =>
        {
            Send(Receiver.CHANGE_KEY, true);

            Pause();
            Send(Receiver.CHANGE_KEY, false);
            Send(Receiver.CHANGE_KEY, true);
            Resume();

            AssertThat(receiver.Changes).ContainsExactly(true);

            Send(Receiver.CHANGE_KEY, false);
            AssertThat(receiver.Changes).ContainsExactly(true, false);
        });
    }

    [TestCase]
    public void ToggleDoesNotChangeWhilePaused()
    {
        Run(receiver =>
        {
            // The toggle state is kept by the shared attribute instance, so the starting state is read first
            Send(Receiver.TOGGLE_KEY, true);
            Send(Receiver.TOGGLE_KEY, false);
            AssertThat(receiver.Toggles).HasSize(1);
            bool stateBeforePause = receiver.Toggles[0];
            receiver.Toggles.Clear();

            Pause();
            Send(Receiver.TOGGLE_KEY, true);
            Send(Receiver.TOGGLE_KEY, false);
            Resume();

            AssertThat(receiver.Toggles).IsEmpty();

            // The press while paused must not have flipped the state
            Send(Receiver.TOGGLE_KEY, true);
            Send(Receiver.TOGGLE_KEY, false);
            AssertThat(receiver.Toggles).ContainsExactly(!stateBeforePause);
        });
    }

    [TestCase]
    public void BlockedBindingDoesNotTakePressFromBindingRunningWhilePaused()
    {
        Run(receiver =>
        {
            // Without a pause the higher priority binding takes the press
            Send(Receiver.SHARED_KEY, true);
            Send(Receiver.SHARED_KEY, false);
            AssertThat(receiver.SharedBlockedCalls).IsEqual(1);
            AssertThat(receiver.SharedWhilePausedCalls).IsEqual(0);

            Pause();
            Send(Receiver.SHARED_KEY, true);
            Send(Receiver.SHARED_KEY, false);
            Resume();

            AssertThat(receiver.SharedBlockedCalls).IsEqual(1);
            AssertThat(receiver.SharedWhilePausedCalls).IsEqual(1);
        });
    }

    [TestCase]
    public void ChordHeldWhilePausedOnlyActivatesMoreSpecificBinding()
    {
        Run(receiver =>
        {
            Pause();
            Send(Receiver.CHORD_KEY, true, true);
            Resume();

            InputTestHelpers.ProcessFrames(2);
            AssertThat(receiver.ChordCalls).IsEqual(2);
            AssertThat(receiver.PlainCalls).IsEqual(0);

            Send(Receiver.CHORD_KEY, false, true);
            InputTestHelpers.ProcessFrames(1);
            AssertThat(receiver.ChordCalls).IsEqual(2);
        });
    }

    private static void Send(Key key, bool pressed, bool shift = false)
    {
        InputManager.ForwardInput(new InputEventKey
        {
            PhysicalKeycode = key,
            Pressed = pressed,
            ShiftPressed = shift,
        });
    }

    private static void Pause()
    {
        PauseManager.Instance.AddPause(PAUSE_LOCK);
    }

    private static void Resume()
    {
        PauseManager.Instance.Resume(PAUSE_LOCK);
    }

    private static void Run(Action<Receiver> test)
    {
        // This restores the original bindings of the borrowed actions afterwards
        using var controls = InputTestHelpers.TemporaryControls.Defaults();

        foreach (var (action, key, shift) in Receiver.Bindings)
        {
            InputMap.ActionEraseEvents(action);
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key, ShiftPressed = shift });
        }

        var receiver = new Receiver();

        try
        {
            // Applying the current controls again makes the input manager see the new modifier binding
            Settings.GetCurrentlyAppliedControls().ApplyToGodotInputMap();

            InputManager.RegisterReceiver(receiver);

            test(receiver);
        }
        finally
        {
            if (PauseManager.Instance.HasLock(PAUSE_LOCK))
                Resume();

            InputTestHelpers.UnregisterReceivers(receiver);
        }
    }

    /// <summary>
    ///   Receives the inputs used by <see cref="PausedInputTests"/>
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     The tests are compiled into the game, so the input manager loads these attributes also when playing.
    ///     Because of that these need to use actions that always exist, and to not affect other tests or the game,
    ///     the used actions must not be used by any other input attribute. The actions are rebound to otherwise
    ///     unused keys while a test runs.
    ///   </para>
    /// </remarks>
    public class Receiver
    {
        public const string AXIS_NEGATIVE = "ui_up";
        public const string AXIS_POSITIVE = "ui_down";
        public const string HELD = "ui_page_up";
        public const string DOWN = "ui_page_down";
        public const string CHANGE = "ui_home";
        public const string TOGGLE = "ui_end";
        public const string SHARED = "ui_select";
        public const string CHORD_PLAIN = "ui_text_scroll_up";
        public const string CHORD_SHIFT = "ui_text_scroll_down";

        public const Key AXIS_NEGATIVE_KEY = Key.F25;
        public const Key AXIS_POSITIVE_KEY = Key.F26;
        public const Key HELD_KEY = Key.F27;
        public const Key DOWN_KEY = Key.F28;
        public const Key CHANGE_KEY = Key.F29;
        public const Key TOGGLE_KEY = Key.F30;
        public const Key SHARED_KEY = Key.F31;
        public const Key CHORD_KEY = Key.F32;

        public static readonly (string Action, Key Key, bool Shift)[] Bindings =
        [
            (AXIS_NEGATIVE, AXIS_NEGATIVE_KEY, false),
            (AXIS_POSITIVE, AXIS_POSITIVE_KEY, false),
            (HELD, HELD_KEY, false),
            (DOWN, DOWN_KEY, false),
            (CHANGE, CHANGE_KEY, false),
            (TOGGLE, TOGGLE_KEY, false),
            (SHARED, SHARED_KEY, false),
            (CHORD_PLAIN, CHORD_KEY, false),
            (CHORD_SHIFT, CHORD_KEY, true),
        ];

        public List<float> AxisValues { get; } = new();
        public List<bool> Changes { get; } = new();
        public List<bool> Toggles { get; } = new();

        public int HeldCalls { get; private set; }
        public int DownCalls { get; private set; }
        public int SharedBlockedCalls { get; private set; }
        public int SharedWhilePausedCalls { get; private set; }
        public int PlainCalls { get; private set; }
        public int ChordCalls { get; private set; }

        [RunOnAxis(new[] { AXIS_NEGATIVE, AXIS_POSITIVE }, new[] { -1.0f, 1.0f })]
        [RunOnAxisGroup]
        public void OnAxis(double delta, float value)
        {
            AxisValues.Add(value);
        }

        [RunOnKey(HELD)]
        public void OnHeld(double delta)
        {
            ++HeldCalls;
        }

        [RunOnKeyDown(DOWN)]
        public void OnDown()
        {
            ++DownCalls;
        }

        [RunOnKeyChange(CHANGE)]
        public void OnChange(bool held)
        {
            Changes.Add(held);
        }

        [RunOnKeyToggle(TOGGLE)]
        public void OnToggle(bool state)
        {
            Toggles.Add(state);
        }

        [RunOnKeyDown(SHARED, Priority = 1)]
        public void OnSharedBlocked()
        {
            ++SharedBlockedCalls;
        }

        [RunOnKeyDown(SHARED, RunWhilePaused = true)]
        public void OnSharedWhilePaused()
        {
            ++SharedWhilePausedCalls;
        }

        [RunOnKey(CHORD_PLAIN)]
        public void OnPlain(double delta)
        {
            ++PlainCalls;
        }

        [RunOnKey(CHORD_SHIFT)]
        public void OnChord(double delta)
        {
            ++ChordCalls;
        }
    }
}
