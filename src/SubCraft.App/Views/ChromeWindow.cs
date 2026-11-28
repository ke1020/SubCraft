using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace SubCraft.Views;

/// <summary>无系统标题栏的窗口基类：圆角、标题栏拖动、双击最大化、6px 边缘缩放。</summary>
public class ChromeWindow : Window
{
    private const double ResizeMargin = 6;
    private const double TitleBarHeight = 44;
    private const double CornerRadiusValue = 12;

    private Border? _titleBar;
    private Border? _rootFrame;
    private Button? _minimize;
    private Button? _maximize;
    private Button? _close;
    private Control? _maxIcon;
    private Control? _restoreIcon;

    protected ChromeWindow()
    {
        WindowDecorations = WindowDecorations.None;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = -1;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        AddHandler(PointerPressedEvent, OnChromePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnChromePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        HookChrome();
        UpdateChromeState();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            UpdateChromeState();
        }
    }

    private void HookChrome()
    {
        if (_titleBar is not null)
        {
            return;
        }

        _titleBar = this.FindControl<Border>("PART_TitleBar");
        _rootFrame = this.FindControl<Border>("PART_RootFrame");
        _minimize = this.FindControl<Button>("PART_Minimize");
        _maximize = this.FindControl<Button>("PART_Maximize");
        _close = this.FindControl<Button>("PART_Close");
        _maxIcon = this.FindControl<Control>("PART_MaxIcon");
        _restoreIcon = this.FindControl<Control>("PART_RestoreIcon");

        if (_titleBar is not null)
        {
            _titleBar.PointerPressed += OnTitleBarPressed;
        }

        if (_minimize is not null)
        {
            _minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        }

        if (_maximize is not null)
        {
            _maximize.Click += (_, _) => ToggleMaximize();
        }

        if (_close is not null)
        {
            _close.Click += (_, _) => Close();
        }
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source && source.FindAncestorOfType<Button>() is not null)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        BeginMoveDrag(e);
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnChromePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (WindowState == WindowState.Maximized
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (point.Y < TitleBarHeight)
        {
            return;
        }

        var edge = DetectEdge(point, Bounds.Width, Bounds.Height);
        if (edge is null)
        {
            return;
        }

        BeginResizeDrag(edge.Value, e);
        e.Handled = true;
    }

    private void OnChromePointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (point.Y < TitleBarHeight)
        {
            Cursor = null;
            return;
        }

        var edge = DetectEdge(point, Bounds.Width, Bounds.Height);
        Cursor = edge switch
        {
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.NorthWest or WindowEdge.SouthEast => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast or WindowEdge.SouthWest => new Cursor(StandardCursorType.TopRightCorner),
            _ => null
        };
    }

    private static WindowEdge? DetectEdge(Point point, double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var left = point.X <= ResizeMargin;
        var right = point.X >= width - ResizeMargin;
        var top = point.Y <= ResizeMargin;
        var bottom = point.Y >= height - ResizeMargin;

        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest,
            (_, true, true, _) => WindowEdge.NorthEast,
            (true, _, _, true) => WindowEdge.SouthWest,
            (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.West,
            (_, true, _, _) => WindowEdge.East,
            (_, _, true, _) => WindowEdge.North,
            (_, _, _, true) => WindowEdge.South,
            _ => null
        };
    }

    private void UpdateChromeState()
    {
        var maximized = WindowState == WindowState.Maximized;
        if (_rootFrame is not null)
        {
            _rootFrame.CornerRadius = maximized ? default : new CornerRadius(CornerRadiusValue);
        }

        if (_maxIcon is not null)
        {
            _maxIcon.IsVisible = !maximized;
        }

        if (_restoreIcon is not null)
        {
            _restoreIcon.IsVisible = maximized;
        }
    }
}