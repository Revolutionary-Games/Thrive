The input system
================

This document describes the custom input system in Thrive.
The system uses C# Attributes attached to methods to call the correct code when the user does
an input action.

How to use attributes
---------------------

To apply an attribute to a method, you need to add a code line like this before a method: 
```csharp
[OneOfTheInputAttributes(parameters)]
```

The different available attributes and their parameters are described below.


You can read more about C# attributes 
[here](https://docs.microsoft.com/en-us/dotnet/csharp/programming-guide/concepts/attributes/).

The available input attributes
------------------------------

| Attribute | Description | Parameters | Method parameters | Multiple |
| --------- | ----------- | ---------- | ----------------- | -------- |
| RunOnKey  | Fires repeatedly when the input is held down | input : string | delta : double | yes |
| RunOnKeyChange | Fires once when the input is pressed or released | input : string | state : bool | yes |
| RunOnKeyDown | Fires once when the input is pressed | input : string | none | yes |
| RunOnKeyUp | Fires once when the input is released | input : string | none | yes |
| RunOnKeyToggle | Fires once when the input is pressed and provides an alternating bool | input : string | state : bool | yes |
| RunOnAxis | Fires repeatedly when one of the axis members is held down. Every axis member has a value associated with it. The average of the pressed values is given to the method | inputs : string[]<br> values : float[] | delta : double<br> value : float | yes |
| RunOnAxisGroup | Combines multiple RunOnAxis. Used when you want to combine multiple axes and want to differentiate between them | none | delta : float<br>value1 : float<br>value2 : float... | no |

- **Attribute** is the name of the attribute
- **Parameters** are the parameters you have to provide to the attribute
- **Method** parameters are the parameters the method you are applying this attribute to has to have. You can name the parameters however you want.
- **Multiple** describes if you can attach this attribute to the same method multiple times.

Input receiving instance management
-----------------------------------
If the method is **static**, you don't have to worry about instance management.

If the method is **not static** you must do one of the following:

- inherit from `NodeWithInput` if your class needs to inherit from `Godot.Node` **or**
- inherit from `ControlWithInput` if your class needs to inherit from `Godot.Control` **or**
- add `InputManager.RegisterReceiver(this)` to your `\_EnterTree` and `InputManager.UnregisterReceiver(this)` to your `\_ExitTree`

If instances can be temporarily inactive (for example, hidden editor tabs), implement
`IConditionalInputReceiver`. Key presses are not given to an input attribute when all of its
receivers are inactive, so it can't consume an input meant for another receiver. This matters
especially for `RunOnKey` and `RunOnAxis` based inputs, which consume a key press before their
method is called, so the method can't reject the input itself.

InvokeAlsoWithNoInput
---------------------

`RunOnAxis` and `RunOnAxisGroup` both have the `InvokeAlsoWithNoInput` property.

You can set that property like this: 
```csharp
[RunOnAxisGroup(InvokeAlsoWithNoInput = true)]
```
or
```csharp
[RunOnAxis(InvokeAlsoWithNoInput = true)]
```

By default this property is false.

This property defines if the method should be called with the default value even when no axis 
input is pressed. The default value is the average of all given values.

If `RunOnAxisGroup` attribute is found on a method, all other `InvokeAlsoWithNoInput` 
values are ignored as the axis group overwrites them.

OnlyUnhandled
-------------

Every `InputAttribute` has the `OnlyUnhandled` property.

By default this property is true.

This property defines if the method should be called even if the Input was already marked as handled.

RunWhilePaused
--------------

Input attribute callbacks don't run while the game is paused.
Set `RunWhilePaused = true` on a binding that needs to work during a pause.

```csharp
[RunOnKeyDown("g_pause", RunWhilePaused = true)]
```

For grouped axes, set this property on `RunOnAxisGroup`.

Bindings blocked by the pause still track which keys are held. A key that is held
when the game resumes works right away, whether it was held through the whole pause
or pressed during it. One-time callbacks, such as `RunOnKeyDown`, `RunOnKeyUp` and
`RunOnKeyToggle`, are not run later for presses or releases that happened during the
pause, and a key that is pressed and released during the pause does nothing.
A `RunOnKeyChange` binding gets one callback on resume if the key state is different
from what it last reported.

A blocked binding never consumes input. A key press it takes is not given to other
blocked bindings (the same as without a pause), but it still reaches the bindings
that run while paused and the GUI.

Priority
--------

Every `InputAttribute` has the `Priority` property.

By default this property is 0.

Within each input phase, the input manager tries matching keyboard and mouse button
bindings that require more modifiers first. For example, Shift+F3 takes precedence over
F3 while Shift is held.
An extra held modifier still allows a simpler binding to match when nothing more specific
consumes the press.

Releasing a required modifier ends a held chord. To activate the simpler binding,
release and press its key or mouse button again.

For equally specific bindings, the input manager tries methods with higher `Priority`
values first. It continues to the next method if the current one has no active receiver
or leaves the press unconsumed.

Cursor (captured mouse) input
-----------------------------

`RunOnAxis` can also be driven by mouse movement, which is used for camera look
controls. Mouse movement is only read while the mouse is captured (see
`MouseCaptureManager`), so these inputs do nothing while the cursor is visible and free.

A mouse direction is added to an axis by putting a special input name, made from
`RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX` and a
`RunOnRelativeMouseAttribute.CapturedMouseAxis` value (`Left`, `Right`, `Up`, or
`Down`), in the input name list. Mouse input names don't count as axis members of their
own: each one must be placed **directly before** a normal input name, and it then shares
that input's value. Because of this, the values array only has entries for the normal
inputs. An exception is thrown if a mouse input name is not followed by a normal input
name.

```csharp
[RunOnAxis(new[]
    {
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Right),
        "g_look_yaw_negative",
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Left),
        "g_look_yaw_positive",
    }, new[] { -1.0f, 1.0f })]
public void OnYaw(double delta, float value) {}
```

Here moving the mouse right acts like `g_look_yaw_negative` (value `-1.0f`) and moving
the mouse left acts like `g_look_yaw_positive` (value `1.0f`). The value given to the
method is the axis member value multiplied by the strength of the input. For mouse
input, the strength is the distance (in pixels) the mouse moved in the latest mouse
motion event, so the result is not limited to the range of `-1` to `1`. Mouse movement
is consumed when it is read, so it is reported only once instead of every frame like a
held key.

Mouse input values are also scaled by the window size according to the
`ScaleMouseInputByWindowSize` setting.

### Look mode

Axes used for turning a camera should set the `Look` property to
`RunOnAxisAttribute.LookMode.Yaw` or `RunOnAxisAttribute.LookMode.Pitch`.
This makes the axis apply the player's look sensitivity and invert look settings.
Mouse and non-mouse (keyboard and controller) inputs use separate settings.

Mouse movement is already a distance moved during the frame, while a held key or
controller stick gives a rate. To make them work together, in look mode the non-mouse
input values are pre-multiplied with the frame delta (mouse input values are not).
Because of this, the method should not multiply the received value by delta again, and
the delta parameter can be left out by setting `InvokeWithDelta = false` on the
`RunOnAxisGroup`. This pre-multiplication can be disabled with
`AllowLookBasedDeltaPreMultiply = false`.

The full yaw and pitch camera look setup (used for example in
`PlayerMacroscopicInput` and `FreeViewCamera`) looks like this:

```csharp
[RunOnAxis(new[]
    {
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Right),
        "g_look_yaw_negative",
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Left),
        "g_look_yaw_positive",
    }, new[] { -1.0f, 1.0f },
    Look = RunOnAxisAttribute.LookMode.Yaw)]
[RunOnAxis(new[]
    {
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Down),
        "g_look_pitch_negative",
        RunOnKeyAttribute.CAPTURED_MOUSE_AS_AXIS_PREFIX +
        nameof(RunOnRelativeMouseAttribute.CapturedMouseAxis.Up),
        "g_look_pitch_positive",
    }, new[] { -1.0f, 1.0f },
    Look = RunOnAxisAttribute.LookMode.Pitch)]
[RunOnAxisGroup(InvokeAlsoWithNoInput = false, InvokeWithDelta = false)]
public void OnLook(float yawMovement, float pitchMovement)
{
    // No delta multiplication here, the look mode has already handled that
    RotateCamera(yawMovement, pitchMovement);
}
```

The look actions such as `g_look_yaw_negative` can be bound to keys or a controller
stick, so this single method handles mouse, keyboard, and controller camera turning.

Examples
--------

```csharp
public class FPSCounter : ControlWithInput
{
  [RunOnKeyDown("toggle_FPS", OnlyUnhandled = false)]
  public void ToggleFps() {}
}
```

The ToggleFps method gets called whenever the `toggle_FPS` action is pressed (determined by 
the current key bindings).
The ToggleFps method even gets called if something else already consumed this event.

---

```csharp
public class FPSCounter
{
  [RunOnKeyDown("toggle_FPS", OnlyUnhandled = false)]
  public static void ToggleFps() {}
}
```

This method also gets called whenever the `toggle_FPS` action gets pressed. 
Notice that no inheritation is required.

---

```csharp
public class MicrobeCamera : Camera
{
  public override void _EnterTree()
  {
    InputManager.RegisterReceiver(this);
    base._EnterTree();
  }

  public override void _ExitTree()
  {
    InputManager.UnregisterReceiver(this);
    base._ExitTree();
  }

  [RunOnAxis(new[] { "g_zoom_in", "g_zoom_out" }, new[] { -1.0f, 1.0f })]
  public void Zoom(double delta, float value) {}
}
```

The Zoom method gets called when `g_zoom_in` or `g_zoom_out` gets pressed. 
Via the `value` parameter you know if the user pressed wants to zoom in or out.

The `-1.0f` belongs to the `g_zoom_in` and the `1.0f` belongs to the `g_zoom_out`.

Because there is no input class ready for Camera we have to write the logic ourself.

---

```csharp
public class MicrobeCamera
{
  [RunOnAxis(new[] { "g_zoom_in", "g_zoom_out" }, new[] { -1.0f, 1.0f })]
  [RunOnAxis(new[] { "g_zoom_in_fast", "g_zoom_out_fast" }, new[] { -3.0f, 3.0f })]
  public void Zoom(double delta, float value) {}
}
```

The instance management is omitted in this example.

This example is valid as well. Using the value you know in which direction and how fast 
you should zoom the camera

---

```csharp
public class MicrobeCamera
{

  [RunOnAxis(new[] { "g_zoom_in", "g_zoom_out", "g_zoom_in_fast", "g_zoom_out_fast" }, 
      new[] { -1.0f, 1.0f, -3.0f, 3.0f })]
  public void Zoom(double delta, float value) {}
}
```

This example is almost the same as the example above. The only difference is when pressing 
inputs like for example `g_zoom_out` and `g_zoom_in_fast` together.

Using the last example the method will get called two separate times, once with 
`1.0f` and once with `-3.0f`. Using this example the method will get called only once with 
`-1.0f` (the average of 1.0f and -3.0f).

With a correct implementation utilizing delta, this difference should not matter.

---

```csharp
public class PlayerMicrobeInput : NodeWithInput
{
  [RunOnAxis(new[] { "g_move_forward", "g_move_backwards" }, new[] { -1.0f, 1.0f })]
  [RunOnAxis(new[] { "g_move_left", "g_move_right" }, new[] { -1.0f, 1.0f })]
  public void OnMovement(double delta, float value) {}
}
```

This example would theoretically work, but would not make sense, because you cannot 
differentiate between forward/backward input and left/right input.

The correct way of implementing this would be this:
```csharp
public class PlayerMicrobeInput : NodeWithInput
{
  [RunOnAxis(new[] { "g_move_forward", "g_move_backwards" }, new[] { -1.0f, 1.0f })]
  [RunOnAxis(new[] { "g_move_left", "g_move_right" }, new[] { -1.0f, 1.0f })]
  [RunOnAxisGroup]
  public void OnMovement(double delta, float forwardBackwardMovement, float leftRightMovement) {}
}
```

Using `RunOnAxisGroup` you can differentiate between forward/backward input and left/right 
input.

---

```csharp
public class FPSCounter : ControlWithInput
{
    [RunOnKeyToggle("toggle_FPS", OnlyUnhandled = false)]
    public void ToggleFps(bool state)
    {
        Visible = state;
    }
}
```

This example allows you to toggle the visibility of a control each time the user presses one button.
