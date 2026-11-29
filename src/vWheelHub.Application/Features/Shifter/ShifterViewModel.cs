using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimRacingHub.Application.Common;
using SimRacingHub.Application.Localization;
using SimRacingHub.Application.Runtime;
using SimRacingHub.Core;
using SimRacingHub.Models;
using SimRacingHub.Services;

namespace SimRacingHub.Application.Features.Shifter;

public sealed partial class ShifterSlotRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<ShifterSlotRowViewModel> _delete;
    private readonly Action<ShifterSlotRowViewModel, int> _move;
    private readonly Action<ShifterSlotRowViewModel> _toggleReverse;
    private readonly Func<int, string> _buttonLabel;
    private bool _coercingButton;

    public int Gear { get; internal set; }
    public bool IsReverse => Gear < 0;
    public string DirectionTag => IsReverse ? "R" : "F";
    public string GearCode => !string.IsNullOrWhiteSpace(Label) ? Label.Trim() : ShifterDefaults.GearCode(Gear);
    public string TargetLabel => _buttonLabel(Button);
    public string AutoButtonBadge => Button > 0 ? "B" + Button : "—";

    [ObservableProperty] private string _label;
    [ObservableProperty] private int _key;
    [ObservableProperty] private int _button;
    [ObservableProperty] private string? _keyError;
    [ObservableProperty] private string? _buttonError;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _canDelete = true;

    public bool HasButtonError => !string.IsNullOrEmpty(ButtonError);

    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }
    public IRelayCommand ToggleReverseCommand { get; }

    public ShifterSlotRowViewModel(
        int gear,
        string label,
        int key,
        int button,
        Action changed,
        Action<ShifterSlotRowViewModel> delete,
        Action<ShifterSlotRowViewModel, int> move,
        Action<ShifterSlotRowViewModel> toggleReverse,
        Func<int, string> buttonLabel)
    {
        Gear = gear;
        _label = label;
        _key = key;
        _button = button;
        _changed = changed;
        _delete = delete;
        _move = move;
        _toggleReverse = toggleReverse;
        _buttonLabel = buttonLabel;

        DeleteCommand = new RelayCommand(() => _delete(this));
        MoveUpCommand = new RelayCommand(() => _move(this, -1));
        MoveDownCommand = new RelayCommand(() => _move(this, 1));
        ToggleReverseCommand = new RelayCommand(() => _toggleReverse(this));
    }

    partial void OnLabelChanged(string value)
    {
        OnPropertyChanged(nameof(GearCode));
        _changed();
    }

    partial void OnKeyChanged(int value) => _changed();

    partial void OnButtonChanging(int oldValue, int newValue)
    {
        if (_coercingButton) return;
        int coerced = CoerceOutputButton(oldValue, newValue);
        if (coerced != newValue)
        {
            _coercingButton = true;
            try { Button = coerced; }
            finally { _coercingButton = false; }
        }
    }

    partial void OnButtonChanged(int value)
    {
        if (_coercingButton) return;
        if (value is 1 or 2)
        {
            _coercingButton = true;
            try { Button = 0; }
            finally { _coercingButton = false; }
            return;
        }
        OnPropertyChanged(nameof(TargetLabel));
        OnPropertyChanged(nameof(AutoButtonBadge));
        _changed();
    }

    partial void OnButtonErrorChanged(string? value) => OnPropertyChanged(nameof(HasButtonError));

    public static int CoerceOutputButton(int oldValue, int newValue)
    {
        if (newValue <= 0) return 0;
        if (newValue is 1 or 2)
            return oldValue == 0 ? ShifterDefaults.FirstGearButton : 0;
        return Math.Clamp(newValue, ShifterDefaults.FirstGearButton, 128);
    }

    public ShifterGearSlot ToSlot() => new(Gear, Key, Button is 1 or 2 ? 0 : Button, GearCode);

    internal void NotifyDirectionChanged()
    {
        OnPropertyChanged(nameof(IsReverse));
        OnPropertyChanged(nameof(DirectionTag));
    }

    internal void RefreshLabels()
    {
        OnPropertyChanged(nameof(GearCode));
        OnPropertyChanged(nameof(TargetLabel));
        OnPropertyChanged(nameof(AutoButtonBadge));
    }
}

public sealed partial class ShifterViewModel : ProfileSettingsViewModel
{
    private sealed class PreviewInputSource : IInputSource
    {
        private readonly HashSet<int> _down = new();
        public bool IsRunning => true;
        public void Start() { }
        public void Stop() { }
        public int ConsumeDeltaX() => 0;
        public bool IsKeyDown(int key) => key switch
        {
            0 => false,
            0x10 => _down.Contains(0x10) || _down.Contains(0xA0) || _down.Contains(0xA1),
            0x11 => _down.Contains(0x11) || _down.Contains(0xA2) || _down.Contains(0xA3),
            0x12 => _down.Contains(0x12) || _down.Contains(0xA4) || _down.Contains(0xA5),
            _ => _down.Contains(key)
        };
        public bool Contains(int key) => _down.Contains(key);
        public void SetKey(int key, bool isDown)
        {
            if (key == 0) return;
            if (isDown) _down.Add(key);
            else _down.Remove(key);
        }
        public void Clear() => _down.Clear();
        public void Dispose() { }
    }

    private readonly ILocalizationManager _localizationManager;
    private readonly IRuntimeSession? _runtimeSession;
    private readonly Func<int> _readButtonLimit;
    private readonly ShifterProcessor _previewProcessor = new();
    private readonly PreviewInputSource _previewInput = new();
    private bool _refreshingSlots;
    private bool _isRuntimeControlling;
    private bool _isPreviewActive;
    private double _previewShiftUpFlashRemaining;
    private double _previewShiftDownFlashRemaining;
    private int _selectedLayoutPresetIndex = (int)ShifterLayoutPreset.SixSpeed;

    public ObservableCollection<ShifterSlotRowViewModel> SlotRows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    private string? _validationError;

    [ObservableProperty] private string? _neutralKeyError;
    [ObservableProperty] private string? _rangeKeyError;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRangeButtonError))]
    private string? _rangeButtonError;
    [ObservableProperty] private string? _splitterKeyError;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSplitterButtonError))]
    private string? _splitterButtonError;

    [ObservableProperty] private int _liveGear;
    [ObservableProperty] private string _liveGearText = "N";
    [ObservableProperty] private bool _liveRangeActive;
    [ObservableProperty] private bool _liveSplitterActive;
    [ObservableProperty] private bool _liveShiftDown;
    [ObservableProperty] private bool _liveShiftUp;
    [ObservableProperty] private bool _isHubRunning;
    [ObservableProperty] private bool _isAdvancedExpanded;

    public bool IsPreviewActive => _isPreviewActive;
    public bool IsDiagramLive => _isRuntimeControlling || _isPreviewActive;
    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);
    public bool HasRangeButtonError => !string.IsNullOrEmpty(RangeButtonError);
    public bool HasSplitterButtonError => !string.IsNullOrEmpty(SplitterButtonError);
    public bool CanAddSlot => SlotRows.Count < ShifterDefaults.MaxSlotCount;
    public int ButtonLimit => Math.Clamp(_readButtonLimit(), 0, 128);

    public int SelectedLayoutPresetIndex
    {
        get => _selectedLayoutPresetIndex;
        set
        {
            int clamped = value is >= 0 and <= 8 ? value : (int)ShifterLayoutPreset.SixSpeed;
            if (_selectedLayoutPresetIndex == clamped) return;
            _selectedLayoutPresetIndex = clamped;
            OnPropertyChanged(nameof(SelectedLayoutPresetIndex));
            if (!_refreshingSlots && CurrentProfile != null && IsHShifterMode && EffectiveHShifterAutoButtons)
            {
                ApplyLayoutPreset();
            }
        }
    }

    public ShifterViewModel(
        ProfileSession profileSession,
        ILocalizationManager localizationManager,
        IRuntimeSession? runtimeSession = null,
        Func<int>? readButtonLimit = null)
        : base(profileSession)
    {
        _localizationManager = localizationManager ?? throw new ArgumentNullException(nameof(localizationManager));
        _runtimeSession = runtimeSession;
        _readButtonLimit = readButtonLimit ?? (() => ResolvedProfile?.OutputMode == OutputDeviceMode.Xbox360 ? 14 : 128);

        _localizationManager.LanguageChanged += OnLanguageChanged;
        _localizationManager.PropertyChanged += OnLocalizationPropertyChanged;

        IsHubRunning = _runtimeSession?.IsRunning == true;
        StartObserving();
        RefreshSettings();
    }

    // 3 crystal-clear modes in the UI: Sequential, H-Shifter (Direct keys), Sequential -> H-Gate.
    // Legacy/saved Hybrid profiles still map cleanly without breaking compatibility.
    public string[] ShifterModeChoices =>
    [
        L("Shifter_Mode_Sequential", "Sequential (Shift Up / Down)"),
        L("Shifter_Mode_HShifter", "H-Shifter (Direct keys)"),
        L("Shifter_Mode_SequentialToH", "Sequential -> H-Gate")
    ];

    public string[] ActivationModeChoices =>
    [
        L("Shifter_Activation_Latch", "Latch (stay in gear)"),
        L("Shifter_Activation_Hold", "Hold (while key is held)"),
        L("Shifter_Activation_Pulse", "Pulse (timed press)")
    ];

    public string[] ModifierModeChoices =>
    [
        L("Shifter_ModifierMode_Toggle", "Toggle (LO / HI)"),
        L("Shifter_ModifierMode_Hold", "Hold")
    ];

    public string[] LayoutPresetChoices =>
    [
        L("Shifter_Layout_5Speed", "5-speed (R, 1–5)"),
        L("Shifter_Layout_6Speed", "6-speed (R, 1–6)"),
        L("Shifter_Layout_7Speed", "7-speed (R, 1–7)"),
        L("Shifter_Layout_8Speed", "8-speed (R, 1–8)"),
        L("Shifter_Layout_Truck12", "Truck 12-speed (R, 1–6 + Range)"),
        L("Shifter_Layout_Truck16", "Truck 16 / 18-speed (R, C, 1–6 + Range & Splitter)"),
        L("Shifter_Layout_Direct12", "Direct 12-speed (R, 1–12)"),
        L("Shifter_Layout_Direct16", "Direct 16-speed (R, 1–16)"),
        L("Shifter_Layout_Direct18", "Direct 18-speed (R, 1–18)")
    ];

    public string PressAnyKeyText => L("KeyBind_PressAnyKey", "Press any key...");
    public string NoneText => L("KeyBind_None", "None");

    public ShifterMode EffectiveShifterMode
    {
        get => CurrentProfile?.ShifterMode ?? ResolvedProfile?.ShifterMode ?? ShifterMode.Sequential;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveShifterMode == value && CurrentProfile.ShifterMode.HasValue) return;
            using var edit = _profileSession.BeginEditGroup(nameof(EffectiveShifterMode));
            CurrentProfile.ShifterMode = value;
            if (value != ShifterMode.Sequential && (CurrentProfile.HShifterSlots == null || CurrentProfile.HShifterSlots.Length == 0))
            {
                CurrentProfile.HShifterSlots = ShifterDefaults.CreateDefaultUnassignedSlots();
            }
            NotifyModeDependentProperties();
            RebuildSlotRows();
            if (value != ShifterMode.Sequential && EffectiveHShifterAutoButtons)
            {
                AssignFreeButtonsInternal(preserveExistingValid: true);
            }
            ResetPreview();
        }
    }

    public int SelectedShifterModeIndex
    {
        get => EffectiveShifterMode switch
        {
            ShifterMode.HShifter or ShifterMode.Hybrid => 1,
            ShifterMode.SequentialToH => 2,
            _ => 0
        };
        set
        {
            EffectiveShifterMode = value switch
            {
                1 => ShifterMode.HShifter,
                2 => ShifterMode.SequentialToH,
                _ => ShifterMode.Sequential
            };
        }
    }

    public bool EffectiveHShifterAutoButtons
    {
        get => CurrentProfile?.HShifterAutoButtons ?? ResolvedProfile?.HShifterAutoButtons ?? true;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterAutoButtons == value && CurrentProfile.HShifterAutoButtons.HasValue) return;
            using var edit = _profileSession.BeginEditGroup(nameof(EffectiveHShifterAutoButtons));
            CurrentProfile.HShifterAutoButtons = value;
            NotifyAutoButtonVisibility();
            if (value && IsHShifterMode)
            {
                AssignFreeButtonsInternal(preserveExistingValid: true);
            }
        }
    }

    public HShifterActivationMode EffectiveHShifterActivation
    {
        get => CurrentProfile?.HShifterActivation ?? ResolvedProfile?.HShifterActivation ?? HShifterActivationMode.Latch;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterActivation == value && CurrentProfile.HShifterActivation.HasValue) return;
            CurrentProfile.HShifterActivation = value;
            OnPropertyChanged(nameof(EffectiveHShifterActivation));
            OnPropertyChanged(nameof(SelectedActivationModeIndex));
            OnPropertyChanged(nameof(IsLatchOptionsVisible));
            OnPropertyChanged(nameof(IsPulseOptionsVisible));
        }
    }

    public int SelectedActivationModeIndex
    {
        get => (int)EffectiveHShifterActivation;
        set
        {
            if (value is >= 0 and <= 2) EffectiveHShifterActivation = (HShifterActivationMode)value;
        }
    }

    public bool EffectiveHShifterToggleNeutralOnRepress
    {
        get => CurrentProfile?.HShifterToggleNeutralOnRepress ?? ResolvedProfile?.HShifterToggleNeutralOnRepress ?? true;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterToggleNeutralOnRepress == value && CurrentProfile.HShifterToggleNeutralOnRepress.HasValue) return;
            CurrentProfile.HShifterToggleNeutralOnRepress = value;
            OnPropertyChanged(nameof(EffectiveHShifterToggleNeutralOnRepress));
        }
    }

    public int EffectiveHShifterPulseMs
    {
        get => Math.Clamp(CurrentProfile?.HShifterPulseMs ?? ResolvedProfile?.HShifterPulseMs ?? ShifterDefaults.DefaultPulseMs,
            ShifterDefaults.MinPulseMs, ShifterDefaults.MaxPulseMs);
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, ShifterDefaults.MinPulseMs, ShifterDefaults.MaxPulseMs);
            if (EffectiveHShifterPulseMs == clamped && CurrentProfile.HShifterPulseMs.HasValue) return;
            CurrentProfile.HShifterPulseMs = clamped;
            OnPropertyChanged(nameof(EffectiveHShifterPulseMs));
        }
    }

    public int EffectiveHShifterNeutralGapMs
    {
        get => Math.Clamp(CurrentProfile?.HShifterNeutralGapMs ?? ResolvedProfile?.HShifterNeutralGapMs ?? 0,
            0, ShifterDefaults.MaxNeutralGapMs);
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, ShifterDefaults.MaxNeutralGapMs);
            if (EffectiveHShifterNeutralGapMs == clamped && CurrentProfile.HShifterNeutralGapMs.HasValue) return;
            CurrentProfile.HShifterNeutralGapMs = clamped;
            OnPropertyChanged(nameof(EffectiveHShifterNeutralGapMs));
        }
    }

    public bool EffectiveHShifterAutoRangeSplitter
    {
        get => CurrentProfile?.HShifterAutoRangeSplitter ?? ResolvedProfile?.HShifterAutoRangeSplitter ?? false;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterAutoRangeSplitter == value && CurrentProfile.HShifterAutoRangeSplitter.HasValue) return;
            CurrentProfile.HShifterAutoRangeSplitter = value;
            OnPropertyChanged(nameof(EffectiveHShifterAutoRangeSplitter));
        }
    }

    public int EffectiveHShifterNeutralKey
    {
        get => CurrentProfile?.HShifterNeutralKey ?? ResolvedProfile?.HShifterNeutralKey ?? 0;
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, 255);
            if (EffectiveHShifterNeutralKey == clamped && CurrentProfile.HShifterNeutralKey.HasValue) return;
            CurrentProfile.HShifterNeutralKey = clamped;
            OnPropertyChanged(nameof(EffectiveHShifterNeutralKey));
            ValidateSlots();
        }
    }

    public int EffectiveShiftPulseMinMs
    {
        get => Math.Clamp(CurrentProfile?.ShiftPulseMinMs ?? ResolvedProfile?.ShiftPulseMinMs ?? 0, 0, ShifterDefaults.MaxTimingMs);
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, ShifterDefaults.MaxTimingMs);
            if (EffectiveShiftPulseMinMs == clamped && CurrentProfile.ShiftPulseMinMs.HasValue) return;
            CurrentProfile.ShiftPulseMinMs = clamped;
            OnPropertyChanged(nameof(EffectiveShiftPulseMinMs));
        }
    }

    public int EffectiveShiftDebounceMs
    {
        get => Math.Clamp(CurrentProfile?.ShiftDebounceMs ?? ResolvedProfile?.ShiftDebounceMs ?? 0, 0, ShifterDefaults.MaxTimingMs);
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, ShifterDefaults.MaxTimingMs);
            if (EffectiveShiftDebounceMs == clamped && CurrentProfile.ShiftDebounceMs.HasValue) return;
            CurrentProfile.ShiftDebounceMs = clamped;
            OnPropertyChanged(nameof(EffectiveShiftDebounceMs));
        }
    }

    // Truck Range Modifier
    public bool EffectiveHShifterRangeEnabled
    {
        get => CurrentProfile?.HShifterRangeEnabled ?? ResolvedProfile?.HShifterRangeEnabled ?? false;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterRangeEnabled == value && CurrentProfile.HShifterRangeEnabled.HasValue) return;
            using var edit = _profileSession.BeginEditGroup(nameof(EffectiveHShifterRangeEnabled));
            CurrentProfile.HShifterRangeEnabled = value;
            if (!value && EffectiveHShifterAutoButtons)
            {
                CurrentProfile.HShifterRangeButton = 0;
            }
            OnPropertyChanged(nameof(EffectiveHShifterRangeEnabled));
            OnPropertyChanged(nameof(IsRangeAutoButtonBadgeVisible));
            OnPropertyChanged(nameof(HasAnyTruckModifierEnabled));
            OnPropertyChanged(nameof(IsTruckModifiersCardVisible));
            OnPropertyChanged(nameof(EffectiveHShifterRangeButton));
            OnPropertyChanged(nameof(RangeAutoButtonBadge));
            if (value && EffectiveHShifterAutoButtons && IsHShifterMode)
            {
                AssignFreeButtonsInternal(preserveExistingValid: true);
            }
            else
            {
                ValidateSlots();
            }
        }
    }

    public int EffectiveHShifterRangeKey
    {
        get => CurrentProfile?.HShifterRangeKey ?? ResolvedProfile?.HShifterRangeKey ?? 0;
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, 255);
            if (EffectiveHShifterRangeKey == clamped && CurrentProfile.HShifterRangeKey.HasValue) return;
            CurrentProfile.HShifterRangeKey = clamped;
            OnPropertyChanged(nameof(EffectiveHShifterRangeKey));
            ValidateSlots();
        }
    }

    public int EffectiveHShifterRangeButton
    {
        get => CurrentProfile?.HShifterRangeButton ?? ResolvedProfile?.HShifterRangeButton ?? 0;
        set
        {
            if (CurrentProfile == null) return;
            int coerced = ShifterSlotRowViewModel.CoerceOutputButton(EffectiveHShifterRangeButton, value);
            if (EffectiveHShifterRangeButton == coerced && CurrentProfile.HShifterRangeButton.HasValue) return;
            CurrentProfile.HShifterRangeButton = coerced;
            OnPropertyChanged(nameof(EffectiveHShifterRangeButton));
            OnPropertyChanged(nameof(RangeAutoButtonBadge));
            ValidateSlots();
        }
    }

    public string RangeAutoButtonBadge => EffectiveHShifterRangeButton > 0 ? "B" + EffectiveHShifterRangeButton : "—";

    public int SelectedRangeModeIndex
    {
        get => (int)(CurrentProfile?.HShifterRangeMode ?? ResolvedProfile?.HShifterRangeMode ?? ShifterModifierMode.Toggle);
        set
        {
            if (CurrentProfile == null || value is < 0 or > 1) return;
            var mode = (ShifterModifierMode)value;
            if (CurrentProfile.HShifterRangeMode == mode) return;
            CurrentProfile.HShifterRangeMode = mode;
            OnPropertyChanged(nameof(SelectedRangeModeIndex));
        }
    }

    // Truck Splitter Modifier
    public bool EffectiveHShifterSplitterEnabled
    {
        get => CurrentProfile?.HShifterSplitterEnabled ?? ResolvedProfile?.HShifterSplitterEnabled ?? false;
        set
        {
            if (CurrentProfile == null) return;
            if (EffectiveHShifterSplitterEnabled == value && CurrentProfile.HShifterSplitterEnabled.HasValue) return;
            using var edit = _profileSession.BeginEditGroup(nameof(EffectiveHShifterSplitterEnabled));
            CurrentProfile.HShifterSplitterEnabled = value;
            if (!value && EffectiveHShifterAutoButtons)
            {
                CurrentProfile.HShifterSplitterButton = 0;
            }
            OnPropertyChanged(nameof(EffectiveHShifterSplitterEnabled));
            OnPropertyChanged(nameof(IsSplitterAutoButtonBadgeVisible));
            OnPropertyChanged(nameof(HasAnyTruckModifierEnabled));
            OnPropertyChanged(nameof(IsTruckModifiersCardVisible));
            OnPropertyChanged(nameof(EffectiveHShifterSplitterButton));
            OnPropertyChanged(nameof(SplitterAutoButtonBadge));
            if (value && EffectiveHShifterAutoButtons && IsHShifterMode)
            {
                AssignFreeButtonsInternal(preserveExistingValid: true);
            }
            else
            {
                ValidateSlots();
            }
        }
    }

    public int EffectiveHShifterSplitterKey
    {
        get => CurrentProfile?.HShifterSplitterKey ?? ResolvedProfile?.HShifterSplitterKey ?? 0;
        set
        {
            if (CurrentProfile == null) return;
            int clamped = Math.Clamp(value, 0, 255);
            if (EffectiveHShifterSplitterKey == clamped && CurrentProfile.HShifterSplitterKey.HasValue) return;
            CurrentProfile.HShifterSplitterKey = clamped;
            OnPropertyChanged(nameof(EffectiveHShifterSplitterKey));
            ValidateSlots();
        }
    }

    public int EffectiveHShifterSplitterButton
    {
        get => CurrentProfile?.HShifterSplitterButton ?? ResolvedProfile?.HShifterSplitterButton ?? 0;
        set
        {
            if (CurrentProfile == null) return;
            int coerced = ShifterSlotRowViewModel.CoerceOutputButton(EffectiveHShifterSplitterButton, value);
            if (EffectiveHShifterSplitterButton == coerced && CurrentProfile.HShifterSplitterButton.HasValue) return;
            CurrentProfile.HShifterSplitterButton = coerced;
            OnPropertyChanged(nameof(EffectiveHShifterSplitterButton));
            OnPropertyChanged(nameof(SplitterAutoButtonBadge));
            ValidateSlots();
        }
    }

    public string SplitterAutoButtonBadge => EffectiveHShifterSplitterButton > 0 ? "B" + EffectiveHShifterSplitterButton : "—";

    public int SelectedSplitterModeIndex
    {
        get => (int)(CurrentProfile?.HShifterSplitterMode ?? ResolvedProfile?.HShifterSplitterMode ?? ShifterModifierMode.Toggle);
        set
        {
            if (CurrentProfile == null || value is < 0 or > 1) return;
            var mode = (ShifterModifierMode)value;
            if (CurrentProfile.HShifterSplitterMode == mode) return;
            CurrentProfile.HShifterSplitterMode = mode;
            OnPropertyChanged(nameof(SelectedSplitterModeIndex));
        }
    }

    public bool IsHShifterMode => EffectiveShifterMode != ShifterMode.Sequential;
    public bool IsDirectKeyBindingVisible => EffectiveShifterMode is ShifterMode.HShifter or ShifterMode.Hybrid;
    public bool IsSequentialKeysSummaryVisible => EffectiveShifterMode is ShifterMode.Sequential or ShifterMode.SequentialToH;
    public bool IsSequentialTimingVisible => EffectiveShifterMode is ShifterMode.Sequential or ShifterMode.Hybrid or ShifterMode.SequentialToH;
    public bool IsSequentialPulseVisible => EffectiveShifterMode is ShifterMode.Sequential or ShifterMode.Hybrid;
    public bool IsSequentialToHHintVisible => EffectiveShifterMode == ShifterMode.SequentialToH;
    public bool IsLatchOptionsVisible => IsHShifterMode && EffectiveShifterMode != ShifterMode.SequentialToH && EffectiveHShifterActivation == HShifterActivationMode.Latch;
    public bool IsPulseOptionsVisible => IsHShifterMode && EffectiveHShifterActivation == HShifterActivationMode.Pulse;
    public bool HasAnyTruckModifierEnabled => EffectiveHShifterRangeEnabled || EffectiveHShifterSplitterEnabled;
    public bool IsTruckModifiersCardVisible => IsHShifterMode && HasAnyTruckModifierEnabled;
    public bool IsXboxOutputWarningVisible => IsHShifterMode && ResolvedProfile?.OutputMode == OutputDeviceMode.Xbox360 && ButtonLimit < ShifterDefaults.FirstGearButton + Math.Max(6, SlotRows.Count);
    public bool IsAutoOutputButtonsVisible => IsHShifterMode && EffectiveHShifterAutoButtons;
    public bool IsCustomOutputButtonsVisible => IsHShifterMode && !EffectiveHShifterAutoButtons;
    public bool IsRangeAutoButtonBadgeVisible => EffectiveHShifterRangeEnabled && EffectiveHShifterAutoButtons;
    public bool IsSplitterAutoButtonBadgeVisible => EffectiveHShifterSplitterEnabled && EffectiveHShifterAutoButtons;
    public bool IsSimpleKeyBindingListVisible => IsDirectKeyBindingVisible && EffectiveHShifterAutoButtons;

    public string SequentialKeysSummary
    {
        get
        {
            string down = FormatPair(ResolvedProfile?.KeyShiftDown1 ?? 0, ResolvedProfile?.KeyShiftDown2 ?? 0);
            string up = FormatPair(ResolvedProfile?.KeyShiftUp1 ?? 0, ResolvedProfile?.KeyShiftUp2 ?? 0);
            return string.Format(L("Shifter_ShiftKeysFormat", "Shift Down: {0}  ·  Shift Up: {1}"), down, up);
        }
    }

    private string FormatPair(int k1, int k2)
    {
        if (k1 == 0 && k2 == 0) return NoneText;
        if (k1 != 0 && k2 != 0) return $"{KeyNameFormatter.Format(k1)} / {KeyNameFormatter.Format(k2)}";
        return KeyNameFormatter.Format(k1 != 0 ? k1 : k2);
    }

    public string ModeDescription => EffectiveShifterMode switch
    {
        ShifterMode.HShifter or ShifterMode.Hybrid => L("Shifter_ModeDesc_HShifter", "Press a dedicated keyboard key for each gear (R, 1–6…)."),
        ShifterMode.SequentialToH => L("Shifter_ModeDesc_SequentialToH", "Shift Up / Shift Down keys step through R ↔ N ↔ forward gears on H-shifter buttons."),
        _ => L("Shifter_ModeDesc_Sequential", "Classic sequential Shift Up and Shift Down using buttons 1 and 2.")
    };

    public void UpdateLiveState(
        int gear,
        string gearLabel,
        bool rangeActive,
        bool splitterActive,
        bool running,
        bool activelyControlling = true,
        bool shiftDown = false,
        bool shiftUp = false)
    {
        if (IsHubRunning != running) IsHubRunning = running;
        bool runtimeDriving = running && activelyControlling;
        bool wasDriving = _isRuntimeControlling;
        _isRuntimeControlling = runtimeDriving;

        if (runtimeDriving)
        {
            if (_isPreviewActive)
            {
                _previewInput.Clear();
                _previewProcessor.Reset();
                _previewShiftUpFlashRemaining = 0;
                _previewShiftDownFlashRemaining = 0;
                _isPreviewActive = false;
            }
            ApplyDiagramState(gear, gearLabel, rangeActive, splitterActive, shiftDown, shiftUp, highlightActive: true);
        }
        else if (!_isPreviewActive)
        {
            ApplyDiagramState(0, "N", false, false, false, false, highlightActive: false);
        }

        if (wasDriving != _isRuntimeControlling)
        {
            OnPropertyChanged(nameof(IsDiagramLive));
        }
    }

    public bool HandlePreviewKey(int virtualKeyCode, bool isDown)
    {
        if (virtualKeyCode <= 0 || _isRuntimeControlling || ResolvedProfile == null) return false;

        if (!IsRelevantPreviewKey(ResolvedProfile, virtualKeyCode))
        {
            if (!isDown && _previewInput.Contains(virtualKeyCode))
            {
                _previewInput.SetKey(virtualKeyCode, false);
                TickPreview(0.016);
            }
            return false;
        }

        if (!_isPreviewActive)
        {
            _previewProcessor.Reset();
            _previewInput.Clear();
            _previewProcessor.Process(ResolvedProfile, _previewInput, true, false, false, 0.016, ButtonLimit);
            _isPreviewActive = true;
            OnPropertyChanged(nameof(IsDiagramLive));
        }

        _previewInput.SetKey(virtualKeyCode, isDown);
        TickPreview(0.016);
        return true;
    }

    public void TickPreview(double dtSeconds)
    {
        if (_isRuntimeControlling || !_isPreviewActive || ResolvedProfile == null) return;
        var profile = ResolvedProfile;
        _previewShiftUpFlashRemaining = Math.Max(0, _previewShiftUpFlashRemaining - dtSeconds);
        _previewShiftDownFlashRemaining = Math.Max(0, _previewShiftDownFlashRemaining - dtSeconds);
        bool rawDown = ControlTickRules.EitherDown(_previewInput, profile.KeyShiftDown1, profile.KeyShiftDown2);
        bool rawUp = ControlTickRules.EitherDown(_previewInput, profile.KeyShiftUp1, profile.KeyShiftUp2);
        var output = _previewProcessor.Process(profile, _previewInput, true, rawDown, rawUp, dtSeconds, ButtonLimit);
        if (output.ShiftUp) _previewShiftUpFlashRemaining = 0.12;
        if (output.ShiftDown) _previewShiftDownFlashRemaining = 0.12;
        ApplyDiagramState(
            output.InNeutralGap ? 0 : output.CurrentGear,
            output.InNeutralGap ? "N" : output.CurrentGearLabel,
            output.RangeActive, output.SplitterActive,
            output.ShiftDown || _previewShiftDownFlashRemaining > 0,
            output.ShiftUp || _previewShiftUpFlashRemaining > 0,
            highlightActive: true);
    }

    public void ResetPreview()
    {
        _previewInput.Clear();
        _previewProcessor.Reset();
        _previewShiftUpFlashRemaining = 0;
        _previewShiftDownFlashRemaining = 0;
        bool wasPreview = _isPreviewActive;
        _isPreviewActive = false;
        if (!_isRuntimeControlling)
        {
            ApplyDiagramState(0, "N", false, false, false, false, highlightActive: false);
        }
        if (wasPreview)
        {
            OnPropertyChanged(nameof(IsDiagramLive));
        }
    }

    private void ApplyDiagramState(
        int gear,
        string gearLabel,
        bool rangeActive,
        bool splitterActive,
        bool shiftDown,
        bool shiftUp,
        bool highlightActive)
    {
        string normalized = string.IsNullOrWhiteSpace(gearLabel) ? "N" : gearLabel;
        if (LiveGear != gear) LiveGear = gear;
        if (LiveGearText != normalized) LiveGearText = normalized;
        if (LiveRangeActive != rangeActive) LiveRangeActive = rangeActive;
        if (LiveSplitterActive != splitterActive) LiveSplitterActive = splitterActive;
        if (LiveShiftDown != shiftDown) LiveShiftDown = shiftDown;
        if (LiveShiftUp != shiftUp) LiveShiftUp = shiftUp;
        foreach (var row in SlotRows)
            row.IsActive = highlightActive && row.Gear == gear;
    }

    private static bool KeyMatches(int boundKey, int pressedVk)
    {
        if (boundKey == 0 || pressedVk == 0) return false;
        if (boundKey == pressedVk) return true;
        return boundKey switch
        {
            0x10 => pressedVk is 0xA0 or 0xA1,
            0x11 => pressedVk is 0xA2 or 0xA3,
            0x12 => pressedVk is 0xA4 or 0xA5,
            _ => false
        };
    }

    private bool IsRelevantPreviewKey(ResolvedProfile profile, int vk)
    {
        if (vk <= 0) return false;
        if (profile.ShifterMode is ShifterMode.Sequential or ShifterMode.Hybrid or ShifterMode.SequentialToH)
        {
            if (KeyMatches(profile.KeyShiftUp1, vk) || KeyMatches(profile.KeyShiftUp2, vk) ||
                KeyMatches(profile.KeyShiftDown1, vk) || KeyMatches(profile.KeyShiftDown2, vk))
                return true;
        }
        if (profile.ShifterMode == ShifterMode.Sequential) return false;
        if (KeyMatches(profile.HShifterNeutralKey, vk)) return true;
        if (profile.HShifterRangeEnabled && KeyMatches(profile.HShifterRangeKey, vk)) return true;
        if (profile.HShifterSplitterEnabled && KeyMatches(profile.HShifterSplitterKey, vk)) return true;
        if (profile.ShifterMode is ShifterMode.HShifter or ShifterMode.Hybrid)
        {
            foreach (var row in SlotRows)
                if (KeyMatches(row.Key, vk)) return true;
        }
        return false;
    }

    [RelayCommand]
    public void ApplyLayoutPreset()
    {
        if (CurrentProfile == null || !IsHShifterMode) return;
        var preset = SelectedLayoutPresetIndex is >= 0 and <= 8
            ? (ShifterLayoutPreset)SelectedLayoutPresetIndex
            : ShifterLayoutPreset.SixSpeed;
        var (templateSlots, enableRange, enableSplitter) = ShifterDefaults.CreatePreset(preset);

        var existingKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in SlotRows)
        {
            if (row.Key != 0 && !existingKeys.ContainsKey(row.GearCode))
                existingKeys[row.GearCode] = row.Key;
        }
        var slots = templateSlots.Select(s =>
        {
            string code = ShifterDefaults.SlotCode(s);
            return existingKeys.TryGetValue(code, out int key) ? s with { Key = key } : s;
        }).ToArray();

        using var edit = _profileSession.BeginEditGroup(nameof(ApplyLayoutPreset));
        CurrentProfile.HShifterSlots = slots;
        CurrentProfile.HShifterRangeEnabled = enableRange;
        CurrentProfile.HShifterSplitterEnabled = enableSplitter;
        if (!enableRange) { CurrentProfile.HShifterRangeKey = 0; CurrentProfile.HShifterRangeButton = 0; }
        if (!enableSplitter) { CurrentProfile.HShifterSplitterKey = 0; CurrentProfile.HShifterSplitterButton = 0; }
        RefreshSettings();
        if (EffectiveHShifterAutoButtons)
        {
            AssignFreeButtonsInternal(preserveExistingValid: false);
        }
        ResetPreview();
    }

    [RelayCommand]
    public void AddSlot()
    {
        if (CurrentProfile == null || !IsHShifterMode || SlotRows.Count >= ShifterDefaults.MaxSlotCount) return;
        using var edit = _profileSession.BeginEditGroup(nameof(AddSlot));
        int nextId = 1;
        while (SlotRows.Any(r => r.Gear == nextId)) nextId++;
        int nextNumber = SlotRows.Count(r => r.Gear > 0) + 1;
        string label = nextNumber.ToString(CultureInfo.InvariantCulture);
        while (SlotRows.Any(r => string.Equals(r.GearCode, label, StringComparison.OrdinalIgnoreCase)))
        {
            nextNumber++;
            label = nextNumber.ToString(CultureInfo.InvariantCulture);
        }

        _refreshingSlots = true;
        try
        {
            SlotRows.Add(CreateRow(new ShifterGearSlot(nextId, 0, 0, label)));
            UpdateCanDeleteFlags();
        }
        finally { _refreshingSlots = false; }
        OnPropertyChanged(nameof(CanAddSlot));
        OnPropertyChanged(nameof(IsXboxOutputWarningVisible));
        SaveSlots();
        if (EffectiveHShifterAutoButtons)
        {
            AssignFreeButtonsInternal(preserveExistingValid: true);
        }
    }

    private void DeleteSlot(ShifterSlotRowViewModel row)
    {
        if (CurrentProfile == null || SlotRows.Count <= 1) return;
        using var edit = _profileSession.BeginEditGroup(nameof(DeleteSlot));
        _refreshingSlots = true;
        try
        {
            SlotRows.Remove(row);
            UpdateCanDeleteFlags();
        }
        finally { _refreshingSlots = false; }
        OnPropertyChanged(nameof(CanAddSlot));
        OnPropertyChanged(nameof(IsXboxOutputWarningVisible));
        SaveSlots();
    }

    private void MoveSlot(ShifterSlotRowViewModel row, int delta)
    {
        int index = SlotRows.IndexOf(row);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= SlotRows.Count) return;
        using var edit = _profileSession.BeginEditGroup(nameof(MoveSlot));
        _refreshingSlots = true;
        try { SlotRows.Move(index, target); }
        finally { _refreshingSlots = false; }
        SaveSlots();
    }

    private void ToggleSlotReverse(ShifterSlotRowViewModel row)
    {
        if (CurrentProfile == null) return;
        using var edit = _profileSession.BeginEditGroup(nameof(ToggleSlotReverse));
        int nextId;
        if (row.IsReverse)
        {
            nextId = 1;
            while (SlotRows.Any(r => !ReferenceEquals(r, row) && r.Gear == nextId)) nextId++;
        }
        else
        {
            nextId = -1;
            while (SlotRows.Any(r => !ReferenceEquals(r, row) && r.Gear == nextId)) nextId--;
        }
        row.Gear = nextId;
        row.NotifyDirectionChanged();
        SaveSlots();
    }

    [RelayCommand]
    public void ApplyNumpadPreset()
    {
        if (CurrentProfile == null || !IsDirectKeyBindingVisible) return;
        using var edit = _profileSession.BeginEditGroup(nameof(ApplyNumpadPreset));
        int[] forwardKeys = [0x67, 0x64, 0x68, 0x65, 0x69, 0x66, 0x63, 0x62];
        _refreshingSlots = true;
        try
        {
            CurrentProfile.HShifterNeutralKey = 0x60; // Num 0 -> N
            bool reverseAssigned = false;
            int forwardIdx = 0;
            foreach (var row in SlotRows)
            {
                if (row.IsReverse && !reverseAssigned)
                {
                    row.Key = 0x61; // Num 1 -> R
                    reverseAssigned = true;
                }
                else if (!row.IsReverse && forwardIdx < forwardKeys.Length)
                {
                    row.Key = forwardKeys[forwardIdx++];
                }
            }
        }
        finally { _refreshingSlots = false; }
        OnPropertyChanged(nameof(EffectiveHShifterNeutralKey));
        SaveSlots();
    }

    [RelayCommand]
    public void AutoAssignButtons()
    {
        if (CurrentProfile == null || !IsHShifterMode) return;
        bool hasUnassignedOrConflict = HasValidationError ||
            SlotRows.Any(r => r.Button == 0) ||
            (EffectiveHShifterRangeEnabled && EffectiveHShifterRangeButton == 0) ||
            (EffectiveHShifterSplitterEnabled && EffectiveHShifterSplitterButton == 0);
        AssignFreeButtonsInternal(preserveExistingValid: hasUnassignedOrConflict);
    }

    private void AssignFreeButtonsInternal(bool preserveExistingValid)
    {
        if (CurrentProfile == null || !IsHShifterMode) return;
        using var edit = _profileSession.BeginEditGroup(nameof(AutoAssignButtons));
        int maxBtn = Math.Min(128, ButtonLimit);
        var taken = new HashSet<int>((ResolvedProfile?.VirtualButtons ?? []).Where(b => b != null).Select(b => b.Button));

        int NextFree(int start)
        {
            int candidate = Math.Max(ShifterDefaults.FirstGearButton, start);
            while (taken.Contains(candidate) && candidate <= maxBtn) candidate++;
            return candidate <= maxBtn ? candidate : 0;
        }

        _refreshingSlots = true;
        try
        {
            if (preserveExistingValid)
            {
                foreach (var row in SlotRows)
                {
                    if (row.Button >= ShifterDefaults.FirstGearButton && row.Button <= maxBtn && taken.Add(row.Button))
                        continue;
                    row.Button = 0;
                }
                if (EffectiveHShifterRangeEnabled &&
                    !(EffectiveHShifterRangeButton >= ShifterDefaults.FirstGearButton && EffectiveHShifterRangeButton <= maxBtn && taken.Add(EffectiveHShifterRangeButton)))
                {
                    CurrentProfile.HShifterRangeButton = 0;
                }
                if (EffectiveHShifterSplitterEnabled &&
                    !(EffectiveHShifterSplitterButton >= ShifterDefaults.FirstGearButton && EffectiveHShifterSplitterButton <= maxBtn && taken.Add(EffectiveHShifterSplitterButton)))
                {
                    CurrentProfile.HShifterSplitterButton = 0;
                }
            }
            else
            {
                foreach (var row in SlotRows) row.Button = 0;
                if (EffectiveHShifterRangeEnabled) CurrentProfile.HShifterRangeButton = 0;
                if (EffectiveHShifterSplitterEnabled) CurrentProfile.HShifterSplitterButton = 0;
            }

            int cursor = ShifterDefaults.FirstGearButton;
            foreach (var row in SlotRows)
            {
                if (row.Button != 0) continue;
                int assigned = NextFree(cursor);
                if (assigned == 0) break;
                row.Button = assigned;
                taken.Add(assigned);
                cursor = assigned + 1;
            }
            if (EffectiveHShifterRangeEnabled && (CurrentProfile.HShifterRangeButton ?? EffectiveHShifterRangeButton) == 0)
            {
                int assigned = NextFree(cursor);
                if (assigned != 0)
                {
                    CurrentProfile.HShifterRangeButton = assigned;
                    taken.Add(assigned);
                    cursor = assigned + 1;
                }
            }
            if (EffectiveHShifterSplitterEnabled && (CurrentProfile.HShifterSplitterButton ?? EffectiveHShifterSplitterButton) == 0)
            {
                int assigned = NextFree(cursor);
                if (assigned != 0)
                {
                    CurrentProfile.HShifterSplitterButton = assigned;
                    taken.Add(assigned);
                }
            }
        }
        finally { _refreshingSlots = false; }

        foreach (var row in SlotRows) row.RefreshLabels();
        OnPropertyChanged(nameof(EffectiveHShifterRangeButton));
        OnPropertyChanged(nameof(RangeAutoButtonBadge));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterButton));
        OnPropertyChanged(nameof(SplitterAutoButtonBadge));
        SaveSlots();
    }

    [RelayCommand]
    public void ClearAllButtons()
    {
        if (CurrentProfile == null) return;
        using var edit = _profileSession.BeginEditGroup(nameof(ClearAllButtons));
        _refreshingSlots = true;
        try
        {
            foreach (var row in SlotRows) row.Button = 0;
            CurrentProfile.HShifterRangeButton = 0;
            CurrentProfile.HShifterSplitterButton = 0;
        }
        finally { _refreshingSlots = false; }
        foreach (var row in SlotRows) row.RefreshLabels();
        OnPropertyChanged(nameof(EffectiveHShifterRangeButton));
        OnPropertyChanged(nameof(RangeAutoButtonBadge));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterButton));
        OnPropertyChanged(nameof(SplitterAutoButtonBadge));
        SaveSlots();
    }

    [RelayCommand]
    public void ClearAllKeys()
    {
        if (CurrentProfile == null) return;
        using var edit = _profileSession.BeginEditGroup(nameof(ClearAllKeys));
        _refreshingSlots = true;
        try
        {
            CurrentProfile.HShifterNeutralKey = 0;
            CurrentProfile.HShifterRangeKey = 0;
            CurrentProfile.HShifterSplitterKey = 0;
            foreach (var row in SlotRows) row.Key = 0;
        }
        finally { _refreshingSlots = false; }
        OnPropertyChanged(nameof(EffectiveHShifterNeutralKey));
        OnPropertyChanged(nameof(EffectiveHShifterRangeKey));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterKey));
        SaveSlots();
    }

    private ShifterSlotRowViewModel CreateRow(ShifterGearSlot slot) =>
        new(slot.Gear, ShifterDefaults.SlotCode(slot), slot.Key, slot.Button,
            SaveSlots, DeleteSlot, MoveSlot, ToggleSlotReverse, FormatButtonLabel)
        {
            IsActive = IsDiagramLive && LiveGear == slot.Gear
        };

    private void UpdateCanDeleteFlags()
    {
        bool canDelete = SlotRows.Count > 1;
        foreach (var row in SlotRows) row.CanDelete = canDelete;
    }

    private void RebuildSlotRows()
    {
        if (_refreshingSlots) return;
        _refreshingSlots = true;
        try
        {
            var source = (CurrentProfile?.HShifterSlots ?? ResolvedProfile?.HShifterSlots ?? [])
                .Where(s => s != null && s.Gear != 0)
                .Take(ShifterDefaults.MaxSlotCount)
                .ToArray();

            if (source.Length == 0)
                source = ShifterDefaults.CreateDefaultUnassignedSlots();

            if (SlotRows.Count == source.Length && SlotRows.Select(r => r.ToSlot()).SequenceEqual(source))
            {
                UpdateCanDeleteFlags();
                ValidateSlots();
                return;
            }

            SlotRows.Clear();
            foreach (var slot in source) SlotRows.Add(CreateRow(slot));
            UpdateCanDeleteFlags();
            OnPropertyChanged(nameof(CanAddSlot));
            OnPropertyChanged(nameof(IsXboxOutputWarningVisible));
            ValidateSlots();
        }
        finally { _refreshingSlots = false; }
    }

    private void SaveSlots()
    {
        if (_refreshingSlots || CurrentProfile == null) return;
        var updated = SlotRows.Select(r => r.ToSlot()).ToArray();
        _refreshingSlots = true;
        try
        {
            CurrentProfile.HShifterSlots = updated;
        }
        finally { _refreshingSlots = false; }
        ValidateSlots();
    }

    private void ValidateSlots()
    {
        if (ResolvedProfile == null) return;
        var nonShifterKeys = ResolvedProfile.GetReservedNonShifterKeys().Where(k => k != 0).ToHashSet();
        int neutralKey = EffectiveHShifterNeutralKey;
        int rangeKey = EffectiveHShifterRangeEnabled ? EffectiveHShifterRangeKey : 0;
        int splitterKey = EffectiveHShifterSplitterEnabled ? EffectiveHShifterSplitterKey : 0;

        bool checkSlotKeys = IsDirectKeyBindingVisible;
        var slotKeys = checkSlotKeys ? SlotRows.Where(r => r.Key != 0).Select(r => r.Key).ToList() : [];

        string KeyConflictText(int key) =>
            string.Format(L("Output_ButtonsKeyConflict", "Not applied: {0} is already assigned to another action."), KeyNameFormatter.Format(key));

        NeutralKeyError = IsHShifterMode && neutralKey != 0 &&
            (nonShifterKeys.Contains(neutralKey) || slotKeys.Contains(neutralKey) || neutralKey == rangeKey || neutralKey == splitterKey)
            ? KeyConflictText(neutralKey)
            : null;

        RangeKeyError = IsHShifterMode && EffectiveHShifterRangeEnabled && rangeKey != 0 &&
            (nonShifterKeys.Contains(rangeKey) || slotKeys.Contains(rangeKey) || rangeKey == neutralKey || rangeKey == splitterKey)
            ? KeyConflictText(rangeKey)
            : null;

        SplitterKeyError = IsHShifterMode && EffectiveHShifterSplitterEnabled && splitterKey != 0 &&
            (nonShifterKeys.Contains(splitterKey) || slotKeys.Contains(splitterKey) || splitterKey == neutralKey || splitterKey == rangeKey)
            ? KeyConflictText(splitterKey)
            : null;

        var virtualButtonOwners = new Dictionary<int, string>();
        foreach (var vb in ResolvedProfile.VirtualButtons)
            if (vb != null && vb.Button >= ShifterDefaults.FirstGearButton && !virtualButtonOwners.ContainsKey(vb.Button))
                virtualButtonOwners[vb.Button] = string.IsNullOrWhiteSpace(vb.Name) ? FormatButtonLabel(vb.Button) : vb.Name;

        int maxBtn = Math.Min(128, ButtonLimit);
        string? DescribeButtonError(int button, object owner)
        {
            if (!IsHShifterMode || button == 0) return null;
            if (button < ShifterDefaults.FirstGearButton || button > maxBtn)
                return string.Format(L("Shifter_ButtonOutOfRange", "Button must be 0 or 3–{0}."), maxBtn);
            if (virtualButtonOwners.TryGetValue(button, out var vbName))
                return string.Format(L("Shifter_ButtonConflictFormat", "Button {0} is already used by: {1}"), button, vbName);
            foreach (var other in SlotRows)
                if (!ReferenceEquals(other, owner) && other.Button == button)
                    return string.Format(L("Shifter_ButtonConflictFormat", "Button {0} is already used by: {1}"), button, other.GearCode);
            if (!ReferenceEquals("Range", owner) && EffectiveHShifterRangeEnabled && EffectiveHShifterRangeButton == button)
                return string.Format(L("Shifter_ButtonConflictFormat", "Button {0} is already used by: {1}"), button, L("Shifter_RangeTitle", "Range"));
            if (!ReferenceEquals("Splitter", owner) && EffectiveHShifterSplitterEnabled && EffectiveHShifterSplitterButton == button)
                return string.Format(L("Shifter_ButtonConflictFormat", "Button {0} is already used by: {1}"), button, L("Shifter_SplitterTitle", "Splitter"));
            return null;
        }

        foreach (var row in SlotRows)
        {
            row.KeyError = checkSlotKeys && row.Key != 0 &&
                (nonShifterKeys.Contains(row.Key) || row.Key == neutralKey || row.Key == rangeKey || row.Key == splitterKey ||
                 SlotRows.Any(other => !ReferenceEquals(other, row) && other.Key == row.Key))
                ? KeyConflictText(row.Key)
                : null;
            row.ButtonError = DescribeButtonError(row.Button, row);
        }

        RangeButtonError = EffectiveHShifterRangeEnabled ? DescribeButtonError(EffectiveHShifterRangeButton, "Range") : null;
        SplitterButtonError = EffectiveHShifterSplitterEnabled ? DescribeButtonError(EffectiveHShifterSplitterButton, "Splitter") : null;

        ValidationError = ShifterProcessor.Validate(
            ResolvedProfile,
            ButtonLimit,
            ResolvedProfile.GetReservedNonShifterKeys(),
            ResolvedProfile.VirtualButtons.Where(b => b != null).Select(b => b.Button));
    }

    private string FormatButtonLabel(int button) => button == 0
        ? L("Shifter_ButtonUnassigned", "Unassigned")
        : L("Output_ButtonsNumber", "Button") + " " + button;

    private string L(string key, string fallback) => _localizationManager.GetString(key, fallback);

    private void NotifyAutoButtonVisibility()
    {
        OnPropertyChanged(nameof(EffectiveHShifterAutoButtons));
        OnPropertyChanged(nameof(IsAutoOutputButtonsVisible));
        OnPropertyChanged(nameof(IsCustomOutputButtonsVisible));
        OnPropertyChanged(nameof(IsRangeAutoButtonBadgeVisible));
        OnPropertyChanged(nameof(IsSplitterAutoButtonBadgeVisible));
        OnPropertyChanged(nameof(IsSimpleKeyBindingListVisible));
    }

    private void NotifyModeDependentProperties()
    {
        OnPropertyChanged(nameof(EffectiveShifterMode));
        OnPropertyChanged(nameof(SelectedShifterModeIndex));
        OnPropertyChanged(nameof(IsHShifterMode));
        OnPropertyChanged(nameof(IsDirectKeyBindingVisible));
        OnPropertyChanged(nameof(IsSequentialKeysSummaryVisible));
        OnPropertyChanged(nameof(IsSequentialTimingVisible));
        OnPropertyChanged(nameof(IsSequentialPulseVisible));
        OnPropertyChanged(nameof(IsSequentialToHHintVisible));
        OnPropertyChanged(nameof(IsLatchOptionsVisible));
        OnPropertyChanged(nameof(IsPulseOptionsVisible));
        OnPropertyChanged(nameof(IsTruckModifiersCardVisible));
        OnPropertyChanged(nameof(IsXboxOutputWarningVisible));
        OnPropertyChanged(nameof(ModeDescription));
        OnPropertyChanged(nameof(SequentialKeysSummary));
        NotifyAutoButtonVisibility();
    }

    protected override void RefreshSettings()
    {
        NotifyModeDependentProperties();
        OnPropertyChanged(nameof(EffectiveHShifterActivation));
        OnPropertyChanged(nameof(SelectedActivationModeIndex));
        OnPropertyChanged(nameof(EffectiveHShifterToggleNeutralOnRepress));
        OnPropertyChanged(nameof(EffectiveHShifterPulseMs));
        OnPropertyChanged(nameof(EffectiveHShifterNeutralGapMs));
        OnPropertyChanged(nameof(EffectiveHShifterAutoRangeSplitter));
        OnPropertyChanged(nameof(EffectiveHShifterNeutralKey));
        OnPropertyChanged(nameof(EffectiveShiftPulseMinMs));
        OnPropertyChanged(nameof(EffectiveShiftDebounceMs));
        OnPropertyChanged(nameof(EffectiveHShifterRangeEnabled));
        OnPropertyChanged(nameof(EffectiveHShifterRangeKey));
        OnPropertyChanged(nameof(EffectiveHShifterRangeButton));
        OnPropertyChanged(nameof(RangeAutoButtonBadge));
        OnPropertyChanged(nameof(SelectedRangeModeIndex));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterEnabled));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterKey));
        OnPropertyChanged(nameof(EffectiveHShifterSplitterButton));
        OnPropertyChanged(nameof(SplitterAutoButtonBadge));
        OnPropertyChanged(nameof(SelectedSplitterModeIndex));
        OnPropertyChanged(nameof(HasAnyTruckModifierEnabled));
        OnPropertyChanged(nameof(IsTruckModifiersCardVisible));
        OnPropertyChanged(nameof(ButtonLimit));
        RebuildSlotRows();
    }

    private bool HasAutoButtonConflictWithVirtualButtons()
    {
        if (!IsHShifterMode || !EffectiveHShifterAutoButtons || ResolvedProfile == null) return false;
        var vbButtons = new HashSet<int>(ResolvedProfile.VirtualButtons.Where(b => b != null).Select(b => b.Button));
        if (vbButtons.Count == 0) return false;
        if (SlotRows.Any(r => r.Button > 0 && vbButtons.Contains(r.Button))) return true;
        if (EffectiveHShifterRangeEnabled && EffectiveHShifterRangeButton > 0 && vbButtons.Contains(EffectiveHShifterRangeButton)) return true;
        if (EffectiveHShifterSplitterEnabled && EffectiveHShifterSplitterButton > 0 && vbButtons.Contains(EffectiveHShifterSplitterButton)) return true;
        return false;
    }

    protected override void OnCurrentProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName.StartsWith("Shifter", StringComparison.Ordinal) ||
            e.PropertyName.StartsWith("HShifter", StringComparison.Ordinal) ||
            e.PropertyName.StartsWith("Shift", StringComparison.Ordinal) ||
            e.PropertyName.StartsWith("KeyShift", StringComparison.Ordinal) ||
            e.PropertyName is nameof(Profile.VirtualButtons) or nameof(Profile.OutputMode) or nameof(Profile.VJoyDeviceId))
        {
            RefreshSettings();
            if (e.PropertyName == nameof(Profile.VirtualButtons) && HasAutoButtonConflictWithVirtualButtons())
            {
                AssignFreeButtonsInternal(preserveExistingValid: true);
            }
        }
    }

    protected override void OnResolvedProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName.StartsWith("Shifter", StringComparison.Ordinal) ||
            e.PropertyName.StartsWith("HShifter", StringComparison.Ordinal) ||
            e.PropertyName.StartsWith("Shift", StringComparison.Ordinal) ||
            e.PropertyName is nameof(ResolvedProfile.VirtualButtons) or nameof(ResolvedProfile.OutputMode) or nameof(ResolvedProfile.VJoyDeviceId) ||
            e.PropertyName.StartsWith("Key", StringComparison.Ordinal))
        {
            RefreshSettings();
        }
    }

    private void OnLanguageChanged(string culture) => RefreshLocalizedLabels();
    private void OnLocalizationPropertyChanged(object? sender, PropertyChangedEventArgs e) => RefreshLocalizedLabels();

    private void RefreshLocalizedLabels()
    {
        OnPropertyChanged(nameof(ShifterModeChoices));
        OnPropertyChanged(nameof(ActivationModeChoices));
        OnPropertyChanged(nameof(ModifierModeChoices));
        OnPropertyChanged(nameof(LayoutPresetChoices));
        OnPropertyChanged(nameof(PressAnyKeyText));
        OnPropertyChanged(nameof(NoneText));
        OnPropertyChanged(nameof(ModeDescription));
        OnPropertyChanged(nameof(SequentialKeysSummary));
        foreach (var row in SlotRows) row.RefreshLabels();
        ValidateSlots();
    }

    public override void Dispose()
    {
        if (!IsDisposed)
        {
            _localizationManager.LanguageChanged -= OnLanguageChanged;
            _localizationManager.PropertyChanged -= OnLocalizationPropertyChanged;
        }
        base.Dispose();
    }
}
