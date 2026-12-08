using Godot;

/// <summary>
///   Button for entering editor in creature stages
/// </summary>
public partial class EditorEntryButton : TextureButton
{
    private static readonly Color FilledTint = new(1, 1, 1, 1);
    private static readonly Color AmmoniaTint = new(1, 0.62f, 0.12f, 1);
    private static readonly Color PhosphateTint = new(0.69f, 0.42f, 1, 1);

#pragma warning disable CA2213
    [Export]
    private Texture2D ammoniaBW = null!;

    [Export]
    private Texture2D phosphatesBW = null!;

    [Export]
    private Texture2D ammoniaInv = null!;

    [Export]
    private Texture2D phosphatesInv = null!;

    [Export]
    private Texture2D gameteButtonNormal = null!;

    [Export]
    private Texture2D gameteButtonPressed = null!;

    [Export]
    private Texture2D gameteButtonHover = null!;

    [Export]
    private Texture2D gameteButtonDisabled = null!;

    [Export]
    private Control readyPrompt = null!;

    [Export]
    private TextureRect highlight = null!;

    [Export]
    private AnimationPlayer buttonAnimationPlayer = null!;

    [Export]
    private TextureRect ammoniaIcon = null!;

    [Export]
    private TextureProgressBar ammoniaReproductionBar = null!;

    [Export]
    private TextureRect phosphateIcon = null!;

    [Export]
    private TextureProgressBar phosphateReproductionBar = null!;

    [Export]
    private Control reproductionBar = null!;

    [Export]
    private PointLight2D editorButtonFlash = null!;

    private Texture2D? originalButtonNormal;
    private Texture2D? originalButtonPressed;
    private Texture2D? originalButtonHover;
    private Texture2D? originalButtonDisabled;
#pragma warning restore CA2213

    public void SetEditorButtonFlashEffect(bool enabled)
    {
        editorButtonFlash.Visible = enabled;
    }

    public void UpdateReproductionProgressBars(float fractionOfAmmonia, float fractionOfPhosphates)
    {
        ammoniaReproductionBar.Value = fractionOfAmmonia * ammoniaReproductionBar.MaxValue;
        phosphateReproductionBar.Value = fractionOfPhosphates * phosphateReproductionBar.MaxValue;

        // When ready to reproduce, the reproduction dialog controls the bar styles
        if (!Disabled)
            return;

        // Progress can also be lost (for example, in multicellular when a cell is lost), so the bars need to be able
        // to go back to the not-full style
        SetAmmoniaBarFilled(fractionOfAmmonia >= 1.0f);
        SetPhosphateBarFilled(fractionOfPhosphates >= 1.0f);
    }

    public void ShowReproductionDialog()
    {
        Disabled = false;
        highlight.Show();
        SetPhosphateBarFilled(true);
        SetAmmoniaBarFilled(true);
        buttonAnimationPlayer.Play("EditorButtonFlash");

        readyPrompt.Visible = true;
    }

    public void HideReproductionDialog()
    {
        if (!Disabled)
            Disabled = true;

        highlight.Hide();
        reproductionBar.Show();
        SetPhosphateBarFilled(false);
        SetAmmoniaBarFilled(false);
        buttonAnimationPlayer.Stop();

        readyPrompt.Visible = false;
    }

    public void SetNormalStyle()
    {
        // If not changed away from a special style, do nothing
        if (originalButtonNormal == null)
            return;

        TextureNormal = originalButtonNormal;
        TexturePressed = originalButtonPressed;
        TextureHover = originalButtonHover;
        TextureDisabled = originalButtonDisabled;
    }

    public void SetGameteStyle()
    {
        RememberNormalStyle();

        TextureNormal = gameteButtonNormal;
        TexturePressed = gameteButtonPressed;
        TextureHover = gameteButtonHover;
        TextureDisabled = gameteButtonDisabled;
    }

    private void UpdateReproductionProgress(float newAmmoniaValue, float newPhosphateValue)
    {
        ammoniaReproductionBar.Value = newAmmoniaValue;
        phosphateReproductionBar.Value = newPhosphateValue;
    }

    private void SetAmmoniaBarFilled(bool filled)
    {
        ammoniaReproductionBar.TintProgress = filled ? FilledTint : AmmoniaTint;
        ammoniaIcon.Texture = filled ? ammoniaBW : ammoniaInv;
    }

    private void SetPhosphateBarFilled(bool filled)
    {
        phosphateReproductionBar.TintProgress = filled ? FilledTint : PhosphateTint;
        phosphateIcon.Texture = filled ? phosphatesBW : phosphatesInv;
    }

    private void OnEditorButtonMouseEnter()
    {
        if (Disabled)
            return;

        highlight.Hide();
        buttonAnimationPlayer.Stop();
    }

    private void OnEditorButtonMouseExit()
    {
        if (Disabled)
            return;

        highlight.Show();
        buttonAnimationPlayer.Play();
    }

    private void RememberNormalStyle()
    {
        if (originalButtonNormal != null)
            return;

        originalButtonNormal = TextureNormal;
        originalButtonPressed = TexturePressed;
        originalButtonHover = TextureHover;
        originalButtonDisabled = TextureDisabled;
    }
}
