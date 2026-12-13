#if TOOLS
using Godot;

namespace MeshAnvil.StaticBatch;

[Tool]
public partial class StaticBatchPlugin : EditorPlugin
{
    private const string HelpMenu = "MeshAnvil StaticBatch Help";

    public override void _EnterTree() => AddToolMenuItem(HelpMenu, Callable.From(ShowHelp));

    public override void _ExitTree() => RemoveToolMenuItem(HelpMenu);

    private void ShowHelp()
    {
        var dialog = new AcceptDialog
        {
            Title = "MeshAnvil StaticBatch",
            DialogText = "Call MeshAnvil.StaticBatch.StaticBatch.Merge(root) from a C# script at runtime. " +
                "Set no_batch metadata on subtrees that should stay unchanged. See the add-on README for examples.",
            Transient = true,
            Exclusive = true
        };
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(480, 180));
    }
}
#endif
