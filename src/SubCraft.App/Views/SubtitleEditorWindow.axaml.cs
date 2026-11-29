using System;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using SubCraft.Services;
using SubCraft.ViewModels;
using SubCraft.Views;

namespace SubCraft.Views;

public partial class SubtitleEditorWindow : ChromeWindow
{
    private readonly DispatcherTimer _playTimer;
    private SubtitleEditorViewModel? _viewModel;

    public IAppSettingsStore? SettingsStore { get; set; }
    private DateTime _lastTick;
    private bool _draggingCueSplitter;
    private bool _draggingTimelineSplitter;
    private Point _splitterOrigin;

    public SubtitleEditorWindow()
    {
        InitializeComponent();

        _playTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, OnPlayTick);
        SeekSlider.ValueChanged += OnSeekSliderValueChanged;

        Timeline.SeekRequested += (_, seconds) => _viewModel?.Seek(seconds);
        Timeline.CueSelected += (_, id) => _viewModel?.SelectCue(id);
        Timeline.CueAdjusted += (_, adjustment) =>
            _viewModel?.AdjustCue(adjustment.Id, adjustment.Mode, adjustment.Start, adjustment.End);
        Timeline.CueDragCompleted += (_, _) => _viewModel?.CommitTimelineEdit();
        Timeline.CueDeleteRequested += (_, id) => _viewModel?.DeleteCue(id);
        Timeline.CueNudgeRequested += (_, nudge) =>
            _viewModel?.NudgeCue(nudge.Id, nudge.Mode, nudge.DeltaSeconds);
        Timeline.UndoRequested += (_, _) => RunHistory(undo: true);
        Timeline.RedoRequested += (_, _) => RunHistory(undo: false);
        Timeline.ScrubStarted += (_, _) => _viewModel?.BeginScrub();
        Timeline.ScrubCompleted += (_, _) => _viewModel?.EndScrub();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as SubtitleEditorViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        base.OnDataContextChanged(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (SettingsStore is { } settings)
        {
            settings.Changed -= OnSettingsStoreChanged;
        }

        _playTimer.Stop();
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Dispose();
            _viewModel = null;
        }

        base.OnClosed(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (SettingsStore is { } settings)
        {
            ApplyWindowBounds(settings.Current);
            settings.Changed += OnSettingsStoreChanged;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        SaveWindowBounds();
        base.OnClosing(e);
    }

    private void OnSettingsStoreChanged(object? sender, AppSettings settings)
        => ApplyWindowBounds(settings);

    private void ApplyWindowBounds(AppSettings settings)
    {
        if (settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
            return;
        }

        WindowState = WindowState.Normal;
        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);

        if (settings.WindowX is not { } x || settings.WindowY is not { } y)
        {
            return;
        }

        var point = new PixelPoint((int)x, (int)y);
        if (Screens?.ScreenFromPoint(point) is not null)
        {
            Position = point;
        }
    }

    private void SaveWindowBounds()
    {
        if (SettingsStore is not { } settings)
        {
            return;
        }

        var current = settings.Current;
        current.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            current.WindowWidth = Width;
            current.WindowHeight = Height;
            current.WindowX = Position.X;
            current.WindowY = Position.Y;
        }

        settings.Save();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SubtitleEditorViewModel.IsPlaying) || _viewModel is null)
        {
            return;
        }

        if (_viewModel.IsPlaying)
        {
            _lastTick = DateTime.UtcNow;
            _playTimer.Start();
        }
        else
        {
            _playTimer.Stop();
        }
    }

    private void OnPlayTick(object? sender, EventArgs e)
    {
        if (_viewModel is not { IsPlaying: true })
        {
            _playTimer.Stop();
            return;
        }

        var now = DateTime.UtcNow;
        var elapsed = (now - _lastTick).TotalSeconds;
        _lastTick = now;
        _viewModel.Tick(elapsed);
    }

    private void OnSeekSliderValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (Math.Abs(e.NewValue - _viewModel.Position) > 0.001)
        {
            _viewModel.Seek(e.NewValue);
        }
    }

    private void OnSaveAsSrtClick(object? sender, RoutedEventArgs e)
        => _viewModel?.SaveAsCommand.Execute("Srt");

    private void OnSaveAsVttClick(object? sender, RoutedEventArgs e)
        => _viewModel?.SaveAsCommand.Execute("Vtt");

    private void OnSaveAsAssClick(object? sender, RoutedEventArgs e)
        => _viewModel?.SaveAsCommand.Execute("Ass");

    private void OnCueTextGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (_viewModel is null || sender is not Control { DataContext: SubtitleCueItemViewModel cue })
        {
            return;
        }

        _viewModel.SelectedCue = cue;
        _viewModel.BeginTextEdit(cue);
    }

    private void OnCueTextLostFocus(object? sender, RoutedEventArgs e)
        => _viewModel?.EndTextEdit();

    private void OnCueSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _draggingCueSplitter = true;
        _splitterOrigin = e.GetPosition(this);
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void OnTimelineSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _draggingTimelineSplitter = true;
        _splitterOrigin = e.GetPosition(this);
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (!_draggingCueSplitter && !_draggingTimelineSplitter)
        {
            return;
        }

        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var current = e.GetPosition(this);
        if (_draggingCueSplitter)
        {
            viewModel.CuePanelWidth = Math.Clamp(
                viewModel.CuePanelWidth + _splitterOrigin.X - current.X, 300, 720);
        }

        if (_draggingTimelineSplitter)
        {
            viewModel.TimelineHeight = Math.Clamp(
                viewModel.TimelineHeight + _splitterOrigin.Y - current.Y, 72, 320);
        }

        _splitterOrigin = current;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        _draggingCueSplitter = false;
        _draggingTimelineSplitter = false;
        e.Pointer.Capture(null);
    }

    private void RunHistory(bool undo)
    {
        var command = undo ? _viewModel?.UndoCommand : _viewModel?.RedoCommand;
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    private void OnOpenLicensesClick(object? sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            var assembly = typeof(SubtitleEditorWindow).Assembly.GetName().Name;
            using var stream = AssetLoader.Open(new Uri($"avares://{assembly}/THIRD-PARTY-NOTICES.md"));
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch
        {
            text = "第三方许可信息请查看安装目录下的 THIRD-PARTY-NOTICES.md 与 LICENSES 目录。";
        }

        var window = new Window
        {
            Title = "开源许可 / Third-Party Licenses",
            Width = 760,
            Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#0B0D12")),
            Content = new ScrollViewer
            {
                Content = new SelectableTextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.Parse("#E8EBF2")),
                    Margin = new Thickness(18),
                    FontSize = 12,
                },
            },
        };

        if (Icon is not null)
        {
            window.Icon = Icon;
        }

        _ = window.ShowDialog(this);
    }
}