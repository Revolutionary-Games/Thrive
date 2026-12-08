using System;
using System.Reflection;
using GdUnit4;
using Godot;
using Test.Utils;
using static GdUnit4.Assertions;

/// <summary>
///   Checks that the macroscopic editor camera rotates with the pan keys by default and pans with them while the pan
///   mode key is held. The macroscopic editor also has a hidden cell editor that must not take the key presses.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MacroscopicEditorCameraKeyTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void PanKeysRotateCameraByDefault(bool reboundKeys)
    {
        using var controls = reboundKeys ?
            InputTestHelpers.TemporaryControls.DefaultsWithReboundEditorPanKeys() :
            InputTestHelpers.TemporaryControls.Defaults();

        RunWithCamera(camera =>
        {
            var startX = camera.XRotation;
            var startY = camera.YRotation;

            InputTestHelpers.HoldAction("e_pan_left");
            AssertThat(camera.YRotation).IsLess(startY);
            AssertThat(camera.XRotation).IsEqual(startX);

            InputTestHelpers.HoldAction("e_pan_up");
            AssertThat(camera.XRotation).IsLess(startX);

            AssertThat(GetPanOffset(camera)).IsEqual(Vector3.Zero);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PanKeysPanCameraWithPanModeHeld(bool reboundKeys)
    {
        using var controls = reboundKeys ?
            InputTestHelpers.TemporaryControls.DefaultsWithReboundEditorPanKeys() :
            InputTestHelpers.TemporaryControls.Defaults();

        RunWithCamera(camera =>
        {
            var startX = camera.XRotation;
            var startY = camera.YRotation;

            Input.ActionPress("e_pan_mode");
            try
            {
                // Holding the default pan mode key (shift) also sets the modifier on the pressed key
                InputTestHelpers.HoldAction("e_pan_left", shiftPressed: true);
                var afterLeft = GetPanOffset(camera);
                AssertThat(afterLeft.X).IsLess(0);

                InputTestHelpers.HoldAction("e_pan_up", shiftPressed: true);
                AssertThat(GetPanOffset(camera).Z).IsLess(afterLeft.Z);
            }
            finally
            {
                Input.ActionRelease("e_pan_mode");
            }

            AssertThat(camera.XRotation).IsEqual(startX);
            AssertThat(camera.YRotation).IsEqual(startY);
        });
    }

    private static Vector3 GetPanOffset(EditorCamera3D camera)
    {
        return (Vector3)typeof(EditorCamera3D).GetField("panOffset", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(camera)!;
    }

    /// <summary>
    ///   Sets up the editor camera along with the hidden cell editor component that is also in the macroscopic editor
    /// </summary>
    private static void RunWithCamera(Action<EditorCamera3D> test)
    {
        var camera = new EditorCamera3D { Current = true };
        var cellEditor = new CellEditorComponent { Visible = false };

        InputManager.RegisterReceiver(cellEditor);
        InputManager.RegisterReceiver(camera);

        try
        {
            test(camera);

            AssertThat(cellEditor.CameraPosition).IsEqual(Vector3.Zero);
        }
        finally
        {
            InputTestHelpers.UnregisterReceivers(camera, cellEditor);
            camera.Free();
            cellEditor.Free();
        }
    }
}
