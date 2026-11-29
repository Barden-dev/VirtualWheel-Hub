using System;
using System.Collections.Generic;
using System.Linq;
using SimRacingHub.Core;
using SimRacingHub.Models;

namespace SimRacingHub.Application.Runtime;

public readonly record struct ShifterOutput(
    bool ShiftDown,
    bool ShiftUp,
    OutputButtons GearButtons,
    int CurrentGear,
    string CurrentGearLabel = "N",
    bool RangeActive = false,
    bool SplitterActive = false,
    bool InNeutralGap = false);

/// <summary>
/// Stateful gearbox processor supporting:
/// - Sequential (with optional min pulse and debounce)
/// - Custom H-Shifter slots (cars &amp; trucks, up to 24 slots, Latch/Hold/Pulse, Neutral gap, Button=0 unassigned)
/// - Hybrid (H-Shifter + Sequential paddles)
/// - Sequential-to-H (Shift Up/Down step through custom Reverse -> Neutral -> Forward slots, with optional auto Range &amp; Splitter)
/// - Truck Range &amp; Splitter modifiers (Toggle or Hold on dedicated virtual buttons)
/// </summary>
public sealed class ShifterProcessor
{
    private readonly record struct AutoStep(int Gear, bool Range, bool Splitter);

    private readonly bool[] _slotWasDown = new bool[ShifterDefaults.MaxSlotCount];
    private readonly bool[] _slotArmed = new bool[ShifterDefaults.MaxSlotCount];
    private bool _wasShiftUp;
    private bool _wasShiftDown;
    private bool _shiftUpArmed;
    private bool _shiftDownArmed;
    private bool _shiftUpHeldAllowed;
    private bool _shiftDownHeldAllowed;
    private bool _wasNeutralDown;
    private bool _neutralArmed;
    private bool _wasRangeDown;
    private bool _rangeArmed;
    private bool _wasSplitterDown;
    private bool _splitterArmed;
    private double _upPulseRemaining;
    private double _downPulseRemaining;
    private double _upCooldownRemaining;
    private double _downCooldownRemaining;
    private double _gearPulseRemaining;
    private double _neutralGapRemaining;
    private int _currentGear;
    private string _currentGearLabel = "N";
    private bool _rangeActive;
    private bool _splitterActive;
    private ShifterMode _lastMode = ShifterMode.Sequential;

    public int CurrentGear => _currentGear;
    public string CurrentGearLabel => _currentGearLabel;
    public bool RangeActive => _rangeActive;
    public bool SplitterActive => _splitterActive;
    public bool InNeutralGap => _neutralGapRemaining > 0;

    public void Reset()
    {
        Array.Clear(_slotWasDown);
        Array.Clear(_slotArmed);
        _wasShiftUp = false;
        _wasShiftDown = false;
        _shiftUpArmed = false;
        _shiftDownArmed = false;
        _shiftUpHeldAllowed = false;
        _shiftDownHeldAllowed = false;
        _wasNeutralDown = false;
        _neutralArmed = false;
        _wasRangeDown = false;
        _rangeArmed = false;
        _wasSplitterDown = false;
        _splitterArmed = false;
        _upPulseRemaining = 0;
        _downPulseRemaining = 0;
        _upCooldownRemaining = 0;
        _downCooldownRemaining = 0;
        _gearPulseRemaining = 0;
        _neutralGapRemaining = 0;
        _currentGear = 0;
        _currentGearLabel = "N";
        _rangeActive = false;
        _splitterActive = false;
    }

    public static IReadOnlyList<ShifterGearSlot> GetActiveSlots(ResolvedProfile profile)
    {
        if (profile.ShifterMode == ShifterMode.Sequential) return [];
        var seen = new HashSet<int>();
        var list = new List<ShifterGearSlot>();
        foreach (var slot in profile.HShifterSlots)
        {
            if (slot == null || slot.Gear == 0) continue;
            if (seen.Add(slot.Gear) && list.Count < ShifterDefaults.MaxSlotCount)
                list.Add(slot);
        }
        return list;
    }

    /// <summary>Ordered sequence for SequentialToH stepping: [reverse slots..., 0 (Neutral), forward slots...].</summary>
    public static List<int> BuildStepSequence(IReadOnlyList<ShifterGearSlot> slots)
    {
        var seq = new List<int>(slots.Count + 1);
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Gear < 0) seq.Add(slots[i].Gear);
        seq.Add(0);
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Gear > 0) seq.Add(slots[i].Gear);
        return seq;
    }

    public static string? Validate(
        ResolvedProfile profile,
        int buttonCount,
        IEnumerable<int>? reservedKeys = null,
        IEnumerable<int>? reservedButtons = null)
    {
        if (!Enum.IsDefined(profile.ShifterMode))
            return "Unsupported shifter mode.";
        if (!Enum.IsDefined(profile.HShifterActivation))
            return "Unsupported H-shifter activation mode.";
        if (!Enum.IsDefined(profile.HShifterRangeMode) || !Enum.IsDefined(profile.HShifterSplitterMode))
            return "Unsupported Range/Splitter modifier mode.";
        if (profile.HShifterPulseMs is < ShifterDefaults.MinPulseMs or > ShifterDefaults.MaxPulseMs)
            return $"H-shifter pulse duration must be {ShifterDefaults.MinPulseMs}–{ShifterDefaults.MaxPulseMs} ms.";
        if (profile.HShifterNeutralGapMs is < 0 or > ShifterDefaults.MaxNeutralGapMs)
            return $"Neutral gap duration must be 0–{ShifterDefaults.MaxNeutralGapMs} ms.";
        if (profile.ShiftPulseMinMs is < 0 or > ShifterDefaults.MaxTimingMs ||
            profile.ShiftDebounceMs is < 0 or > ShifterDefaults.MaxTimingMs)
            return $"Shift timing must be 0–{ShifterDefaults.MaxTimingMs} ms.";

        if (profile.ShifterMode == ShifterMode.Sequential) return null;

        int maxButton = Math.Min(128, buttonCount);
        var usedKeys = new HashSet<int>(reservedKeys?.Where(k => k != 0) ?? []);
        var usedButtons = new HashSet<int>(reservedButtons?.Where(b => b >= ShifterDefaults.FirstGearButton) ?? []);
        var seenGears = new HashSet<int>();

        if (profile.HShifterNeutralKey is < 0 or > 255)
            return "Invalid neutral key.";
        if (profile.HShifterNeutralKey != 0 && !usedKeys.Add(profile.HShifterNeutralKey))
            return "The neutral key is already assigned to another action.";

        if (profile.HShifterRangeEnabled)
        {
            if (profile.HShifterRangeKey is < 0 or > 255)
                return "Invalid Range key.";
            if (profile.HShifterRangeKey != 0 && !usedKeys.Add(profile.HShifterRangeKey))
                return "The Range key is already assigned to another action.";
            string? rangeBtnError = ValidateOptionalButton(profile.HShifterRangeButton, maxButton, usedButtons, "Range");
            if (rangeBtnError != null) return rangeBtnError;
        }

        if (profile.HShifterSplitterEnabled)
        {
            if (profile.HShifterSplitterKey is < 0 or > 255)
                return "Invalid Splitter key.";
            if (profile.HShifterSplitterKey != 0 && !usedKeys.Add(profile.HShifterSplitterKey))
                return "The Splitter key is already assigned to another action.";
            string? splitBtnError = ValidateOptionalButton(profile.HShifterSplitterButton, maxButton, usedButtons, "Splitter");
            if (splitBtnError != null) return splitBtnError;
        }

        bool checkSlotKeys = profile.ShifterMode is ShifterMode.HShifter or ShifterMode.Hybrid;
        int validSlotCount = 0;
        foreach (var slot in profile.HShifterSlots)
        {
            if (slot == null || slot.Gear == 0) continue;
            validSlotCount++;
            if (validSlotCount > ShifterDefaults.MaxSlotCount)
                return $"At most {ShifterDefaults.MaxSlotCount} gear slots are supported.";
            if (!seenGears.Add(slot.Gear))
                return "Duplicate gear slot in H-shifter configuration.";
            if (slot.Key is < 0 or > 255)
                return "Invalid key assigned to an H-shifter gear.";
            if (checkSlotKeys && slot.Key != 0 && !usedKeys.Add(slot.Key))
                return "An H-shifter key is already assigned to another action.";
            string? btnError = ValidateOptionalButton(slot.Button, maxButton, usedButtons, ShifterDefaults.SlotCode(slot));
            if (btnError != null) return btnError;
        }

        return null;
    }

    private static string? ValidateOptionalButton(int button, int maxButton, HashSet<int> usedButtons, string name)
    {
        if (button == 0) return null;
        if (button < ShifterDefaults.FirstGearButton || button > maxButton)
            return maxButton < ShifterDefaults.FirstGearButton
                ? "The current output device does not have enough buttons for H-shifter gears."
                : $"Output button for '{name}' must be 0 (unassigned) or {ShifterDefaults.FirstGearButton}–{maxButton} (buttons 1 and 2 are reserved for sequential shifting).";
        if (!usedButtons.Add(button))
            return $"Output button {button} for '{name}' conflicts with another gear or virtual button.";
        return null;
    }

    public ShifterOutput Process(
        ResolvedProfile profile,
        IInputSource input,
        bool enabled,
        bool rawShiftDown,
        bool rawShiftUp,
        double elapsedSeconds,
        int buttonCount = 128)
    {
        double elapsed = double.IsFinite(elapsedSeconds) ? Math.Max(0, elapsedSeconds) : 0;

        if (_lastMode != profile.ShifterMode)
        {
            _lastMode = profile.ShifterMode;
            if (profile.ShifterMode == ShifterMode.Sequential)
            {
                _currentGear = 0;
                _currentGearLabel = "N";
                _rangeActive = false;
                _splitterActive = false;
            }
            _gearPulseRemaining = 0;
            _neutralGapRemaining = 0;
        }

        if (!enabled)
        {
            Array.Clear(_slotArmed);
            _shiftUpArmed = false;
            _shiftDownArmed = false;
            _shiftUpHeldAllowed = false;
            _shiftDownHeldAllowed = false;
            _neutralArmed = false;
            _rangeArmed = false;
            _splitterArmed = false;
            _upPulseRemaining = 0;
            _downPulseRemaining = 0;
            _gearPulseRemaining = 0;
            _neutralGapRemaining = 0;
            _wasShiftUp = rawShiftUp;
            _wasShiftDown = rawShiftDown;
            _wasNeutralDown = profile.HShifterNeutralKey != 0 && input.IsKeyDown(profile.HShifterNeutralKey);
            _wasRangeDown = profile.HShifterRangeEnabled && profile.HShifterRangeKey != 0 && input.IsKeyDown(profile.HShifterRangeKey);
            _wasSplitterDown = profile.HShifterSplitterEnabled && profile.HShifterSplitterKey != 0 && input.IsKeyDown(profile.HShifterSplitterKey);
            return new ShifterOutput(false, false, default, _currentGear, _currentGearLabel, _rangeActive, _splitterActive);
        }

        _upPulseRemaining = Math.Max(0, _upPulseRemaining - elapsed);
        _downPulseRemaining = Math.Max(0, _downPulseRemaining - elapsed);
        _upCooldownRemaining = Math.Max(0, _upCooldownRemaining - elapsed);
        _downCooldownRemaining = Math.Max(0, _downCooldownRemaining - elapsed);

        // Decrement neutral gap first; in Pulse mode, pulse duration starts counting after the neutral gap finishes.
        if (_neutralGapRemaining > 0)
        {
            double gapStep = Math.Min(_neutralGapRemaining, elapsed);
            _neutralGapRemaining = Math.Max(0, _neutralGapRemaining - gapStep);
            double leftover = elapsed - gapStep;
            if (leftover > 0) _gearPulseRemaining = Math.Max(0, _gearPulseRemaining - leftover);
        }
        else
        {
            _gearPulseRemaining = Math.Max(0, _gearPulseRemaining - elapsed);
        }

        if (!rawShiftUp) { _shiftUpArmed = true; _shiftUpHeldAllowed = false; }
        if (!rawShiftDown) { _shiftDownArmed = true; _shiftDownHeldAllowed = false; }

        bool shiftUpEdge = rawShiftUp && !_wasShiftUp && _shiftUpArmed;
        bool shiftDownEdge = rawShiftDown && !_wasShiftDown && _shiftDownArmed;
        _wasShiftUp = rawShiftUp;
        _wasShiftDown = rawShiftDown;

        double minPulseSec = Math.Clamp(profile.ShiftPulseMinMs, 0, ShifterDefaults.MaxTimingMs) / 1000.0;
        double debounceSec = Math.Clamp(profile.ShiftDebounceMs, 0, ShifterDefaults.MaxTimingMs) / 1000.0;

        bool outShiftDown = false;
        bool outShiftUp = false;

        if (profile.ShifterMode is ShifterMode.Sequential or ShifterMode.Hybrid)
        {
            if (minPulseSec <= 0 && debounceSec <= 0)
            {
                outShiftDown = rawShiftDown;
                outShiftUp = rawShiftUp;
            }
            else
            {
                if (shiftUpEdge && _upCooldownRemaining <= 0)
                {
                    _upPulseRemaining = minPulseSec;
                    _upCooldownRemaining = debounceSec;
                    _shiftUpHeldAllowed = true;
                }
                if (shiftDownEdge && _downCooldownRemaining <= 0)
                {
                    _downPulseRemaining = minPulseSec;
                    _downCooldownRemaining = debounceSec;
                    _shiftDownHeldAllowed = true;
                }
                outShiftUp = _upPulseRemaining > 0 || (rawShiftUp && _shiftUpHeldAllowed);
                outShiftDown = _downPulseRemaining > 0 || (rawShiftDown && _shiftDownHeldAllowed);
            }
        }

        if (profile.ShifterMode == ShifterMode.Sequential)
        {
            _currentGear = 0;
            _currentGearLabel = "N";
            _rangeActive = false;
            _splitterActive = false;
            _neutralGapRemaining = 0;
            return new ShifterOutput(outShiftDown, outShiftUp, default, 0, "N", false, false);
        }

        // Gather active custom slots without heap allocations
        var rawSlots = profile.HShifterSlots;
        int slotCount = 0;
        Span<int> slotGears = stackalloc int[ShifterDefaults.MaxSlotCount];
        Span<int> slotKeys = stackalloc int[ShifterDefaults.MaxSlotCount];
        Span<int> slotButtons = stackalloc int[ShifterDefaults.MaxSlotCount];
        Span<int> slotSourceIndex = stackalloc int[ShifterDefaults.MaxSlotCount];
        Span<bool> slotIsCrawler = stackalloc bool[ShifterDefaults.MaxSlotCount];

        for (int i = 0; i < rawSlots.Length && slotCount < ShifterDefaults.MaxSlotCount; i++)
        {
            var s = rawSlots[i];
            if (s == null || s.Gear == 0) continue;
            bool duplicate = false;
            for (int j = 0; j < slotCount; j++)
            {
                if (slotGears[j] == s.Gear) { duplicate = true; break; }
            }
            if (duplicate) continue;
            slotGears[slotCount] = s.Gear;
            slotKeys[slotCount] = s.Key;
            slotButtons[slotCount] = s.Button;
            slotSourceIndex[slotCount] = i;
            slotIsCrawler[slotCount] = s.Gear > 0 && IsCrawlerLabel(ShifterDefaults.SlotCode(s));
            slotCount++;
        }

        if (_currentGear != 0 && FindGearSlotIndex(slotGears, slotCount, _currentGear) < 0)
        {
            _currentGear = 0;
            _currentGearLabel = "N";
            _gearPulseRemaining = 0;
            _neutralGapRemaining = 0;
        }

        int previousGear = _currentGear;

        bool autoModifiers = profile.ShifterMode == ShifterMode.SequentialToH &&
                             profile.HShifterAutoRangeSplitter &&
                             (profile.HShifterRangeEnabled || profile.HShifterSplitterEnabled);

        // Process manual Range & Splitter keys first (in autoModifiers mode, manual keys act as toggle overrides)
        ProcessModifier(profile.HShifterRangeEnabled, profile.HShifterRangeKey,
            autoModifiers ? ShifterModifierMode.Toggle : profile.HShifterRangeMode,
            input, ref _wasRangeDown, ref _rangeArmed, ref _rangeActive);
        ProcessModifier(profile.HShifterSplitterEnabled, profile.HShifterSplitterKey,
            autoModifiers ? ShifterModifierMode.Toggle : profile.HShifterSplitterMode,
            input, ref _wasSplitterDown, ref _splitterArmed, ref _splitterActive);

        // Neutral key handling
        bool neutralDown = profile.HShifterNeutralKey != 0 && input.IsKeyDown(profile.HShifterNeutralKey);
        if (!neutralDown) _neutralArmed = true;
        bool neutralEdge = neutralDown && !_wasNeutralDown && _neutralArmed;
        _wasNeutralDown = neutralDown;
        if (neutralEdge)
        {
            _currentGear = 0;
            _gearPulseRemaining = 0;
            _neutralGapRemaining = 0;
            if (autoModifiers)
            {
                _rangeActive = false;
                _splitterActive = false;
            }
        }

        double hPulseSec = Math.Clamp(profile.HShifterPulseMs, ShifterDefaults.MinPulseMs, ShifterDefaults.MaxPulseMs) / 1000.0;
        double neutralGapSec = Math.Clamp(profile.HShifterNeutralGapMs, 0, ShifterDefaults.MaxNeutralGapMs) / 1000.0;
        int maxButton = Math.Min(128, buttonCount);

        if (profile.ShifterMode == ShifterMode.SequentialToH)
        {
            if (autoModifiers)
            {
                Span<AutoStep> steps = stackalloc AutoStep[ShifterDefaults.MaxSlotCount * 4 + 1];
                int stepLen = BuildAutoSteps(slotGears, slotIsCrawler, slotCount,
                    profile.HShifterRangeEnabled, profile.HShifterSplitterEnabled, steps);

                int pos = FindAutoStepIndex(steps, stepLen, _currentGear,
                    profile.HShifterRangeEnabled && _rangeActive,
                    profile.HShifterSplitterEnabled && _splitterActive);

                if (shiftUpEdge && _upCooldownRemaining <= 0 && pos + 1 < stepLen)
                {
                    var next = steps[pos + 1];
                    _currentGear = next.Gear;
                    _rangeActive = profile.HShifterRangeEnabled && next.Range;
                    _splitterActive = profile.HShifterSplitterEnabled && next.Splitter;
                    _upCooldownRemaining = debounceSec;
                    if (profile.HShifterActivation == HShifterActivationMode.Pulse)
                        _gearPulseRemaining = _currentGear != 0 ? hPulseSec : 0;
                }
                if (shiftDownEdge && _downCooldownRemaining <= 0 && pos - 1 >= 0)
                {
                    var next = steps[pos - 1];
                    _currentGear = next.Gear;
                    _rangeActive = profile.HShifterRangeEnabled && next.Range;
                    _splitterActive = profile.HShifterSplitterEnabled && next.Splitter;
                    _downCooldownRemaining = debounceSec;
                    if (profile.HShifterActivation == HShifterActivationMode.Pulse)
                        _gearPulseRemaining = _currentGear != 0 ? hPulseSec : 0;
                }
            }
            else
            {
                Span<int> stepSeq = stackalloc int[ShifterDefaults.MaxSlotCount + 1];
                int stepLen = 0;
                for (int i = 0; i < slotCount; i++)
                    if (slotGears[i] < 0) stepSeq[stepLen++] = slotGears[i];
                stepSeq[stepLen++] = 0;
                for (int i = 0; i < slotCount; i++)
                    if (slotGears[i] > 0) stepSeq[stepLen++] = slotGears[i];

                int pos = 0;
                for (int i = 0; i < stepLen; i++)
                    if (stepSeq[i] == _currentGear) { pos = i; break; }

                if (shiftUpEdge && _upCooldownRemaining <= 0 && pos + 1 < stepLen)
                {
                    _currentGear = stepSeq[pos + 1];
                    _upCooldownRemaining = debounceSec;
                    if (profile.HShifterActivation == HShifterActivationMode.Pulse)
                        _gearPulseRemaining = _currentGear != 0 ? hPulseSec : 0;
                }
                if (shiftDownEdge && _downCooldownRemaining <= 0 && pos - 1 >= 0)
                {
                    _currentGear = stepSeq[pos - 1];
                    _downCooldownRemaining = debounceSec;
                    if (profile.HShifterActivation == HShifterActivationMode.Pulse)
                        _gearPulseRemaining = _currentGear != 0 ? hPulseSec : 0;
                }
            }
        }
        else
        {
            // HShifter or Hybrid
            int heldGear = 0;
            int newlyPressedGear = 0;
            for (int i = 0; i < slotCount; i++)
            {
                int gear = slotGears[i];
                int key = slotKeys[i];
                bool down = key != 0 && input.IsKeyDown(key);
                if (!down) _slotArmed[i] = true;
                bool edge = down && !_slotWasDown[i] && _slotArmed[i];
                _slotWasDown[i] = down;

                if (profile.HShifterActivation == HShifterActivationMode.Hold)
                {
                    if (edge) newlyPressedGear = gear;
                    else if (down && _slotArmed[i] && (heldGear == 0 || gear == _currentGear)) heldGear = gear;
                }
                else if (edge)
                {
                    if (profile.HShifterActivation == HShifterActivationMode.Latch)
                    {
                        _currentGear = (_currentGear == gear && profile.HShifterToggleNeutralOnRepress) ? 0 : gear;
                    }
                    else // Pulse
                    {
                        _currentGear = gear;
                        _gearPulseRemaining = hPulseSec;
                    }
                }
            }

            if (profile.HShifterActivation == HShifterActivationMode.Hold)
            {
                _currentGear = neutralDown ? 0 : (newlyPressedGear != 0 ? newlyPressedGear : heldGear);
            }
        }

        // Trigger neutral gap when transitioning directly between two different non-neutral gear slots
        if (_currentGear == 0)
        {
            _neutralGapRemaining = 0;
        }
        else if (neutralGapSec > 0 && previousGear != 0 && _currentGear != previousGear)
        {
            _neutralGapRemaining = neutralGapSec;
        }

        // Build output buttons and label
        OutputButtons gearButtons = default;
        if (_currentGear == 0)
        {
            _currentGearLabel = "N";
        }
        else
        {
            int activeIdx = FindGearSlotIndex(slotGears, slotCount, _currentGear);
            if (activeIdx >= 0)
            {
                _currentGearLabel = ShifterDefaults.SlotCode(rawSlots[slotSourceIndex[activeIdx]]);
                int btn = slotButtons[activeIdx];
                bool emit = _neutralGapRemaining <= 0 &&
                            btn >= ShifterDefaults.FirstGearButton && btn <= maxButton &&
                            (profile.HShifterActivation != HShifterActivationMode.Pulse || _gearPulseRemaining > 0);
                if (emit) gearButtons = gearButtons.With(btn);
            }
            else
            {
                _currentGearLabel = "N";
            }
        }

        // Range & Splitter flags update immediately (even during Neutral gap) so ETS2/ATS register range changes in Neutral
        if (profile.HShifterRangeEnabled && _rangeActive &&
            profile.HShifterRangeButton >= ShifterDefaults.FirstGearButton && profile.HShifterRangeButton <= maxButton)
        {
            gearButtons = gearButtons.With(profile.HShifterRangeButton);
        }

        if (profile.HShifterSplitterEnabled && _splitterActive &&
            profile.HShifterSplitterButton >= ShifterDefaults.FirstGearButton && profile.HShifterSplitterButton <= maxButton)
        {
            gearButtons = gearButtons.With(profile.HShifterSplitterButton);
        }

        return new ShifterOutput(outShiftDown, outShiftUp, gearButtons, _currentGear, _currentGearLabel, _rangeActive, _splitterActive, _neutralGapRemaining > 0);
    }

    private static bool IsCrawlerLabel(string label) =>
        label.Length > 0 && (label[0] == 'C' || label[0] == 'c');

    private static int BuildAutoSteps(
        ReadOnlySpan<int> slotGears,
        ReadOnlySpan<bool> slotIsCrawler,
        int slotCount,
        bool useRange,
        bool useSplitter,
        Span<AutoStep> steps)
    {
        int len = 0;
        // Reverse gears stay in Range LO / Split LO
        for (int i = 0; i < slotCount; i++)
            if (slotGears[i] < 0) steps[len++] = new AutoStep(slotGears[i], false, false);

        // Neutral
        steps[len++] = new AutoStep(0, false, false);

        bool hasNonCrawlerForward = false;
        for (int i = 0; i < slotCount; i++)
        {
            if (slotGears[i] > 0 && !slotIsCrawler[i])
            {
                hasNonCrawlerForward = true;
                break;
            }
        }

        int rangeCount = useRange ? 2 : 1;
        for (int r = 0; r < rangeCount; r++)
        {
            bool rangeHi = r == 1;
            for (int i = 0; i < slotCount; i++)
            {
                if (slotGears[i] <= 0) continue;
                if (rangeHi && hasNonCrawlerForward && slotIsCrawler[i]) continue;

                steps[len++] = new AutoStep(slotGears[i], rangeHi, false);
                if (useSplitter)
                    steps[len++] = new AutoStep(slotGears[i], rangeHi, true);
            }
        }

        return len;
    }

    private static int FindAutoStepIndex(ReadOnlySpan<AutoStep> steps, int len, int gear, bool range, bool splitter)
    {
        int neutralIdx = 0;
        int gearFallback = -1;
        for (int i = 0; i < len; i++)
        {
            if (steps[i].Gear == 0) neutralIdx = i;
            if (steps[i].Gear == gear)
            {
                if (gear == 0) return i;
                if (steps[i].Range == range && steps[i].Splitter == splitter) return i;
                if (gearFallback < 0) gearFallback = i;
            }
        }
        return gearFallback >= 0 ? gearFallback : neutralIdx;
    }

    private static void ProcessModifier(
        bool enabled,
        int key,
        ShifterModifierMode mode,
        IInputSource input,
        ref bool wasDown,
        ref bool armed,
        ref bool active)
    {
        if (!enabled)
        {
            active = false;
            wasDown = false;
            armed = false;
            return;
        }
        bool down = key != 0 && input.IsKeyDown(key);
        if (!down) armed = true;
        bool edge = down && !wasDown && armed;
        wasDown = down;

        if (mode == ShifterModifierMode.Hold)
            active = down && armed;
        else if (edge)
            active = !active;
    }

    private static int FindGearSlotIndex(ReadOnlySpan<int> gears, int count, int gear)
    {
        for (int i = 0; i < count; i++)
            if (gears[i] == gear) return i;
        return -1;
    }
}
