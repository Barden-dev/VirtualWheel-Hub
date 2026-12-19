using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SimRacingHub.Core;

namespace SimRacingHub.Models
{
    public partial class ResolvedProfile : ObservableObject
    {
        [ObservableProperty] private string _name = string.Empty;
        [ObservableProperty] private double _mouseSensitivity;
        [ObservableProperty] private int _steeringOffset;
        [ObservableProperty] private double _steeringGamma = 1.0;
        [ObservableProperty] private int _pollingRate;
        [ObservableProperty] private bool _enableTrailBraking = true;
        [ObservableProperty] private double _tbIntensity;
        [ObservableProperty] private double _tbMinLimit;
        [ObservableProperty] private double _tbDecay;
        [ObservableProperty] private double _gasThreshold;
        [ObservableProperty] private double _gasAttackTurbo;
        [ObservableProperty] private double _gasAttackFast;
        [ObservableProperty] private double _gasAttackSlow;
        [ObservableProperty] private double _gasDecay;
        [ObservableProperty] private double _gasInstantCut;
        [ObservableProperty] private double _gasGamma = 1.0;
        [ObservableProperty] private double _brakeThreshold;
        [ObservableProperty] private double _brakeAttackFast;
        [ObservableProperty] private double _brakeAttackSlow;
        [ObservableProperty] private double _brakeDecay;
        [ObservableProperty] private double _brakeGamma = 1.0;
        [ObservableProperty] private double _clutchThreshold = 0.90;
        [ObservableProperty] private double _clutchAttackFast = 1480000.0;
        [ObservableProperty] private double _clutchAttackSlow = 148000.0;
        [ObservableProperty] private double _clutchDecay = 1295000.0;
        [ObservableProperty] private double _clutchGamma = 1.0;
        [ObservableProperty] private bool _useSteeringLockClamp;
        [ObservableProperty] private int _carSteeringLock = 540;
        [ObservableProperty] private int _globalSteeringRange = 900;
        [ObservableProperty] private int _cursorUnlockedMode;
        [ObservableProperty] private bool _pauseControlsOnFocusLoss = true;
        [ObservableProperty] private bool _releaseCursorOnFocusLoss = true;
        [ObservableProperty] private OutputDeviceMode _outputMode = OutputDeviceMode.VJoy;
        [ObservableProperty] private int _vJoyDeviceId = 1;
        [ObservableProperty] private bool _vJoyWheelCompatibility;
        [ObservableProperty] private bool _useHubVJoyDevice;
        [ObservableProperty] private VirtualOutputAxis _outSteerAxis = VirtualOutputAxis.X;
        [ObservableProperty] private VirtualOutputAxis _outGasAxis = VirtualOutputAxis.Y;
        [ObservableProperty] private VirtualOutputAxis _outBrakeAxis = VirtualOutputAxis.Z;
        [ObservableProperty] private VirtualOutputAxis _outClutchAxis = VirtualOutputAxis.Rz;
        [ObservableProperty] private int _outSteerMin;
        [ObservableProperty] private int _outSteerMax;
        [ObservableProperty] private int _outGasMin;
        [ObservableProperty] private int _outGasMax;
        [ObservableProperty] private int _outBrakeMin;
        [ObservableProperty] private int _outBrakeMax;
        [ObservableProperty] private int _outClutchMin;
        [ObservableProperty] private int _outClutchMax = 32768;
        [ObservableProperty] private bool _invertSteering;
        [ObservableProperty] private bool _invertGas;
        [ObservableProperty] private bool _invertBrake;
        [ObservableProperty] private bool _invertClutch;
        [ObservableProperty] private bool _useKeyboardOnlyMode;
        [ObservableProperty] private double _keySteerRampUpMs = 200.0;
        [ObservableProperty] private double _keySteerRampDownMs = 150.0;
        [ObservableProperty] private bool _keySteerSnapToFullLock;
        [ObservableProperty] private int _keySteerLeft1;
        [ObservableProperty] private int _keySteerLeft2;
        [ObservableProperty] private int _keySteerRight1;
        [ObservableProperty] private int _keySteerRight2;
        [ObservableProperty] private int _keyGas1;
        [ObservableProperty] private int _keyGas2;
        [ObservableProperty] private int _keyBrake1;
        [ObservableProperty] private int _keyBrake2;
        [ObservableProperty] private int _keyClutch1;
        [ObservableProperty] private int _keyClutch2;
        [ObservableProperty] private int _keyShiftUp1;
        [ObservableProperty] private int _keyShiftUp2;
        [ObservableProperty] private int _keyShiftDown1;
        [ObservableProperty] private int _keyShiftDown2;
        [ObservableProperty] private int _keyCenterSteering1;
        [ObservableProperty] private int _keyCenterSteering2;
        [ObservableProperty] private int _keyToggleHub1;
        [ObservableProperty] private int _keyToggleHub2;
        [ObservableProperty] private int _keyToggleLock1;
        [ObservableProperty] private int _keyToggleLock2;
        [ObservableProperty] private int _keyUnlockCursor1;
        [ObservableProperty] private int _keyUnlockCursor2;

        private static readonly HashSet<string> BindingPropertyNames = new(StringComparer.Ordinal)
        {
            nameof(VirtualButtons), nameof(ShifterMode), nameof(HShifterNeutralKey), nameof(HShifterSlots),
            nameof(HShifterRangeEnabled), nameof(HShifterRangeKey), nameof(HShifterSplitterEnabled), nameof(HShifterSplitterKey),
            nameof(KeySteerLeft1), nameof(KeySteerLeft2), nameof(KeySteerRight1), nameof(KeySteerRight2),
            nameof(KeyGas1), nameof(KeyGas2), nameof(KeyBrake1), nameof(KeyBrake2), nameof(KeyClutch1), nameof(KeyClutch2),
            nameof(KeyShiftUp1), nameof(KeyShiftUp2), nameof(KeyShiftDown1), nameof(KeyShiftDown2),
            nameof(KeyCenterSteering1), nameof(KeyCenterSteering2), nameof(KeyToggleHub1), nameof(KeyToggleHub2),
            nameof(KeyToggleLock1), nameof(KeyToggleLock2), nameof(KeyUnlockCursor1), nameof(KeyUnlockCursor2)
        };

        public ResolvedProfile()
        {
            PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != null && BindingPropertyNames.Contains(args.PropertyName))
                {
                    OnPropertyChanged(nameof(HasKeyBindingConflicts));
                    OnPropertyChanged(nameof(KeyBindingConflictsText));
                }
            };
        }

        public bool HasKeyBindingConflicts => GetKeyBindingConflicts().Count > 0;

        public string KeyBindingConflictsText => string.Join(
            Environment.NewLine,
            GetKeyBindingConflicts().Select(conflict => $"{KeyNameFormatter.Format(conflict.KeyCode)}: {conflict.Actions}"));

        public bool TryGetKeyBindingConflict(int keyCode, string actionName, out string conflictingActions)
        {
            conflictingActions = string.Join(", ", GetKeyBindings()
                .Where(binding => binding.KeyCode == keyCode && binding.Name != actionName)
                .Select(binding => binding.Name)
                .Distinct());

            return keyCode != 0 && conflictingActions.Length > 0;
        }

        private List<(int KeyCode, string Actions)> GetKeyBindingConflicts()
        {
            return GetKeyBindings()
                .Where(binding => binding.KeyCode != 0)
                .GroupBy(binding => binding.KeyCode)
                .Select(group => new
                {
                    group.Key,
                    Actions = group.Select(binding => binding.Name).Distinct().ToList()
                })
                .Where(conflict => conflict.Actions.Count > 1)
                .Select(conflict => (conflict.Key, string.Join(", ", conflict.Actions)))
                .ToList();
        }

        private IEnumerable<(string Name, int KeyCode)> GetKeyBindings()
        {
            return new[]
            {
                (Name: "Steer Left", KeyCode: KeySteerLeft1),
                (Name: "Steer Left", KeyCode: KeySteerLeft2),
                (Name: "Steer Right", KeyCode: KeySteerRight1),
                (Name: "Steer Right", KeyCode: KeySteerRight2),
                (Name: "Throttle", KeyCode: KeyGas1),
                (Name: "Throttle", KeyCode: KeyGas2),
                (Name: "Brake", KeyCode: KeyBrake1),
                (Name: "Brake", KeyCode: KeyBrake2),
                (Name: "Clutch", KeyCode: KeyClutch1),
                (Name: "Clutch", KeyCode: KeyClutch2),
                (Name: "Shift Up", KeyCode: KeyShiftUp1),
                (Name: "Shift Up", KeyCode: KeyShiftUp2),
                (Name: "Shift Down", KeyCode: KeyShiftDown1),
                (Name: "Shift Down", KeyCode: KeyShiftDown2),
                (Name: "Center Steer", KeyCode: KeyCenterSteering1),
                (Name: "Center Steer", KeyCode: KeyCenterSteering2),
                (Name: "Toggle Hub", KeyCode: KeyToggleHub1),
                (Name: "Toggle Hub", KeyCode: KeyToggleHub2),
                (Name: "Toggle Lock", KeyCode: KeyToggleLock1),
                (Name: "Toggle Lock", KeyCode: KeyToggleLock2),
                (Name: "Unlock Cursor (Hold)", KeyCode: KeyUnlockCursor1),
                (Name: "Unlock Cursor (Hold)", KeyCode: KeyUnlockCursor2)
            }.Concat(VirtualButtons.Where(binding => binding != null).Select(binding => (Name: "Virtual: " + binding.Name, KeyCode: binding.Key)))
             .Concat(GetActiveShifterKeyBindings());
        }

        private IEnumerable<(string Name, int KeyCode)> GetActiveShifterKeyBindings()
        {
            if (ShifterMode == ShifterMode.Sequential) yield break;
            if (HShifterNeutralKey != 0) yield return ("Shifter: Neutral", HShifterNeutralKey);
            if (HShifterRangeEnabled && HShifterRangeKey != 0) yield return ("Shifter: Range", HShifterRangeKey);
            if (HShifterSplitterEnabled && HShifterSplitterKey != 0) yield return ("Shifter: Splitter", HShifterSplitterKey);
            if (ShifterMode is not (ShifterMode.HShifter or ShifterMode.Hybrid)) yield break;
            foreach (var slot in HShifterSlots)
            {
                if (slot == null || slot.Gear == 0 || slot.Key == 0) continue;
                yield return ("Shifter: Gear " + ShifterDefaults.SlotCode(slot), slot.Key);
            }
        }

        public OutputAxisMap GetOutputAxisMap() =>
            new OutputAxisMap(OutSteerAxis, OutGasAxis, OutBrakeAxis, OutClutchAxis).Normalized();

        public void UpdateFrom(Profile p)
        {
            if (p.MouseSensitivity.HasValue) MouseSensitivity = p.MouseSensitivity.Value;
            if (p.SteeringOffset.HasValue) SteeringOffset = p.SteeringOffset.Value;
            if (p.SteeringGamma.HasValue) SteeringGamma = p.SteeringGamma.Value;
            if (p.PollingRate.HasValue) PollingRate = p.PollingRate.Value;
            if (p.EnableTrailBraking.HasValue) EnableTrailBraking = p.EnableTrailBraking.Value;
            if (p.TbIntensity.HasValue) TbIntensity = p.TbIntensity.Value;
            if (p.TbMinLimit.HasValue) TbMinLimit = p.TbMinLimit.Value;
            if (p.TbDecay.HasValue) TbDecay = p.TbDecay.Value;
            if (p.GasThreshold.HasValue) GasThreshold = p.GasThreshold.Value;
            if (p.GasAttackTurbo.HasValue) GasAttackTurbo = p.GasAttackTurbo.Value;
            if (p.GasAttackFast.HasValue) GasAttackFast = p.GasAttackFast.Value;
            if (p.GasAttackSlow.HasValue) GasAttackSlow = p.GasAttackSlow.Value;
            if (p.GasDecay.HasValue) GasDecay = p.GasDecay.Value;
            if (p.GasInstantCut.HasValue) GasInstantCut = p.GasInstantCut.Value;
            if (p.GasGamma.HasValue) GasGamma = p.GasGamma.Value;
            if (p.BrakeThreshold.HasValue) BrakeThreshold = p.BrakeThreshold.Value;
            if (p.BrakeAttackFast.HasValue) BrakeAttackFast = p.BrakeAttackFast.Value;
            if (p.BrakeAttackSlow.HasValue) BrakeAttackSlow = p.BrakeAttackSlow.Value;
            if (p.BrakeDecay.HasValue) BrakeDecay = p.BrakeDecay.Value;
            if (p.BrakeGamma.HasValue) BrakeGamma = p.BrakeGamma.Value;
            if (p.ClutchThreshold.HasValue) ClutchThreshold = p.ClutchThreshold.Value;
            if (p.ClutchAttackFast.HasValue) ClutchAttackFast = p.ClutchAttackFast.Value;
            if (p.ClutchAttackSlow.HasValue) ClutchAttackSlow = p.ClutchAttackSlow.Value;
            if (p.ClutchDecay.HasValue) ClutchDecay = p.ClutchDecay.Value;
            if (p.ClutchGamma.HasValue) ClutchGamma = p.ClutchGamma.Value;
            if (p.UseSteeringLockClamp.HasValue) UseSteeringLockClamp = p.UseSteeringLockClamp.Value;
            if (p.CarSteeringLock.HasValue) CarSteeringLock = p.CarSteeringLock.Value;
            if (p.GlobalSteeringRange.HasValue) GlobalSteeringRange = p.GlobalSteeringRange.Value;
            if (p.CursorUnlockedMode.HasValue) CursorUnlockedMode = Math.Clamp(p.CursorUnlockedMode.Value, 0, 2);
            if (p.PauseControlsOnFocusLoss.HasValue) PauseControlsOnFocusLoss = p.PauseControlsOnFocusLoss.Value;
            if (p.ReleaseCursorOnFocusLoss.HasValue) ReleaseCursorOnFocusLoss = p.ReleaseCursorOnFocusLoss.Value;
            if (p.OutputMode.HasValue) OutputMode = p.OutputMode.Value;
            if (p.VJoyDeviceId.HasValue) VJoyDeviceId = Math.Clamp(p.VJoyDeviceId.Value, 1, 16);
            if (p.VJoyWheelCompatibility.HasValue) VJoyWheelCompatibility = p.VJoyWheelCompatibility.Value;
            if (p.UseHubVJoyDevice.HasValue) UseHubVJoyDevice = p.UseHubVJoyDevice.Value;
            if (p.VirtualButtons != null) VirtualButtons = p.VirtualButtons.ToArray();
            if (p.ShifterMode.HasValue && Enum.IsDefined(p.ShifterMode.Value)) ShifterMode = p.ShifterMode.Value;
            if (p.ShifterGearCount.HasValue) ShifterGearCount = Math.Clamp(p.ShifterGearCount.Value, ShifterDefaults.MinGearCount, ShifterDefaults.MaxGearCount);
            if (p.HShifterActivation.HasValue && Enum.IsDefined(p.HShifterActivation.Value)) HShifterActivation = p.HShifterActivation.Value;
            if (p.HShifterToggleNeutralOnRepress.HasValue) HShifterToggleNeutralOnRepress = p.HShifterToggleNeutralOnRepress.Value;
            if (p.HShifterPulseMs.HasValue) HShifterPulseMs = Math.Clamp(p.HShifterPulseMs.Value, ShifterDefaults.MinPulseMs, ShifterDefaults.MaxPulseMs);
            if (p.HShifterNeutralKey.HasValue) HShifterNeutralKey = Math.Clamp(p.HShifterNeutralKey.Value, 0, 255);
            if (p.ShiftPulseMinMs.HasValue) ShiftPulseMinMs = Math.Clamp(p.ShiftPulseMinMs.Value, 0, ShifterDefaults.MaxTimingMs);
            if (p.ShiftDebounceMs.HasValue) ShiftDebounceMs = Math.Clamp(p.ShiftDebounceMs.Value, 0, ShifterDefaults.MaxTimingMs);
            if (p.HShifterSlots != null) HShifterSlots = p.HShifterSlots.ToArray();
            if (p.HShifterRangeEnabled.HasValue) HShifterRangeEnabled = p.HShifterRangeEnabled.Value;
            if (p.HShifterRangeKey.HasValue) HShifterRangeKey = Math.Clamp(p.HShifterRangeKey.Value, 0, 255);
            if (p.HShifterRangeButton.HasValue) HShifterRangeButton = Math.Clamp(p.HShifterRangeButton.Value, 0, 128);
            if (p.HShifterRangeMode.HasValue && Enum.IsDefined(p.HShifterRangeMode.Value)) HShifterRangeMode = p.HShifterRangeMode.Value;
            if (p.HShifterSplitterEnabled.HasValue) HShifterSplitterEnabled = p.HShifterSplitterEnabled.Value;
            if (p.HShifterSplitterKey.HasValue) HShifterSplitterKey = Math.Clamp(p.HShifterSplitterKey.Value, 0, 255);
            if (p.HShifterSplitterButton.HasValue) HShifterSplitterButton = Math.Clamp(p.HShifterSplitterButton.Value, 0, 128);
            if (p.HShifterSplitterMode.HasValue && Enum.IsDefined(p.HShifterSplitterMode.Value)) HShifterSplitterMode = p.HShifterSplitterMode.Value;
            if (p.HShifterNeutralGapMs.HasValue) HShifterNeutralGapMs = Math.Clamp(p.HShifterNeutralGapMs.Value, 0, ShifterDefaults.MaxNeutralGapMs);
            if (p.HShifterAutoRangeSplitter.HasValue) HShifterAutoRangeSplitter = p.HShifterAutoRangeSplitter.Value;
            if (p.HShifterAutoButtons.HasValue) HShifterAutoButtons = p.HShifterAutoButtons.Value;
            if (p.OutSteerAxis.HasValue && Enum.IsDefined(p.OutSteerAxis.Value)) OutSteerAxis = p.OutSteerAxis.Value;
            if (p.OutGasAxis.HasValue && Enum.IsDefined(p.OutGasAxis.Value)) OutGasAxis = p.OutGasAxis.Value;
            if (p.OutBrakeAxis.HasValue && Enum.IsDefined(p.OutBrakeAxis.Value)) OutBrakeAxis = p.OutBrakeAxis.Value;
            if (p.OutClutchAxis.HasValue && Enum.IsDefined(p.OutClutchAxis.Value)) OutClutchAxis = p.OutClutchAxis.Value;
            if (p.OutSteerMin.HasValue) OutSteerMin = p.OutSteerMin.Value;
            if (p.OutSteerMax.HasValue) OutSteerMax = p.OutSteerMax.Value;
            if (p.OutGasMin.HasValue) OutGasMin = p.OutGasMin.Value;
            if (p.OutGasMax.HasValue) OutGasMax = p.OutGasMax.Value;
            if (p.OutBrakeMin.HasValue) OutBrakeMin = p.OutBrakeMin.Value;
            if (p.OutBrakeMax.HasValue) OutBrakeMax = p.OutBrakeMax.Value;
            if (p.OutClutchMin.HasValue) OutClutchMin = p.OutClutchMin.Value;
            if (p.OutClutchMax.HasValue) OutClutchMax = p.OutClutchMax.Value;
            if (p.InvertSteering.HasValue) InvertSteering = p.InvertSteering.Value;
            if (p.InvertGas.HasValue) InvertGas = p.InvertGas.Value;
            if (p.InvertBrake.HasValue) InvertBrake = p.InvertBrake.Value;
            if (p.InvertClutch.HasValue) InvertClutch = p.InvertClutch.Value;
            if (p.UseKeyboardOnlyMode.HasValue) UseKeyboardOnlyMode = p.UseKeyboardOnlyMode.Value;
            if (p.KeySteerRampUpMs.HasValue) KeySteerRampUpMs = p.KeySteerRampUpMs.Value;
            if (p.KeySteerRampDownMs.HasValue) KeySteerRampDownMs = p.KeySteerRampDownMs.Value;
            if (p.KeySteerSnapToFullLock.HasValue) KeySteerSnapToFullLock = p.KeySteerSnapToFullLock.Value;
            if (p.KeySteerLeft1.HasValue) KeySteerLeft1 = p.KeySteerLeft1.Value;
            if (p.KeySteerLeft2.HasValue) KeySteerLeft2 = p.KeySteerLeft2.Value;
            if (p.KeySteerRight1.HasValue) KeySteerRight1 = p.KeySteerRight1.Value;
            if (p.KeySteerRight2.HasValue) KeySteerRight2 = p.KeySteerRight2.Value;
            if (p.KeyGas1.HasValue) KeyGas1 = p.KeyGas1.Value;
            if (p.KeyGas2.HasValue) KeyGas2 = p.KeyGas2.Value;
            if (p.KeyBrake1.HasValue) KeyBrake1 = p.KeyBrake1.Value;
            if (p.KeyBrake2.HasValue) KeyBrake2 = p.KeyBrake2.Value;
            if (p.KeyClutch1.HasValue) KeyClutch1 = p.KeyClutch1.Value;
            if (p.KeyClutch2.HasValue) KeyClutch2 = p.KeyClutch2.Value;
            if (p.KeyShiftUp1.HasValue) KeyShiftUp1 = p.KeyShiftUp1.Value;
            if (p.KeyShiftUp2.HasValue) KeyShiftUp2 = p.KeyShiftUp2.Value;
            if (p.KeyShiftDown1.HasValue) KeyShiftDown1 = p.KeyShiftDown1.Value;
            if (p.KeyShiftDown2.HasValue) KeyShiftDown2 = p.KeyShiftDown2.Value;
            if (p.KeyCenterSteering1.HasValue) KeyCenterSteering1 = p.KeyCenterSteering1.Value;
            if (p.KeyCenterSteering2.HasValue) KeyCenterSteering2 = p.KeyCenterSteering2.Value;
            if (p.KeyToggleHub1.HasValue) KeyToggleHub1 = p.KeyToggleHub1.Value;
            if (p.KeyToggleHub2.HasValue) KeyToggleHub2 = p.KeyToggleHub2.Value;
            if (p.KeyToggleLock1.HasValue) KeyToggleLock1 = p.KeyToggleLock1.Value;
            if (p.KeyToggleLock2.HasValue) KeyToggleLock2 = p.KeyToggleLock2.Value;
            if (p.KeyUnlockCursor1.HasValue) KeyUnlockCursor1 = p.KeyUnlockCursor1.Value;
            if (p.KeyUnlockCursor2.HasValue) KeyUnlockCursor2 = p.KeyUnlockCursor2.Value;
            UpdateExtraFrom(p);
        }

        partial void UpdateExtraFrom(Profile p);

        public void UpdateFrom(ResolvedProfile p)
        {
            MouseSensitivity = p.MouseSensitivity;
            SteeringOffset = p.SteeringOffset;
            SteeringGamma = p.SteeringGamma;
            PollingRate = p.PollingRate;
            EnableTrailBraking = p.EnableTrailBraking;
            TbIntensity = p.TbIntensity;
            TbMinLimit = p.TbMinLimit;
            TbDecay = p.TbDecay;
            GasThreshold = p.GasThreshold;
            GasAttackTurbo = p.GasAttackTurbo;
            GasAttackFast = p.GasAttackFast;
            GasAttackSlow = p.GasAttackSlow;
            GasDecay = p.GasDecay;
            GasInstantCut = p.GasInstantCut;
            GasGamma = p.GasGamma;
            BrakeThreshold = p.BrakeThreshold;
            BrakeAttackFast = p.BrakeAttackFast;
            BrakeAttackSlow = p.BrakeAttackSlow;
            BrakeDecay = p.BrakeDecay;
            BrakeGamma = p.BrakeGamma;
            ClutchThreshold = p.ClutchThreshold;
            ClutchAttackFast = p.ClutchAttackFast;
            ClutchAttackSlow = p.ClutchAttackSlow;
            ClutchDecay = p.ClutchDecay;
            ClutchGamma = p.ClutchGamma;
            UseSteeringLockClamp = p.UseSteeringLockClamp;
            CarSteeringLock = p.CarSteeringLock;
            GlobalSteeringRange = p.GlobalSteeringRange;
            CursorUnlockedMode = Math.Clamp(p.CursorUnlockedMode, 0, 2);
            PauseControlsOnFocusLoss = p.PauseControlsOnFocusLoss;
            ReleaseCursorOnFocusLoss = p.ReleaseCursorOnFocusLoss;
            OutputMode = p.OutputMode;
            VJoyDeviceId = Math.Clamp(p.VJoyDeviceId, 1, 16);
            VJoyWheelCompatibility = p.VJoyWheelCompatibility;
            UseHubVJoyDevice = p.UseHubVJoyDevice;
            VirtualButtons = p.VirtualButtons.ToArray();
            ShifterMode = p.ShifterMode;
            ShifterGearCount = Math.Clamp(p.ShifterGearCount, ShifterDefaults.MinGearCount, ShifterDefaults.MaxGearCount);
            HShifterActivation = p.HShifterActivation;
            HShifterToggleNeutralOnRepress = p.HShifterToggleNeutralOnRepress;
            HShifterPulseMs = Math.Clamp(p.HShifterPulseMs, ShifterDefaults.MinPulseMs, ShifterDefaults.MaxPulseMs);
            HShifterNeutralKey = Math.Clamp(p.HShifterNeutralKey, 0, 255);
            ShiftPulseMinMs = Math.Clamp(p.ShiftPulseMinMs, 0, ShifterDefaults.MaxTimingMs);
            ShiftDebounceMs = Math.Clamp(p.ShiftDebounceMs, 0, ShifterDefaults.MaxTimingMs);
            HShifterSlots = p.HShifterSlots.ToArray();
            HShifterRangeEnabled = p.HShifterRangeEnabled;
            HShifterRangeKey = Math.Clamp(p.HShifterRangeKey, 0, 255);
            HShifterRangeButton = Math.Clamp(p.HShifterRangeButton, 0, 128);
            HShifterRangeMode = p.HShifterRangeMode;
            HShifterSplitterEnabled = p.HShifterSplitterEnabled;
            HShifterSplitterKey = Math.Clamp(p.HShifterSplitterKey, 0, 255);
            HShifterSplitterButton = Math.Clamp(p.HShifterSplitterButton, 0, 128);
            HShifterSplitterMode = p.HShifterSplitterMode;
            HShifterNeutralGapMs = Math.Clamp(p.HShifterNeutralGapMs, 0, ShifterDefaults.MaxNeutralGapMs);
            HShifterAutoRangeSplitter = p.HShifterAutoRangeSplitter;
            HShifterAutoButtons = p.HShifterAutoButtons;
            OutSteerAxis = Enum.IsDefined(p.OutSteerAxis) ? p.OutSteerAxis : VirtualOutputAxis.X;
            OutGasAxis = Enum.IsDefined(p.OutGasAxis) ? p.OutGasAxis : VirtualOutputAxis.Y;
            OutBrakeAxis = Enum.IsDefined(p.OutBrakeAxis) ? p.OutBrakeAxis : VirtualOutputAxis.Z;
            OutClutchAxis = Enum.IsDefined(p.OutClutchAxis) ? p.OutClutchAxis : VirtualOutputAxis.Rz;
            OutSteerMin = p.OutSteerMin;
            OutSteerMax = p.OutSteerMax;
            OutGasMin = p.OutGasMin;
            OutGasMax = p.OutGasMax;
            OutBrakeMin = p.OutBrakeMin;
            OutBrakeMax = p.OutBrakeMax;
            OutClutchMin = p.OutClutchMin;
            OutClutchMax = p.OutClutchMax;
            InvertSteering = p.InvertSteering;
            InvertGas = p.InvertGas;
            InvertBrake = p.InvertBrake;
            InvertClutch = p.InvertClutch;
            UseKeyboardOnlyMode = p.UseKeyboardOnlyMode;
            KeySteerRampUpMs = p.KeySteerRampUpMs;
            KeySteerRampDownMs = p.KeySteerRampDownMs;
            KeySteerSnapToFullLock = p.KeySteerSnapToFullLock;
            KeySteerLeft1 = p.KeySteerLeft1;
            KeySteerLeft2 = p.KeySteerLeft2;
            KeySteerRight1 = p.KeySteerRight1;
            KeySteerRight2 = p.KeySteerRight2;
            KeyGas1 = p.KeyGas1;
            KeyGas2 = p.KeyGas2;
            KeyBrake1 = p.KeyBrake1;
            KeyBrake2 = p.KeyBrake2;
            KeyClutch1 = p.KeyClutch1;
            KeyClutch2 = p.KeyClutch2;
            KeyShiftUp1 = p.KeyShiftUp1;
            KeyShiftUp2 = p.KeyShiftUp2;
            KeyShiftDown1 = p.KeyShiftDown1;
            KeyShiftDown2 = p.KeyShiftDown2;
            KeyCenterSteering1 = p.KeyCenterSteering1;
            KeyCenterSteering2 = p.KeyCenterSteering2;
            KeyToggleHub1 = p.KeyToggleHub1;
            KeyToggleHub2 = p.KeyToggleHub2;
            KeyToggleLock1 = p.KeyToggleLock1;
            KeyToggleLock2 = p.KeyToggleLock2;
            KeyUnlockCursor1 = p.KeyUnlockCursor1;
            KeyUnlockCursor2 = p.KeyUnlockCursor2;
            UpdateExtraFrom(p);
        }

        partial void UpdateExtraFrom(ResolvedProfile p);

        public Profile ToProfile(string? name = null)
        {
            var profile = new Profile
            {
                Name = name ?? Name,
                SchemaVersion = Profile.CurrentSchemaVersion,
                MouseSensitivity = MouseSensitivity,
                SteeringOffset = SteeringOffset,
                SteeringGamma = SteeringGamma,
                PollingRate = PollingRate,
                EnableTrailBraking = EnableTrailBraking,
                TbIntensity = TbIntensity,
                TbMinLimit = TbMinLimit,
                TbDecay = TbDecay,
                GasThreshold = GasThreshold,
                GasAttackTurbo = GasAttackTurbo,
                GasAttackFast = GasAttackFast,
                GasAttackSlow = GasAttackSlow,
                GasDecay = GasDecay,
                GasInstantCut = GasInstantCut,
                GasGamma = GasGamma,
                BrakeThreshold = BrakeThreshold,
                BrakeAttackFast = BrakeAttackFast,
                BrakeAttackSlow = BrakeAttackSlow,
                BrakeDecay = BrakeDecay,
                BrakeGamma = BrakeGamma,
                ClutchThreshold = ClutchThreshold,
                ClutchAttackFast = ClutchAttackFast,
                ClutchAttackSlow = ClutchAttackSlow,
                ClutchDecay = ClutchDecay,
                ClutchGamma = ClutchGamma,
                UseSteeringLockClamp = UseSteeringLockClamp,
                CarSteeringLock = CarSteeringLock,
                GlobalSteeringRange = GlobalSteeringRange,
                CursorUnlockedMode = CursorUnlockedMode,
                PauseControlsOnFocusLoss = PauseControlsOnFocusLoss,
                ReleaseCursorOnFocusLoss = ReleaseCursorOnFocusLoss,
                OutputMode = OutputMode,
                VJoyDeviceId = VJoyDeviceId,
                VJoyWheelCompatibility = VJoyWheelCompatibility,
                UseHubVJoyDevice = UseHubVJoyDevice,
                VirtualButtons = VirtualButtons.ToArray(),
                ShifterMode = ShifterMode,
                ShifterGearCount = ShifterGearCount,
                HShifterActivation = HShifterActivation,
                HShifterToggleNeutralOnRepress = HShifterToggleNeutralOnRepress,
                HShifterPulseMs = HShifterPulseMs,
                HShifterNeutralKey = HShifterNeutralKey,
                ShiftPulseMinMs = ShiftPulseMinMs,
                ShiftDebounceMs = ShiftDebounceMs,
                HShifterSlots = HShifterSlots.ToArray(),
                HShifterRangeEnabled = HShifterRangeEnabled,
                HShifterRangeKey = HShifterRangeKey,
                HShifterRangeButton = HShifterRangeButton,
                HShifterRangeMode = HShifterRangeMode,
                HShifterSplitterEnabled = HShifterSplitterEnabled,
                HShifterSplitterKey = HShifterSplitterKey,
                HShifterSplitterButton = HShifterSplitterButton,
                HShifterSplitterMode = HShifterSplitterMode,
                HShifterNeutralGapMs = HShifterNeutralGapMs,
                HShifterAutoRangeSplitter = HShifterAutoRangeSplitter,
                HShifterAutoButtons = HShifterAutoButtons,
                OutSteerAxis = OutSteerAxis,
                OutGasAxis = OutGasAxis,
                OutBrakeAxis = OutBrakeAxis,
                OutClutchAxis = OutClutchAxis,
                OutSteerMin = OutSteerMin,
                OutSteerMax = OutSteerMax,
                OutGasMin = OutGasMin,
                OutGasMax = OutGasMax,
                OutBrakeMin = OutBrakeMin,
                OutBrakeMax = OutBrakeMax,
                OutClutchMin = OutClutchMin,
                OutClutchMax = OutClutchMax,
                InvertSteering = InvertSteering,
                InvertGas = InvertGas,
                InvertBrake = InvertBrake,
                InvertClutch = InvertClutch,
                UseKeyboardOnlyMode = UseKeyboardOnlyMode,
                KeySteerRampUpMs = KeySteerRampUpMs,
                KeySteerRampDownMs = KeySteerRampDownMs,
                KeySteerSnapToFullLock = KeySteerSnapToFullLock,
                KeySteerLeft1 = KeySteerLeft1,
                KeySteerLeft2 = KeySteerLeft2,
                KeySteerRight1 = KeySteerRight1,
                KeySteerRight2 = KeySteerRight2,
                KeyGas1 = KeyGas1,
                KeyGas2 = KeyGas2,
                KeyBrake1 = KeyBrake1,
                KeyBrake2 = KeyBrake2,
                KeyClutch1 = KeyClutch1,
                KeyClutch2 = KeyClutch2,
                KeyShiftUp1 = KeyShiftUp1,
                KeyShiftUp2 = KeyShiftUp2,
                KeyShiftDown1 = KeyShiftDown1,
                KeyShiftDown2 = KeyShiftDown2,
                KeyCenterSteering1 = KeyCenterSteering1,
                KeyCenterSteering2 = KeyCenterSteering2,
                KeyToggleHub1 = KeyToggleHub1,
                KeyToggleHub2 = KeyToggleHub2,
                KeyToggleLock1 = KeyToggleLock1,
                KeyToggleLock2 = KeyToggleLock2,
                KeyUnlockCursor1 = KeyUnlockCursor1,
                KeyUnlockCursor2 = KeyUnlockCursor2
            };
            CopyExtraTo(profile);
            return profile;
        }

        partial void CopyExtraTo(Profile target);
    }
}
