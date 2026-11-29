using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SubCraft.Controls;

/// <summary>
/// 视频画面层。直接持有可变的 WriteableBitmap，并在帧版本变化时强制重绘，
/// 避免 Avalonia 的 Image 控件因 Source 引用不变而不刷新画面。
/// </summary>
public sealed class VideoSurface : Control
{
    public static readonly StyledProperty<IImage?> FrameProperty =
        AvaloniaProperty.Register<VideoSurface, IImage?>(nameof(Frame));

    public static readonly StyledProperty<int> FrameVersionProperty =
        AvaloniaProperty.Register<VideoSurface, int>(nameof(FrameVersion));

    public IImage? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public int FrameVersion
    {
        get => GetValue(FrameVersionProperty);
        set => SetValue(FrameVersionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == FrameProperty || change.Property == FrameVersionProperty)
        {
            InvalidateVisual();
        }

        base.OnPropertyChanged(change);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Frame is not { } frame)
        {
            return;
        }

        var source = frame.Size;
        if (source.Width <= 0 || source.Height <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width / source.Width, Bounds.Height / source.Height);
        var width = source.Width * scale;
        var height = source.Height * scale;
        var destination = new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);

        context.DrawImage(frame, new Rect(source), destination);
    }
}