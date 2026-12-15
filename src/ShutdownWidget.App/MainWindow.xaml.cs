using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ShutdownWidget.App.Services;
using ShutdownWidget.App.ViewModels;
using ShutdownWidget.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace ShutdownWidget.App;

public partial class MainWindow : Window
{
    private const double RingDiameter = 112;
    private const double RingStroke = 5;

    private readonly MainViewModel _viewModel;
    private readonly SettingsStore _settingsStore;
    private readonly FileLogger _logger;
    private readonly MiniPerfProbe _perfProbe;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly CountdownController _controller;
    private readonly DoubleCollection _ringDash = new() { 1, 1 };
    private DispatcherTimer? _perfWarmupTimer;
    private readonly Storyboard _miniIdleStoryboard;
    private readonly Storyboard _miniActiveStoryboard;

    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ContextMenuStrip? _trayMenu;
    private Storyboard? _activeMiniStoryboard;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;

    private bool _allowClose;
    private bool _expandedContentLoaded;
    private bool _hiddenToTray;
    private bool _initialPlacementDone;
    private bool _loaded;
    private bool _isMini;
    private bool _miniDragging;
    private bool _suppressNextMiniClick;
    private double _miniDragStartCursorX;
    private double _miniDragStartCursorY;
    private double _miniDragStartLeft;
    private double _miniDragStartTop;
    private double _anchorLeft;
    private double _anchorTop;
    private MiniScene? _activeMiniScene;
    private double _ringFraction = -1;

    public MainWindow()
    {
        MiniPerfProbe.MarkStartup("window_ctor_begin");
        InitializeComponent();
        MiniPerfProbe.MarkStartup("window_xaml_initialized");
        MiniRingArc.StrokeDashArray = _ringDash;

        _miniIdleStoryboard = (Storyboard)FindResource("MiniIdleStoryboard");
        _miniActiveStoryboard = (Storyboard)FindResource("MiniActiveStoryboard");

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        _logger = new FileLogger();
        _perfProbe = new MiniPerfProbe(AppPaths.LogDirectory);

        var clock = new SystemClock();
        var shutdownService = new WindowsShutdownService(new SystemProcessRunner(), message => _logger.Info(message));
        _controller = new CountdownController(clock, shutdownService);
        _controller.StateChanged += (_, _) =>
        {
            _logger.Info($"state={_controller.State} deadlineUtc={_controller.DeadlineUtc:O}");
            if (_loaded)
            {
                RescheduleTimer();
                UpdatePerfState();
            }
        };

        _viewModel = new MainViewModel(_controller, clock);
        _viewModel.IsTopmost = _settings.Topmost;
        _viewModel.CloseRequested += OnCloseRequested;
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.MiniStatusText))
            {
                UpdateTrayText();
            }
        };
        DataContext = _viewModel;

        Topmost = _settings.Topmost;
        _initialPlacementDone = true;
        ComputeInitialAnchor();
        EnterMiniInitial();

        _timer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _timer.Tick += OnTimerTick;

        Loaded += OnLoaded;
        ContentRendered += (_, _) => MiniPerfProbe.MarkStartup("content_rendered");
        Closing += OnClosing;
        Closed += OnClosed;
    }

    public void ShowWidget()
    {
        var wasHidden = _hiddenToTray;
        _logger.Info($"showwidget begin hidden={wasHidden} mini={_isMini} loaded={_expandedContentLoaded} visible={IsVisible}");
        if (wasHidden)
        {
            _perfProbe.BeginInteraction("show_from_tray");
            _hiddenToTray = false;
            if (!_isMini)
            {
                EnsureExpandedContent();
            }

            Show();
            _viewModel.Resync();
        }
        else if (!IsVisible)
        {
            Show();
            _viewModel.Resync();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (_isMini)
        {
            ExpandFromMini();
        }

        RescheduleTimer();
        UpdateTrayText();
        UpdatePerfState();
        Activate();
        if (wasHidden)
        {
            _logger.Info($"mode=tray-shown visible={(IsVisible ? 1 : 0)}");
        }
    }

    public void RequestExit()
    {
        if (_hiddenToTray)
        {
            if (!_viewModel.IsRunning)
            {
                _allowClose = true;
                Close();
                return;
            }

            ShowWidget();
        }
        else if (!IsVisible)
        {
            Show();
            _viewModel.Resync();
        }

        if (_viewModel.IsRunning)
        {
            if (_isMini)
            {
                ExpandFromMini();
            }

            _viewModel.ShowCloseConfirm();
            Activate();
            return;
        }

        _allowClose = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        MiniPerfProbe.MarkStartup("source_initialized");
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (App.ShowRequestMessage != 0 && (uint)msg == App.ShowRequestMessage)
        {
            handled = true;
            Dispatcher.BeginInvoke(new Action(ShowWidget), DispatcherPriority.Input);
        }

        return IntPtr.Zero;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        MiniPerfProbe.MarkStartup("loaded_begin");
        _loaded = true;
        UpdateTrayText();
        RescheduleTimer();
        // Tray icon creation is deferred until after the first frame so the mini widget appears sooner.
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                SetupTrayIcon();
                MiniPerfProbe.MarkStartup("tray_ready");
                UpdateTrayText();
                RescheduleTimer();
            }),
            DispatcherPriority.ApplicationIdle);
        // Let startup/JIT settle before opening the steady-state perf episode.
        _perfWarmupTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1500),
        };
        _perfWarmupTimer.Tick += (_, _) =>
        {
            _perfWarmupTimer?.Stop();
            _perfWarmupTimer = null;
            UpdatePerfState();
        };
        _perfWarmupTimer.Start();

        _logger.Info(
            $"app started pid={Environment.ProcessId} mode={(_isMini ? "mini" : "expanded")} left={Left:F0} top={Top:F0} anchorLeft={_anchorLeft:F0} anchorTop={_anchorTop:F0} topmost={Topmost}");
    }

    private void UpdatePerfState()
    {
        if (_perfWarmupTimer is not null)
        {
            _perfProbe.SetState(null);
            return;
        }

        if (_hiddenToTray)
        {
            _perfProbe.SetState("tray-hidden");
            return;
        }

        if (!_loaded || !IsVisible)
        {
            _perfProbe.SetState(null);
            return;
        }

        if (_isMini)
        {
            _perfProbe.SetState(_viewModel.IsMiniSceneActive ? "mini-active" : "mini-idle");
        }
        else
        {
            _perfProbe.SetState(_viewModel.IsRunViewVisible ? "expanded-active" : "expanded-idle");
        }
    }

    private void EnterMiniInitial()
    {
        _isMini = true;
        ApplyMiniGeometry();
        ExpandedRoot.Visibility = Visibility.Collapsed;
        MiniRoot.Visibility = Visibility.Visible;
        _activeMiniScene = null;
        SyncMiniScene(force: true);
        UpdateMiniProgress(force: true);
    }

    private void ComputeInitialAnchor()
    {
        var area = SystemParameters.WorkArea;
        var anchor = WidgetPlacement.DefaultAnchor(area.Right, area.Top);

        if (_settings.Left is { } savedLeft && _settings.Top is { } savedTop &&
            double.IsFinite(savedLeft) && double.IsFinite(savedTop))
        {
            anchor = (savedLeft, savedTop);
        }

        var clamped = ClampExpandedVisible(anchor.Left, anchor.Top);
        _anchorLeft = clamped.Left;
        _anchorTop = clamped.Top;
    }

    private void ApplyMiniGeometry()
    {
        var target = WidgetPlacement.MiniWindowFromAnchor(_anchorLeft, _anchorTop);
        var clamped = ClampMini(target.Left, target.Top);
        Width = WidgetPlacement.MiniWindowSize;
        Height = WidgetPlacement.MiniWindowSize;
        Left = clamped.Left;
        Top = clamped.Top;
    }

    private void CollapseToMini()
    {
        if (_isMini)
        {
            return;
        }

        var clamped = ClampExpanded(Left, Top);
        _anchorLeft = clamped.Left;
        _anchorTop = clamped.Top;
        _isMini = true;
        _miniDragging = false;
        _suppressNextMiniClick = false;
        ApplyMiniGeometry();
        ExpandedRoot.Visibility = Visibility.Collapsed;
        MiniRoot.Visibility = Visibility.Visible;
        _activeMiniScene = null;
        SyncMiniScene(force: true);
        UpdateMiniProgress(force: true);
        RescheduleTimer();
        UpdateTrayText();
        ScheduleExpandedUnload();
        _logger.Info(
            $"mode=mini left={Left:F0} top={Top:F0} anchorLeft={_anchorLeft:F0} anchorTop={_anchorTop:F0}");
    }

    private void EnsureExpandedContent()
    {
        if (_expandedContentLoaded)
        {
            return;
        }

        ExpandedHost.ContentTemplate = (DataTemplate)FindResource("ExpandedViewTemplate");
        ExpandedHost.Content = _viewModel;
        _expandedContentLoaded = true;
        _logger.Info("expanded loaded");
    }

    private void UnloadExpandedContent()
    {
        if (!_expandedContentLoaded)
        {
            return;
        }

        ExpandedHost.Content = null;
        ExpandedHost.ContentTemplate = null;
        _expandedContentLoaded = false;
        _logger.Info("expanded unloaded");
    }

    private void ScheduleExpandedUnload()
    {
        if (!_expandedContentLoaded)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (_isMini || _hiddenToTray)
                {
                    UnloadExpandedContent();
                }
            }),
            DispatcherPriority.Background);
    }

    private void ExpandFromMini()
    {
        if (!_isMini)
        {
            return;
        }

        _isMini = false;
        _miniDragging = false;
        _suppressNextMiniClick = false;
        UpdatePerfState();
        StopMiniStoryboards();
        _activeMiniScene = null;
        _ringFraction = -1;

        var anchor = WidgetPlacement.AnchorFromMiniWindow(Left, Top);
        var clamped = ClampExpandedVisible(anchor.Left, anchor.Top);
        _anchorLeft = clamped.Left;
        _anchorTop = clamped.Top;

        Width = WidgetPlacement.ExpandedWidth;
        Height = WidgetPlacement.ExpandedHeight;
        Left = _anchorLeft;
        Top = _anchorTop;
        EnsureExpandedContent();
        MiniRoot.Visibility = Visibility.Collapsed;
        ExpandedRoot.Visibility = Visibility.Visible;
        UpdatePerfState();
        RescheduleTimer();
        UpdateTrayText();
        _logger.Info(
            $"mode=expanded left={Left:F0} top={Top:F0} anchorLeft={_anchorLeft:F0} anchorTop={_anchorTop:F0}");
    }

    private void SyncMiniScene(bool force)
    {
        if (!_isMini)
        {
            StopMiniStoryboards();
            return;
        }

        var scene = _viewModel.IsMiniSceneActive ? MiniScene.Active : MiniScene.Idle;
        if (!force && _activeMiniScene == scene && _activeMiniStoryboard is not null)
        {
            return;
        }

        _activeMiniScene = scene;
        if (_loaded)
        {
            UpdatePerfState();
        }

        StopMiniStoryboards();
        MiniIdleVisual.Visibility = scene == MiniScene.Idle ? Visibility.Visible : Visibility.Collapsed;
        MiniActiveVisual.Visibility = scene == MiniScene.Active ? Visibility.Visible : Visibility.Collapsed;
        var storyboard = scene == MiniScene.Active ? _miniActiveStoryboard : _miniIdleStoryboard;
        _activeMiniStoryboard = storyboard;
        storyboard.Begin(this, HandoffBehavior.SnapshotAndReplace, true);
        _logger.Info($"mini scene={scene}");
    }

    private void StopMiniStoryboards()
    {
        if (_activeMiniStoryboard is not null)
        {
            _activeMiniStoryboard.Stop(this);
            _activeMiniStoryboard = null;
        }
    }

    private void UpdateMiniProgress(bool force)
    {
        if (!_isMini)
        {
            return;
        }

        var active = _viewModel.IsMiniSceneActive;
        var visibility = active ? Visibility.Visible : Visibility.Collapsed;
        MiniRingTrack.Visibility = visibility;
        MiniRingArc.Visibility = visibility;
        if (!active)
        {
            _ringFraction = -1;
            return;
        }

        var fraction = Math.Clamp(_viewModel.MiniProgressFraction, 0, 1);
        if (!force && Math.Abs(fraction - _ringFraction) < 0.0005)
        {
            return;
        }

        _ringFraction = fraction;
        var totalUnits = Math.PI * (RingDiameter - RingStroke) / RingStroke;
        var dash = Math.Max(0.0001, fraction * totalUnits);
        if (_ringDash.IsFrozen)
        {
            MiniRingArc.StrokeDashArray = new DoubleCollection { dash, totalUnits };
            return;
        }

        _ringDash[0] = dash;
        _ringDash[1] = totalUnits;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        if (_hiddenToTray)
        {
            _viewModel.OnHiddenTick();
        }
        else
        {
            _viewModel.OnTick();
        }

        if (_isMini && !_hiddenToTray)
        {
            SyncMiniScene(force: false);
            UpdateMiniProgress(force: false);
        }

        UpdateTrayText();
        UpdatePerfState();
        RescheduleTimer();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            SaveWindowState();
            return;
        }

        if (_notifyIcon is not null)
        {
            // X / Alt+F4 / WM_CLOSE: keep running in the tray (also while a countdown is active).
            e.Cancel = true;
            HideToTray();
            return;
        }

        if (_viewModel.IsRunning)
        {
            e.Cancel = true;
            if (_isMini)
            {
                ExpandFromMini();
            }

            _viewModel.ShowCloseConfirm();
            Activate();
            return;
        }

        SaveWindowState();
    }

    private void HideToTray()
    {
        if (_hiddenToTray)
        {
            return;
        }

        if (_notifyIcon is null)
        {
            RequestExit();
            return;
        }

        var sw = Stopwatch.StartNew();
        _hiddenToTray = true;
        _timer.Stop();
        _miniDragging = false;
        _suppressNextMiniClick = false;
        if (_isMini)
        {
            var anchor = WidgetPlacement.AnchorFromMiniWindow(Left, Top);
            var clamped = ClampExpanded(anchor.Left, anchor.Top);
            _anchorLeft = clamped.Left;
            _anchorTop = clamped.Top;
        }

        StopMiniStoryboards();
        _activeMiniScene = null;
        _viewModel.IsCloseConfirmVisible = false;
        if (!_isMini)
        {
            EnsureExpandedContent();
        }

        Hide();
        sw.Stop();
        MiniPerfProbe.RecordInteractionNow("hide_to_tray", sw.Elapsed.TotalMilliseconds);
        ScheduleExpandedUnload();
        UpdatePerfState();
        SaveWindowState();
        UpdateTrayText();
        RescheduleTimer();
        _logger.Info($"mode=tray-hidden left={Left:F0} top={Top:F0}");
        ShowTrayHintOnce();
    }

    private void ShowTrayHintOnce()
    {
        if (_settings.TrayHintShown || _notifyIcon is null)
        {
            return;
        }

        _settings.TrayHintShown = true;
        SaveWindowState();
        try
        {
            _notifyIcon.BalloonTipTitle = "定时关机";
            _notifyIcon.BalloonTipText = "已最小化到托盘，倒计时继续运行；右键托盘图标可退出。";
            _notifyIcon.ShowBalloonTip(3000);
            _logger.Info("tray hint shown");
        }
        catch (Exception ex)
        {
            _logger.Info($"tray hint failed: {ex.Message}");
        }
    }

    private void RescheduleTimer()
    {
        _timer.Stop();
        if (!_loaded)
        {
            return;
        }

        var delay = TickScheduler.NextDelayMs(_hiddenToTray, _isMini, _controller.State, DateTime.Now);
        if (delay is { } ms)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
            _timer.Start();
        }
    }

    private void UpdateTrayText()
    {
        if (_notifyIcon is null)
        {
            return;
        }

        var text = _viewModel.MiniStatusText.Replace(" · 点击展开", string.Empty);
        if (text.Length > 63)
        {
            text = text.Substring(0, 63);
        }

        if (_notifyIcon.Text == text)
        {
            return;
        }

        try
        {
            _notifyIcon.Text = text;
        }
        catch
        {
            // NotifyIcon.Text rejects oversize strings on some shells; never fail the UI over it.
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        StopMiniStoryboards();
        _perfProbe.Dispose();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        SaveWindowState();
        DisposeTrayIcon();
        _logger.Info("app closed");
        _logger.Dispose();
    }

    private void SaveWindowState()
    {
        if (!_initialPlacementDone)
        {
            return;
        }

        if (!_isMini)
        {
            var clamped = ClampExpanded(Left, Top);
            _anchorLeft = clamped.Left;
            _anchorTop = clamped.Top;
        }

        if (!double.IsFinite(_anchorLeft) || !double.IsFinite(_anchorTop))
        {
            return;
        }

        _settings.Left = _anchorLeft;
        _settings.Top = _anchorTop;
        _settings.Topmost = Topmost;
        _settingsStore.Save(_settings);
    }

    private void OnCloseRequested()
    {
        _allowClose = true;
        Close();
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _viewModel.IsTopmost = Topmost;
        _settings.Topmost = Topmost;
        SaveWindowState();
        _logger.Info($"topmost={Topmost}");
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        _perfProbe.BeginInteraction("collapse");
        CollapseToMini();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void MiniButton_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressNextMiniClick)
        {
            _suppressNextMiniClick = false;
            return;
        }

        if (_miniDragging)
        {
            return;
        }

        _perfProbe.BeginInteraction("expand");
        ExpandFromMini();
    }

    private void MiniButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        _miniDragging = false;
        _suppressNextMiniClick = false;
        var cursor = GetCursorInDip(this);
        _miniDragStartCursorX = cursor.X;
        _miniDragStartCursorY = cursor.Y;
        _miniDragStartLeft = Left;
        _miniDragStartTop = Top;
    }

    private void MiniButton_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || double.IsNaN(_miniDragStartCursorX))
        {
            return;
        }

        var cursor = GetCursorInDip(this);
        if (double.IsNaN(cursor.X))
        {
            return;
        }

        var dx = cursor.X - _miniDragStartCursorX;
        var dy = cursor.Y - _miniDragStartCursorY;
        if (!_miniDragging)
        {
            if (!WidgetPlacement.IsDrag(dx, dy))
            {
                return;
            }

            _miniDragging = true;
            MiniButton.CaptureMouse();
            _logger.Info("mini drag started");
        }

        var clamped = ClampMini(_miniDragStartLeft + dx, _miniDragStartTop + dy);
        Left = clamped.Left;
        Top = clamped.Top;
        e.Handled = true;
    }

    private void MiniButton_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_miniDragging)
        {
            return;
        }

        CompleteMiniDrag();
        Dispatcher.BeginInvoke(
            new Action(() => { _suppressNextMiniClick = false; }),
            DispatcherPriority.Input);
    }

    private void MiniButton_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_miniDragging)
        {
            CompleteMiniDrag();
        }
    }

    private void CompleteMiniDrag()
    {
        _miniDragging = false;
        _suppressNextMiniClick = true;
        var anchor = WidgetPlacement.AnchorFromMiniWindow(Left, Top);
        var clamped = ClampExpanded(anchor.Left, anchor.Top);
        _anchorLeft = clamped.Left;
        _anchorTop = clamped.Top;
        SaveWindowState();
        _logger.Info(
            $"mini moved left={Left:F0} top={Top:F0} anchorLeft={_anchorLeft:F0} anchorTop={_anchorTop:F0}");
    }

    private static (double Left, double Top) ClampExpanded(double left, double top)
    {
        return WidgetPlacement.ClampExpanded(
            left,
            top,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight);
    }

    private static (double Left, double Top) ClampExpandedVisible(double left, double top)
    {
        return WidgetPlacement.ClampExpandedVisible(
            left,
            top,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight);
    }

    private static (double Left, double Top) ClampMini(double left, double top)
    {
        return WidgetPlacement.ClampMini(
            left,
            top,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight);
    }

    private static (double X, double Y) GetCursorInDip(Window window)
    {
        if (!GetCursorPos(out var point))
        {
            return (double.NaN, double.NaN);
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        return (point.X / dpi.DpiScaleX, point.Y / dpi.DpiScaleY);
    }

    private void OnPaperMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            e.ButtonState != MouseButtonState.Pressed ||
            _viewModel.IsCloseConfirmVisible)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove can throw if the mouse button was released during the call.
        }
    }

    private void NumericField_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var ch in e.Text)
        {
            if (ch is < '0' or > '9')
            {
                e.Handled = true;
                return;
            }
        }
    }

    private void NumericField_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            e.CancelCommand();
            return;
        }

        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty;
        if (text.Length == 0)
        {
            e.CancelCommand();
            return;
        }

        foreach (var ch in text)
        {
            if (ch is < '0' or > '9')
            {
                e.CancelCommand();
                return;
            }
        }
    }

    private void NumericField_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                textBox.SelectAll();
            }),
            DispatcherPriority.Input);
    }

    private void SetupTrayIcon()
    {
        if (_notifyIcon is not null)
        {
            return;
        }

        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resource is null)
            {
                return;
            }

            Drawing.Icon icon;
            using (var stream = resource.Stream)
            {
                icon = new Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);
            }

            _trayMenu = new WinForms.ContextMenuStrip();
            var showItem = new WinForms.ToolStripMenuItem("显示小组件");
            showItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(ShowWidget));
            var exitItem = new WinForms.ToolStripMenuItem("退出");
            exitItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(RequestExit));
            _trayMenu.Items.Add(showItem);
            _trayMenu.Items.Add(exitItem);

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "定时关机",
                ContextMenuStrip = _trayMenu,
                Visible = true,
            };
            _notifyIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(ShowWidget));
            _logger.Info("tray icon ready");
        }
        catch (Exception ex)
        {
            _logger.Info($"tray setup failed: {ex.Message}");
        }
    }

    private void DisposeTrayIcon()
    {
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _trayMenu?.Dispose();
        _trayMenu = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
