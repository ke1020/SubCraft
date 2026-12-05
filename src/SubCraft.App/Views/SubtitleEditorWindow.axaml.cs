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
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private bool _suppressFontQuerySync;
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

        // ListBox 自己会把 PointerPressed 标记为已处理，这里必须带上 handledEventsToo 才收得到
        AssFontList.AddHandler(PointerPressedEvent, OnAssFontListPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);

        HookDragDrop();
    }

    private void HookDragDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnWindowDragOver);
        DragDrop.AddDragLeaveHandler(this, OnWindowDragLeave);
        DragDrop.AddDropHandler(this, OnWindowDrop);
    }

    private static IReadOnlyList<string> GetDroppedPaths(DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(DataFormat.File))
        {
            return [];
        }

        if (e.DataTransfer.TryGetFiles() is not { } files)
        {
            return [];
        }

        var paths = new List<string>();
        foreach (var item in files)
        {
            if (item.TryGetLocalPath() is { } path)
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        var canAccept = _viewModel is not null && _viewModel.CanAcceptDrop(GetDroppedPaths(e));
        if (_viewModel is not null)
        {
            _viewModel.IsDragOver = canAccept;
        }

        e.DragEffects = canAccept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDragLeave(object? sender, DragEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.IsDragOver = false;
        }
    }

    private async void OnWindowDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var paths = GetDroppedPaths(e);
        viewModel.IsDragOver = false;
        if (paths.Count == 0 || !viewModel.CanAcceptDrop(paths))
        {
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        try
        {
            await viewModel.HandleDroppedFilesAsync(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            viewModel.ErrorMessage = ex.Message;
        }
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
            ApplyDragBlur(_viewModel.IsDragOver);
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
        if (_viewModel is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(SubtitleEditorViewModel.IsPlaying):
                if (_viewModel.IsPlaying)
                {
                    _lastTick = DateTime.UtcNow;
                    _playTimer.Start();
                }
                else
                {
                    _playTimer.Stop();
                }

                break;
            case nameof(SubtitleEditorViewModel.IsDragOver):
                ApplyDragBlur(_viewModel.IsDragOver);
                break;
        }
    }

    /// <summary>拖拽期间对标题栏与编辑器背景做轻度模糊，模拟 css blur。</summary>
    private void ApplyDragBlur(bool enabled)
    {
        if (this.FindControl<Control>("PART_TitleBar") is { } titleBar)
        {
            titleBar.Effect = enabled ? new BlurEffect { Radius = 12 } : null;
        }

        if (this.FindControl<Control>("PART_EditorRoot") is { } editorRoot)
        {
            editorRoot.Effect = enabled ? new BlurEffect { Radius = 12 } : null;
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

    private void OnClearWorkspaceCancelClick(object? sender, RoutedEventArgs e)
        => ClearWorkspaceButton.Flyout?.Hide();

    private void OnClearWorkspaceConfirmClick(object? sender, RoutedEventArgs e)
    {
        ClearWorkspaceButton.Flyout?.Hide();
        _viewModel?.ClearWorkspaceCommand.Execute(null);
    }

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

    /// <summary>字体搜索框输入变化：刷新候选并展开下拉（有候选时才展开）。</summary>
    private void OnAssFontQueryTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressFontQuerySync || _viewModel is not { } viewModel || AssFontPopup is null)
        {
            return;
        }

        // 绑定初始化也会改文本；此时输入框没焦点、下拉没展开，不必枚举系统字体。
        if (!AssFontQueryBox.IsFocused && !AssFontPopup.IsOpen)
        {
            return;
        }

        viewModel.RefreshAssFontMatches();
        AssFontPopup.IsOpen = viewModel.AssFontMatches.Count > 0 && AssFontQueryBox.IsFocused;
    }

    /// <summary>右侧下拉按钮：展开全部字体并高亮当前字体；再次点击收起。</summary>
    private void OnAssFontDropDownClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (AssFontPopup.IsOpen)
        {
            AssFontPopup.IsOpen = false;
            return;
        }

        viewModel.ShowAllAssFonts();
        if (viewModel.AssFontMatches.Count == 0)
        {
            return;
        }

        AssFontPopup.IsOpen = true;
        AssFontQueryBox.Focus();
        AssFontQueryBox.SelectAll();

        // 高亮并滚动到当前字体，方便在长列表里找到现在用的那一项
        AssFontList.SelectedItem = viewModel.SelectedAssFont;
        var index = viewModel.AssFontMatches.IndexOf(viewModel.SelectedAssFont);
        AssFontList.SelectedIndex = index;
        if (index >= 0)
        {
            AssFontList.ScrollIntoView(index);
        }
    }

    /// <summary>下拉项的按下即完成选择：文本恢复成选中的字体名并收起下拉。</summary>
    private void OnAssFontListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual source)
        {
            return;
        }

        if (source.FindAncestorOfType<ListBoxItem>(includeSelf: false)?.DataContext is string font)
        {
            ApplyAssFont(font);
            e.Handled = true;
        }
    }

    /// <summary>输入框里的键盘操作：上下选候选、回车确认、Esc 还原。</summary>
    private void OnAssFontQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down when AssFontPopup.IsOpen:
                AssFontList.SelectedIndex = Math.Min(AssFontList.SelectedIndex + 1, viewModel.AssFontMatches.Count - 1);
                AssFontList.ScrollIntoView(AssFontList.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Up when AssFontPopup.IsOpen:
                AssFontList.SelectedIndex = Math.Max(AssFontList.SelectedIndex - 1, 0);
                AssFontList.ScrollIntoView(AssFontList.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Enter:
                if (AssFontList.SelectedItem is string picked)
                {
                    ApplyAssFont(picked);
                }
                else
                {
                    RestoreAssFontQuery();
                    AssFontPopup.IsOpen = false;
                }

                e.Handled = true;
                break;
            case Key.Escape:
                RestoreAssFontQuery();
                AssFontPopup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    /// <summary>下拉收起（未选中就直接关闭）时，把文本还原成当前生效的字体名。</summary>
    private void OnAssFontPopupClosed(object? sender, EventArgs e)
    {
        RestoreAssFontQuery();
    }

    /// <summary>把字体名字写进样式；输入过程中的半截名字不会落到设置里。</summary>
    private void ApplyAssFont(string font)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        _suppressFontQuerySync = true;
        try
        {
            viewModel.SelectedAssFont = font;
            viewModel.RefreshAssFontMatches();
        }
        finally
        {
            _suppressFontQuerySync = false;
        }

        AssFontPopup.IsOpen = false;
    }

    private void RestoreAssFontQuery()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        _suppressFontQuerySync = true;
        try
        {
            viewModel.AssFontQuery = viewModel.SelectedAssFont;
        }
        finally
        {
            _suppressFontQuerySync = false;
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