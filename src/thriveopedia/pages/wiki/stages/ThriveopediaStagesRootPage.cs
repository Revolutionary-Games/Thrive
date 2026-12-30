using Godot;

/// <summary>
///   Parent page for stage pages in the Thriveopedia. Content comes from the stages category in the online wiki. Also
///   contains buttons linking to all stage pages.
/// </summary>
public partial class ThriveopediaStagesRootPage : ThriveopediaWikiPage
{
#pragma warning disable CA2213
    [Export]
    private HFlowContainer stageListContainer = null!;
#pragma warning restore CA2213

    public override string ParentPageName => "WikiRoot";

    public override void _Ready()
    {
        base._Ready();

        foreach (var stage in SimulationParameters.Instance.GetWiki().Stages)
        {
            // The text is a translation key, so Godot automatically keeps it up to date when the language changes
            stageListContainer.AddChild(new TextPageLinkButton
            {
                CustomMinimumSize = new Vector2(250, 40),
                Text = stage.Name,
                PageName = stage.InternalName,
            });
        }
    }
}
