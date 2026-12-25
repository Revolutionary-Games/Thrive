using System;
using System.Reflection;
using GdUnit4;
using Godot;
using Test.Utils;
using static GdUnit4.Assertions;

/// <summary>
///   Checks that the multicellular editor cameras pan with the (rebindable) pan keys. The multicellular editor has
///   two hex editor components and the hidden one must not take the key presses from the visible one.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MulticellularEditorKeyPanTests
{
    [TestCase]
    public void BodyPlanEditorPansWithDefaultPanKeys()
    {
        using var controls = InputTestHelpers.TemporaryControls.Defaults();
        RunWithEditors(false, AssertOnlyBodyPlanPans);
    }

    [TestCase]
    public void BodyPlanEditorPansWithReboundPanKeys()
    {
        using var controls = InputTestHelpers.TemporaryControls.DefaultsWithReboundEditorPanKeys();
        RunWithEditors(false, AssertOnlyBodyPlanPans);
    }

    [TestCase]
    public void BodyPlanEditorPansWithKeysInFullLayoutTab()
    {
        using var controls = InputTestHelpers.TemporaryControls.Defaults();
        RunWithEditors(true, AssertOnlyBodyPlanPans);
    }

    [TestCase]
    public void BodyPlanEditorPansWithReboundKeysInFullLayoutTab()
    {
        using var controls = InputTestHelpers.TemporaryControls.DefaultsWithReboundEditorPanKeys();
        RunWithEditors(true, AssertOnlyBodyPlanPans);
    }

    [TestCase]
    public void CellTypeEditorPansWithKeysWhenBodyPlanEditorIsHidden()
    {
        using var controls = InputTestHelpers.TemporaryControls.Defaults();
        RunWithEditors(false, (bodyPlan, cellEditor) =>
        {
            bodyPlan.Visible = false;
            cellEditor.Visible = true;

            AssertPansInAllDirections(() => cellEditor.CameraPosition);
            AssertThat(bodyPlan.CameraPosition).IsEqual(Vector3.Zero);
        });
    }

    private static void AssertOnlyBodyPlanPans(CellBodyPlanEditorComponent bodyPlan, CellEditorComponent cellEditor)
    {
        AssertPansInAllDirections(() => bodyPlan.CameraPosition);

        // The hidden component in the same editor must not have reacted
        AssertThat(cellEditor.CameraPosition).IsEqual(Vector3.Zero);
    }

    private static void AssertPansInAllDirections(Func<Vector3> getPosition)
    {
        var start = getPosition();
        InputTestHelpers.HoldAction("e_pan_left");
        var afterLeft = getPosition();
        AssertThat(afterLeft.X).IsLess(start.X);
        AssertThat(afterLeft.Z).IsEqual(start.Z);

        InputTestHelpers.HoldAction("e_pan_right");
        var afterRight = getPosition();
        AssertThat(afterRight.X).IsGreater(afterLeft.X);
        AssertThat(afterRight.Z).IsEqual(start.Z);

        InputTestHelpers.HoldAction("e_pan_up");
        var afterUp = getPosition();
        AssertThat(afterUp.Z).IsLess(afterRight.Z);
        AssertThat(afterUp.X).IsEqual(afterRight.X);

        InputTestHelpers.HoldAction("e_pan_down");
        var afterDown = getPosition();
        AssertThat(afterDown.Z).IsGreater(afterUp.Z);
        AssertThat(afterDown.X).IsEqual(afterRight.X);

        // Releasing the keys must stop the panning
        InputTestHelpers.ProcessFrames(3);
        AssertThat(getPosition()).IsEqual(afterDown);
    }

    /// <summary>
    ///   Sets up the two hex editor components the multicellular editor has. Both are registered for input like when
    ///   they are in the scene tree, but only the body plan editor is visible.
    /// </summary>
    private static void RunWithEditors(bool fullLayoutTab,
        Action<CellBodyPlanEditorComponent, CellEditorComponent> test)
    {
        var bodyPlan = new CellBodyPlanEditorComponent();
        var cellEditor = new CellEditorComponent();

        bodyPlan.Visible = true;
        cellEditor.Visible = false;

        if (fullLayoutTab)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(CellBodyPlanEditorComponent).GetField("selectedSelectionMenuTab", flags)!.SetValue(bodyPlan,
                CellBodyPlanEditorComponent.SelectionMenuTab.Layout);
            typeof(CellBodyPlanEditorComponent).GetField("layoutPreviewActive", flags)!.SetValue(bodyPlan, true);
        }

        InputManager.RegisterReceiver(cellEditor);
        InputManager.RegisterReceiver(bodyPlan);

        try
        {
            test(bodyPlan, cellEditor);
        }
        finally
        {
            InputTestHelpers.UnregisterReceivers(bodyPlan, cellEditor);
            bodyPlan.Free();
            cellEditor.Free();
        }
    }
}
