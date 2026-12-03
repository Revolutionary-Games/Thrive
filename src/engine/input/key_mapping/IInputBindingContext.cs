/// <summary>
///   Gives a binding or action row access to its group and the editor that owns it.
/// </summary>
internal interface IInputBindingContext
{
    public InputBindingGroup? Group { get; }

    public InputBindingEditor? Editor
    {
        get
        {
            var group = Group;
            if (group != null && group.AssociatedEditor.TryGetTarget(out var editor))
                return editor;

            return null;
        }
    }
}
