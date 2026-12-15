using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private static readonly int[] AllowedPresets = { 15, 30, 60, 120 };

    private readonly CountdownController _controller;
    private readonly IClock _clock;

    private string _hoursText = "0";
    private string _minutesText = "30";
    private int? _selectedPresetMinutes = 30;
    private bool _isApplyingPreset;
    private TimeSpan? _customDuration;
    private string _validationMessage = string.Empty;
    private string? _operationError;
    private bool _isBusy;
    private CountdownState _lastUiState = CountdownState.Idle;

    private string _previewText = "00:30:00";
    private string _previewTargetText = string.Empty;
    private string _countdownText = "00:30:00";
    private string _targetText = string.Empty;
    private string _runStatusText = "关机倒计时中";
    private string _runPlanTag = "30 分钟计划";
    private string _progressLeftText = "已进行 0%";
    private string _progressRightText = string.Empty;
    private double _progressPercent;
    private bool _isTopmost = true;
    private bool _isCloseConfirmVisible;
    private bool _isMiniSceneActive;
    private string _miniStatusText = "定时关机 · 待设定 · 点击展开";
    private double _miniProgressFraction;

    public MainViewModel(CountdownController controller, IClock clock)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        SelectPresetCommand = new RelayCommand<string>(OnSelectPreset);
        StepHoursUpCommand = new RelayCommand(() => StepHours(1));
        StepHoursDownCommand = new RelayCommand(() => StepHours(-1));
        StepMinutesUpCommand = new RelayCommand(() => StepMinutes(1));
        StepMinutesDownCommand = new RelayCommand(() => StepMinutes(-1));
        StartCommand = new AsyncRelayCommand(StartAsync, CanStart);
        CancelCommand = new AsyncRelayCommand(CancelAsync, CanCancel);
        KeepRunningCommand = new RelayCommand(() => IsCloseConfirmVisible = false);
        ConfirmCloseCommand = new AsyncRelayCommand(ConfirmCloseAsync, () => IsRunning && !_isBusy);

        SelectPreset(30);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event Action? CloseRequested;

    public RelayCommand<string> SelectPresetCommand { get; }

    public RelayCommand StepHoursUpCommand { get; }

    public RelayCommand StepHoursDownCommand { get; }

    public RelayCommand StepMinutesUpCommand { get; }

    public RelayCommand StepMinutesDownCommand { get; }

    public AsyncRelayCommand StartCommand { get; }

    public AsyncRelayCommand CancelCommand { get; }

    public RelayCommand KeepRunningCommand { get; }

    public AsyncRelayCommand ConfirmCloseCommand { get; }

    public string HoursText
    {
        get => _hoursText;
        set
        {
            var next = value ?? string.Empty;
            if (_hoursText == next)
            {
                return;
            }

            _hoursText = next;
            OnPropertyChanged();
            if (!_isApplyingPreset)
            {
                _selectedPresetMinutes = null;
                _operationError = null;
                RecomputeCustomInput();
            }
        }
    }

    public string MinutesText
    {
        get => _minutesText;
        set
        {
            var next = value ?? string.Empty;
            if (_minutesText == next)
            {
                return;
            }

            _minutesText = next;
            OnPropertyChanged();
            if (!_isApplyingPreset)
            {
                _selectedPresetMinutes = null;
                _operationError = null;
                RecomputeCustomInput();
            }
        }
    }

    public bool IsPreset15Selected => _selectedPresetMinutes == 15;

    public bool IsPreset30Selected => _selectedPresetMinutes == 30;

    public bool IsPreset60Selected => _selectedPresetMinutes == 60;

    public bool IsPreset120Selected => _selectedPresetMinutes == 120;

    public bool IsIdle => _controller.State is CountdownState.Idle or CountdownState.Scheduling;

    public bool IsRunning => _controller.State is CountdownState.Running or CountdownState.Cancelling;

    public bool IsFinishing => _controller.State == CountdownState.Finishing;

    public bool IsRunViewVisible => IsRunning || IsFinishing;

    public bool CanEditInputs => _controller.State == CountdownState.Idle && !_isBusy;

    public bool IsEditableIdle => _controller.State == CountdownState.Idle && !_isBusy;

    public bool IsTopmost
    {
        get => _isTopmost;
        set => SetField(ref _isTopmost, value);
    }

    public bool IsCloseConfirmVisible
    {
        get => _isCloseConfirmVisible;
        set => SetField(ref _isCloseConfirmVisible, value);
    }

    public bool IsMiniSceneActive
    {
        get => _isMiniSceneActive;
        private set => SetField(ref _isMiniSceneActive, value);
    }

    public string MiniStatusText
    {
        get => _miniStatusText;
        private set => SetField(ref _miniStatusText, value);
    }

    public double MiniProgressFraction
    {
        get => _miniProgressFraction;
        private set => SetField(ref _miniProgressFraction, value);
    }

    public string PreviewText
    {
        get => _previewText;
        private set => SetField(ref _previewText, value);
    }

    public string PreviewTargetText
    {
        get => _previewTargetText;
        private set => SetField(ref _previewTargetText, value);
    }

    public string CountdownText
    {
        get => _countdownText;
        private set => SetField(ref _countdownText, value);
    }

    public string TargetText
    {
        get => _targetText;
        private set => SetField(ref _targetText, value);
    }

    public string RunStatusText
    {
        get => _runStatusText;
        private set => SetField(ref _runStatusText, value);
    }

    public string RunPlanTag
    {
        get => _runPlanTag;
        private set => SetField(ref _runPlanTag, value);
    }

    public string ProgressLeftText
    {
        get => _progressLeftText;
        private set => SetField(ref _progressLeftText, value);
    }

    public string ProgressRightText
    {
        get => _progressRightText;
        private set => SetField(ref _progressRightText, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetField(ref _progressPercent, value);
    }

    public string IdleHelperText
    {
        get
        {
            if (_controller.State != CountdownState.Idle)
            {
                return string.Empty;
            }

            return _operationError ?? _validationMessage;
        }
    }

    public bool HasIdleError => !string.IsNullOrEmpty(IdleHelperText);

    public string RunFooterText
    {
        get
        {
            if (!string.IsNullOrEmpty(_operationError))
            {
                return _operationError!;
            }

            if (_controller.State == CountdownState.Finishing)
            {
                return "系统正在关机，请稍候…";
            }

            return "关闭小组件会先确认并取消计划";
        }
    }

    public bool HasRunError => !string.IsNullOrEmpty(_operationError);

    public void OnTick()
    {
        _controller.Tick();
        if (_controller.State != _lastUiState)
        {
            SyncFromController();
            return;
        }

        if (_lastUiState is CountdownState.Running or CountdownState.Cancelling or CountdownState.Finishing)
        {
            UpdateRunningDisplay();
        }
        else if (_lastUiState == CountdownState.Idle)
        {
            RefreshIdlePreview();
        }
    }

    /// <summary>Lightweight tick used while hidden in the tray: only updates tray-facing status.</summary>
    public void OnHiddenTick()
    {
        _controller.Tick();
        if (_controller.State != _lastUiState)
        {
            _lastUiState = _controller.State;
        }

        if (_lastUiState is CountdownState.Running or CountdownState.Cancelling or CountdownState.Finishing)
        {
            UpdateMiniStatus();
        }
    }

    /// <summary>Re-synchronises every displayed property after the window becomes visible again.</summary>
    public void Resync() => SyncFromController();

    public void ShowCloseConfirm()
    {
        if (IsRunning)
        {
            IsCloseConfirmVisible = true;
        }
    }

    private void OnSelectPreset(string? parameter)
    {
        if (int.TryParse(parameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            SelectPreset(minutes);
        }
    }

    private void SelectPreset(int minutes)
    {
        if (!IsEditableIdle || Array.IndexOf(AllowedPresets, minutes) < 0)
        {
            return;
        }

        _operationError = null;
        _isApplyingPreset = true;
        HoursText = (minutes / 60).ToString(CultureInfo.InvariantCulture);
        MinutesText = (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        _isApplyingPreset = false;
        _selectedPresetMinutes = minutes;
        RecomputeCustomInput();
    }

    private void StepHours(int delta)
    {
        if (!IsEditableIdle)
        {
            return;
        }

        var current = TryParseField(_hoursText, out var parsed) && parsed is >= 0 and <= 23 ? parsed : 0;
        var next = ((current + delta) % 24 + 24) % 24;
        HoursText = next.ToString(CultureInfo.InvariantCulture);
    }

    private void StepMinutes(int delta)
    {
        if (!IsEditableIdle)
        {
            return;
        }

        var current = TryParseField(_minutesText, out var parsed) && parsed is >= 0 and <= 59 ? parsed : 0;
        var next = ((current + delta) % 60 + 60) % 60;
        MinutesText = next.ToString("00", CultureInfo.InvariantCulture);
    }

    private void RecomputeCustomInput()
    {
        var now = _clock.UtcNow.ToLocalTime();
        if (TryGetCustomDuration(out var duration, out var error))
        {
            _customDuration = duration;
            _validationMessage = string.Empty;
            PreviewText = CountdownFormat.FormatRemaining(duration);
            PreviewTargetText = CountdownFormat.FormatTargetTime(now + duration, now);
        }
        else
        {
            _customDuration = null;
            _validationMessage = error ?? "请输入有效时长";
            PreviewText = "--:--:--";
            PreviewTargetText = "请输入有效时长";
        }

        RaisePresetFlags();
        RaiseCommandStates();
        RaiseFooterProperties();
    }

    private bool TryGetCustomDuration(out TimeSpan duration, out string? error)
    {
        if (!TryParseField(_hoursText, out var hours))
        {
            duration = default;
            error = "请输入有效小时数（0–23）";
            return false;
        }

        if (!TryParseField(_minutesText, out var minutes))
        {
            duration = default;
            error = "请输入有效分钟数（0–59）";
            return false;
        }

        return CountdownRules.TryCompose(hours, minutes, out duration, out error);
    }

    private static bool TryParseField(string text, out int value)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            value = 0;
            return true;
        }

        return int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private bool CanStart() =>
        _customDuration.HasValue && _controller.State == CountdownState.Idle && !_isBusy;

    private bool CanCancel() => _controller.State == CountdownState.Running && !_isBusy;

    private async Task StartAsync()
    {
        if (!CanStart() || _customDuration is not { } duration)
        {
            return;
        }

        _isBusy = true;
        _operationError = null;
        var task = _controller.StartAsync(duration);
        SyncFromController();
        var result = await task;
        _isBusy = false;
        if (!result.Success)
        {
            _operationError = result.Message;
        }

        SyncFromController();
    }

    private async Task CancelAsync()
    {
        if (!CanCancel())
        {
            return;
        }

        await CancelAndSyncAsync();
    }

    private async Task ConfirmCloseAsync()
    {
        if (!IsRunning || _isBusy)
        {
            return;
        }

        var result = await CancelAndSyncAsync();
        IsCloseConfirmVisible = false;
        if (result.Success)
        {
            CloseRequested?.Invoke();
        }
    }

    private async Task<OperationResult> CancelAndSyncAsync()
    {
        _isBusy = true;
        _operationError = null;
        var task = _controller.CancelAsync();
        SyncFromController();
        var result = await task;
        _isBusy = false;
        if (!result.Success)
        {
            _operationError = result.Message;
        }

        SyncFromController();
        return result;
    }

    private void SyncFromController()
    {
        _lastUiState = _controller.State;

        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsFinishing));
        OnPropertyChanged(nameof(IsRunViewVisible));
        OnPropertyChanged(nameof(CanEditInputs));

        if (_lastUiState is CountdownState.Running or CountdownState.Cancelling or CountdownState.Finishing)
        {
            UpdateRunningDisplay();
        }
        else if (_lastUiState == CountdownState.Idle)
        {
            RefreshIdlePreview();
            UpdateMiniStatus();
        }
        else
        {
            UpdateMiniStatus();
        }

        RaiseCommandStates();
        RaiseFooterProperties();
    }

    private void UpdateRunningDisplay()
    {
        var snapshot = _controller.GetSnapshot();
        CountdownText = CountdownFormat.FormatRemaining(snapshot.Remaining);
        RunPlanTag = FormatPlanLabel(snapshot.Total);

        if (snapshot.State == CountdownState.Finishing)
        {
            RunStatusText = "正在关机";
            TargetText = "Windows 正在执行关机";
            ProgressPercent = 100.0;
            ProgressLeftText = "已进行 100%";
            ProgressRightText = "正在关机";
            UpdateMiniStatus(snapshot);
            return;
        }

        RunStatusText = "关机倒计时中";
        var nowLocal = _clock.UtcNow.ToLocalTime();
        var deadlineLocal = snapshot.DeadlineUtc!.Value.ToLocalTime();
        TargetText = CountdownFormat.FormatTargetTime(deadlineLocal, nowLocal);
        ProgressPercent = snapshot.Progress * 100.0;
        ProgressLeftText = $"已进行 {(int)Math.Round(ProgressPercent)}%";
        ProgressRightText = "剩 " + FormatBriefRemaining(snapshot.Remaining);
        UpdateMiniStatus(snapshot);
    }

    private void UpdateMiniStatus(CountdownSnapshot? snapshot = null)
    {
        var state = _controller.State;
        var snap = snapshot ?? _controller.GetSnapshot();
        IsMiniSceneActive = MiniSceneRules.SceneFor(state) == MiniScene.Active;
        MiniStatusText = MiniSceneRules.Tooltip(state, snap.Remaining);
        MiniProgressFraction = MiniSceneRules.ProgressFraction(state, snap.Progress * 100.0);
    }

    private void RefreshIdlePreview()
    {
        if (_customDuration is { } duration)
        {
            var now = _clock.UtcNow.ToLocalTime();
            PreviewTargetText = CountdownFormat.FormatTargetTime(now + duration, now);
        }
    }

    private static string FormatBriefRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "0 秒";
        }

        var totalSeconds = (long)Math.Ceiling(remaining.TotalSeconds);
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var seconds = totalSeconds % 60;
        if (hours > 0)
        {
            return minutes > 0 ? $"{hours} 小时 {minutes} 分" : $"{hours} 小时";
        }

        if (minutes > 0)
        {
            return $"{minutes} 分 {seconds} 秒";
        }

        return $"{seconds} 秒";
    }

    private static string FormatPlanLabel(TimeSpan total)
    {
        var totalMinutes = (int)Math.Round(total.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours > 0 && minutes > 0)
        {
            return $"{hours} 小时 {minutes} 分钟计划";
        }

        return hours > 0 ? $"{hours} 小时计划" : $"{minutes} 分钟计划";
    }

    private void RaisePresetFlags()
    {
        OnPropertyChanged(nameof(IsPreset15Selected));
        OnPropertyChanged(nameof(IsPreset30Selected));
        OnPropertyChanged(nameof(IsPreset60Selected));
        OnPropertyChanged(nameof(IsPreset120Selected));
    }

    private void RaiseCommandStates()
    {
        StartCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        ConfirmCloseCommand.RaiseCanExecuteChanged();
    }

    private void RaiseFooterProperties()
    {
        OnPropertyChanged(nameof(IdleHelperText));
        OnPropertyChanged(nameof(HasIdleError));
        OnPropertyChanged(nameof(RunFooterText));
        OnPropertyChanged(nameof(HasRunError));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
