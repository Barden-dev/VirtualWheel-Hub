using System;
using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SimRacingHub.Models;

public enum ShifterMode
{
    Sequential = 0,
    HShifter = 1,
    Hybrid = 2,
    SequentialToH = 3
}

public enum HShifterActivationMode
{
    Latch = 0,
    Hold = 1,
    Pulse = 2
}

public enum ShifterModifierMode
{
    Toggle = 0,
    Hold = 1
}

public enum ShifterLayoutPreset
{
    FiveSpeed = 0,
    SixSpeed = 1,
    SevenSpeed = 2,
    EightSpeed = 3,
    Truck12Range = 4,
    Truck16RangeSplitter = 5,
    Direct12Speed = 6,
    Direct16Speed = 7,
    Direct18Speed = 8
}

/// <summary>
/// Custom H-shifter slot mapping.
/// Gear: negative values represent reverse gears (ordered before Neutral in SequentialToH),
/// positive values represent forward/crawler gears (ordered after Neutral).
/// Key: 0 = unassigned. Button: 0 = unassigned, 3..128 = virtual output button.
/// </summary>
public sealed record ShifterGearSlot(int Gear, int Key, int Button, string? Label = null);

public static class ShifterDefaults
{
    public const int MinGearCount = 4;
    public const int MaxGearCount = 18;
    public const int DefaultGearCount = 6;
    public const int MaxSlotCount = 24;
    public const int MinPulseMs = 20;
    public const int MaxPulseMs = 1000;
    public const int DefaultPulseMs = 100;
    public const int MaxTimingMs = 500;
    public const int MaxNeutralGapMs = 300;
    public const int FirstGearButton = 3;

    public static string GearCode(int gear) => gear switch
    {
        -1 => "R",
        < -1 => "R" + Math.Abs(gear).ToString(CultureInfo.InvariantCulture),
        0 => "N",
        _ => gear.ToString(CultureInfo.InvariantCulture)
    };

    public static string SlotCode(ShifterGearSlot slot) =>
        !string.IsNullOrWhiteSpace(slot.Label) ? slot.Label.Trim() : GearCode(slot.Gear);

    /// <summary>Builds unassigned (Key=0, Button=0) slot templates for common car and truck gearboxes.</summary>
    public static (ShifterGearSlot[] Slots, bool EnableRange, bool EnableSplitter) CreatePreset(ShifterLayoutPreset preset)
    {
        static ShifterGearSlot[] ForwardWithReverse(int count, bool includeCrawler = false)
        {
            var list = new List<ShifterGearSlot>(count + (includeCrawler ? 2 : 1))
            {
                new(-1, 0, 0, "R")
            };
            int id = 1;
            if (includeCrawler)
            {
                list.Add(new(id++, 0, 0, "C"));
            }
            for (int g = 1; g <= count; g++)
            {
                list.Add(new(id++, 0, 0, g.ToString(CultureInfo.InvariantCulture)));
            }
            return list.ToArray();
        }

        return preset switch
        {
            ShifterLayoutPreset.FiveSpeed => (ForwardWithReverse(5), false, false),
            ShifterLayoutPreset.SixSpeed => (ForwardWithReverse(6), false, false),
            ShifterLayoutPreset.SevenSpeed => (ForwardWithReverse(7), false, false),
            ShifterLayoutPreset.EightSpeed => (ForwardWithReverse(8), false, false),
            ShifterLayoutPreset.Truck12Range => (ForwardWithReverse(6), true, false),
            ShifterLayoutPreset.Truck16RangeSplitter => (ForwardWithReverse(6, includeCrawler: true), true, true),
            ShifterLayoutPreset.Direct12Speed => (ForwardWithReverse(12), false, false),
            ShifterLayoutPreset.Direct16Speed => (ForwardWithReverse(16), false, false),
            ShifterLayoutPreset.Direct18Speed => (ForwardWithReverse(18), false, false),
            _ => (ForwardWithReverse(DefaultGearCount), false, false)
        };
    }

    /// <summary>Default 6-speed unassigned slot list (Key=0, Button=0).</summary>
    public static ShifterGearSlot[] CreateDefaultUnassignedSlots(int forwardCount = DefaultGearCount)
    {
        int count = Math.Clamp(forwardCount, 1, MaxGearCount);
        var list = new ShifterGearSlot[count + 1];
        list[0] = new ShifterGearSlot(-1, 0, 0, "R");
        for (int g = 1; g <= count; g++)
            list[g] = new ShifterGearSlot(g, 0, 0, g.ToString(CultureInfo.InvariantCulture));
        return list;
    }
}

public partial class Profile
{
    [ObservableProperty] private ShifterMode? _shifterMode;
    [ObservableProperty] private int? _shifterGearCount;
    [ObservableProperty] private HShifterActivationMode? _hShifterActivation;
    [ObservableProperty] private bool? _hShifterToggleNeutralOnRepress;
    [ObservableProperty] private int? _hShifterPulseMs;
    [ObservableProperty] private int? _hShifterNeutralKey;
    [ObservableProperty] private int? _shiftPulseMinMs;
    [ObservableProperty] private int? _shiftDebounceMs;
    [ObservableProperty] private ShifterGearSlot[]? _hShifterSlots;

    // Truck Range & Splitter modifiers
    [ObservableProperty] private bool? _hShifterRangeEnabled;
    [ObservableProperty] private int? _hShifterRangeKey;
    [ObservableProperty] private int? _hShifterRangeButton;
    [ObservableProperty] private ShifterModifierMode? _hShifterRangeMode;
    [ObservableProperty] private bool? _hShifterSplitterEnabled;
    [ObservableProperty] private int? _hShifterSplitterKey;
    [ObservableProperty] private int? _hShifterSplitterButton;
    [ObservableProperty] private ShifterModifierMode? _hShifterSplitterMode;
    [ObservableProperty] private int? _hShifterNeutralGapMs;
    [ObservableProperty] private bool? _hShifterAutoRangeSplitter;
    [ObservableProperty] private bool? _hShifterAutoButtons;
}

public partial class ResolvedProfile
{
    [ObservableProperty] private ShifterMode _shifterMode = ShifterMode.Sequential;
    [ObservableProperty] private int _shifterGearCount = ShifterDefaults.DefaultGearCount;
    [ObservableProperty] private HShifterActivationMode _hShifterActivation = HShifterActivationMode.Latch;
    [ObservableProperty] private bool _hShifterToggleNeutralOnRepress = true;
    [ObservableProperty] private int _hShifterPulseMs = ShifterDefaults.DefaultPulseMs;
    [ObservableProperty] private int _hShifterNeutralKey;
    [ObservableProperty] private int _shiftPulseMinMs;
    [ObservableProperty] private int _shiftDebounceMs;
    [ObservableProperty] private ShifterGearSlot[] _hShifterSlots = [];

    // Truck Range & Splitter modifiers
    [ObservableProperty] private bool _hShifterRangeEnabled;
    [ObservableProperty] private int _hShifterRangeKey;
    [ObservableProperty] private int _hShifterRangeButton;
    [ObservableProperty] private ShifterModifierMode _hShifterRangeMode = ShifterModifierMode.Toggle;
    [ObservableProperty] private bool _hShifterSplitterEnabled;
    [ObservableProperty] private int _hShifterSplitterKey;
    [ObservableProperty] private int _hShifterSplitterButton;
    [ObservableProperty] private ShifterModifierMode _hShifterSplitterMode = ShifterModifierMode.Toggle;
    [ObservableProperty] private int _hShifterNeutralGapMs;
    [ObservableProperty] private bool _hShifterAutoRangeSplitter;
    [ObservableProperty] private bool _hShifterAutoButtons = true;
}
