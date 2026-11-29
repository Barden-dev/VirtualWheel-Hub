using System;
using System.Collections.Generic;
using System.Linq;

namespace SimRacingHub.Models;

public partial class ResolvedProfile
{
    public int[] GetReservedVirtualButtonKeys()
    {
        var keys = new List<int>
        {
            KeySteerLeft1, KeySteerLeft2, KeySteerRight1, KeySteerRight2, KeyGas1, KeyGas2, KeyBrake1, KeyBrake2,
            KeyClutch1, KeyClutch2, KeyShiftUp1, KeyShiftUp2, KeyShiftDown1, KeyShiftDown2, KeyCenterSteering1, KeyCenterSteering2,
            KeyToggleHub1, KeyToggleHub2, KeyToggleLock1, KeyToggleLock2, KeyUnlockCursor1, KeyUnlockCursor2
        };
        if (ShifterMode != ShifterMode.Sequential)
        {
            if (HShifterNeutralKey != 0) keys.Add(HShifterNeutralKey);
            if (HShifterRangeEnabled && HShifterRangeKey != 0) keys.Add(HShifterRangeKey);
            if (HShifterSplitterEnabled && HShifterSplitterKey != 0) keys.Add(HShifterSplitterKey);
            if (ShifterMode is ShifterMode.HShifter or ShifterMode.Hybrid)
            {
                foreach (var slot in HShifterSlots)
                    if (slot != null && slot.Gear != 0 && slot.Key != 0)
                        keys.Add(slot.Key);
            }
        }
        return keys.ToArray();
    }

    public int[] GetReservedShifterButtons()
    {
        if (ShifterMode == ShifterMode.Sequential) return [];
        var buttons = new HashSet<int>();
        foreach (var slot in HShifterSlots)
            if (slot != null && slot.Gear != 0 && slot.Button >= ShifterDefaults.FirstGearButton)
                buttons.Add(slot.Button);
        if (HShifterRangeEnabled && HShifterRangeButton >= ShifterDefaults.FirstGearButton)
            buttons.Add(HShifterRangeButton);
        if (HShifterSplitterEnabled && HShifterSplitterButton >= ShifterDefaults.FirstGearButton)
            buttons.Add(HShifterSplitterButton);
        return buttons.ToArray();
    }

    public int[] GetReservedNonShifterKeys() =>
    [
        KeySteerLeft1, KeySteerLeft2, KeySteerRight1, KeySteerRight2, KeyGas1, KeyGas2, KeyBrake1, KeyBrake2,
        KeyClutch1, KeyClutch2, KeyShiftUp1, KeyShiftUp2, KeyShiftDown1, KeyShiftDown2, KeyCenterSteering1, KeyCenterSteering2,
        KeyToggleHub1, KeyToggleHub2, KeyToggleLock1, KeyToggleLock2, KeyUnlockCursor1, KeyUnlockCursor2,
        .. VirtualButtons.Where(binding => binding != null && binding.Key != 0).Select(binding => binding.Key)
    ];
}
