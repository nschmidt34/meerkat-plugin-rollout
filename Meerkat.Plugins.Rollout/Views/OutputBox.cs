using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;

namespace Meerkat.Plugins.Rollout.Views;

/// <summary>
/// What a program printed: it can be selected and scrolled. It shows the beginning, or with
/// <see cref="Follow"/> what comes in.
/// </summary>
public sealed class OutputBox : Border
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<OutputBox, string?>(nameof(Text));

    public static readonly StyledProperty<bool> FollowProperty = AvaloniaProperty.Register<OutputBox, bool>(nameof(Follow));

    private readonly SelectableTextBlock _text = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;

    public OutputBox()
    {
        _scroll = new ScrollViewer { Content = _text, MaxHeight = 260, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Child = _scroll;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 6);
        this[!BackgroundProperty] = this.GetResourceObservable("Overlay.SurfaceSolid").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("Overlay.Border").ToBinding();
        _text[!TextBlock.FontFamilyProperty] = _text.GetResourceObservable("Overlay.MonoFont").ToBinding();
        _text[!TextBlock.ForegroundProperty] = _text.GetResourceObservable("Overlay.Text").ToBinding();
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool Follow
    {
        get => GetValue(FollowProperty);
        set => SetValue(FollowProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            _text.Text = Text;
        }

        if (change.Property == TextProperty || change.Property == FollowProperty)
        {
            Dispatcher.UIThread.Post(() => (Follow ? (Action)_scroll.ScrollToEnd : _scroll.ScrollToHome)(), DispatcherPriority.Background);
        }
    }
}
