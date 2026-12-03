using Avalonia;
using Avalonia.Controls;
using Meerkat.Plugins.Rollout.ViewModels;

namespace Meerkat.Plugins.Rollout.Views;

public partial class RolloutView : UserControl
{
    public RolloutView() => InitializeComponent();

    // A preview may have become too old while nobody looked.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as RolloutViewModel)?.Update();
    }
}
