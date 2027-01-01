using System.Windows;
using YukkuriMovieMaker.Commons;

namespace DragCameraPlugin;

internal sealed class CameraPadEditorAttribute : PropertyEditorAttribute2
{
    public CameraPadEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
        IsMultiEditing = false;
    }

    public override FrameworkElement Create() => new CameraPad();

    public override void SetBindings(FrameworkElement control, ItemProperty[] itemProperties)
    {
        if (control is CameraPad pad && itemProperties.Length > 0)
            pad.SetTarget(itemProperties[0].PropertyOwner as DragCameraEffect);
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is CameraPad pad)
            pad.SetTarget(null);
    }
}
