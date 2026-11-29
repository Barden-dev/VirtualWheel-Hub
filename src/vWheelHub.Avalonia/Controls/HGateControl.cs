using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SimRacingHub.Application.Features.Shifter;
using SimRacingHub.Core;
using SimRacingHub.Models;

namespace SimRacingHub.Avalonia.Controls;

/// <summary>Live visual H-pattern, truck multi-gear grid, or sequential shifter diagram.</summary>
public sealed class HGateControl : Control
{
    public static readonly StyledProperty<ShifterMode> ModeProperty =
        AvaloniaProperty.Register<HGateControl, ShifterMode>(nameof(Mode), ShifterMode.Sequential);

    public static readonly StyledProperty<int> ActiveGearProperty =
        AvaloniaProperty.Register<HGateControl, int>(nameof(ActiveGear), 0);

    public static readonly StyledProperty<bool> IsLiveProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(IsLive), false);

    public static readonly StyledProperty<bool> RangeEnabledProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(RangeEnabled), false);

    public static readonly StyledProperty<bool> RangeActiveProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(RangeActive), false);

    public static readonly StyledProperty<bool> SplitterEnabledProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(SplitterEnabled), false);

    public static readonly StyledProperty<bool> SplitterActiveProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(SplitterActive), false);

    public static readonly StyledProperty<bool> ShiftUpActiveProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(ShiftUpActive), false);

    public static readonly StyledProperty<bool> ShiftDownActiveProperty =
        AvaloniaProperty.Register<HGateControl, bool>(nameof(ShiftDownActive), false);

    public static readonly StyledProperty<IEnumerable<ShifterSlotRowViewModel>?> SlotsProperty =
        AvaloniaProperty.Register<HGateControl, IEnumerable<ShifterSlotRowViewModel>?>(nameof(Slots));

    public ShifterMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public int ActiveGear
    {
        get => GetValue(ActiveGearProperty);
        set => SetValue(ActiveGearProperty, value);
    }

    public bool IsLive
    {
        get => GetValue(IsLiveProperty);
        set => SetValue(IsLiveProperty, value);
    }

    public bool RangeEnabled
    {
        get => GetValue(RangeEnabledProperty);
        set => SetValue(RangeEnabledProperty, value);
    }

    public bool RangeActive
    {
        get => GetValue(RangeActiveProperty);
        set => SetValue(RangeActiveProperty, value);
    }

    public bool SplitterEnabled
    {
        get => GetValue(SplitterEnabledProperty);
        set => SetValue(SplitterEnabledProperty, value);
    }

    public bool SplitterActive
    {
        get => GetValue(SplitterActiveProperty);
        set => SetValue(SplitterActiveProperty, value);
    }

    public bool ShiftUpActive
    {
        get => GetValue(ShiftUpActiveProperty);
        set => SetValue(ShiftUpActiveProperty, value);
    }

    public bool ShiftDownActive
    {
        get => GetValue(ShiftDownActiveProperty);
        set => SetValue(ShiftDownActiveProperty, value);
    }

    public IEnumerable<ShifterSlotRowViewModel>? Slots
    {
        get => GetValue(SlotsProperty);
        set => SetValue(SlotsProperty, value);
    }

    private INotifyCollectionChanged? _observedCollection;
    private readonly List<ShifterSlotRowViewModel> _observedRows = new();

    static HGateControl()
    {
        AffectsRender<HGateControl>(
            ModeProperty, ActiveGearProperty, IsLiveProperty,
            RangeEnabledProperty, RangeActiveProperty,
            SplitterEnabledProperty, SplitterActiveProperty,
            ShiftUpActiveProperty, ShiftDownActiveProperty, SlotsProperty);
        SlotsProperty.Changed.AddClassHandler<HGateControl>((ctrl, e) => ctrl.AttachSlots(e.NewValue as IEnumerable<ShifterSlotRowViewModel>));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachSlots();
        base.OnDetachedFromVisualTree(e);
    }

    private void DetachSlots()
    {
        if (_observedCollection != null)
        {
            _observedCollection.CollectionChanged -= OnSlotsCollectionChanged;
            _observedCollection = null;
        }
        foreach (var row in _observedRows) row.PropertyChanged -= OnRowPropertyChanged;
        _observedRows.Clear();
    }

    private void AttachSlots(IEnumerable<ShifterSlotRowViewModel>? slots)
    {
        DetachSlots();
        if (slots == null) return;
        if (slots is INotifyCollectionChanged notify)
        {
            _observedCollection = notify;
            _observedCollection.CollectionChanged += OnSlotsCollectionChanged;
        }
        foreach (var row in slots)
        {
            _observedRows.Add(row);
            row.PropertyChanged += OnRowPropertyChanged;
        }
        InvalidateVisual();
    }

    private void OnSlotsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => AttachSlots(Slots);

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShifterSlotRowViewModel.Key) or nameof(ShifterSlotRowViewModel.Button)
            or nameof(ShifterSlotRowViewModel.Label) or nameof(ShifterSlotRowViewModel.IsActive) or nameof(ShifterSlotRowViewModel.IsReverse))
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 20 || h <= 20) return;

        if (Mode == ShifterMode.Sequential)
        {
            RenderSequential(context, w, h);
            return;
        }

        bool hasModifiers = RangeEnabled || SplitterEnabled;
        double diagramHeight = hasModifiers ? h - 26 : h;

        var rows = Slots?.ToList() ?? [];
        if (rows.Count <= 9)
            RenderClassicHGate(context, w, diagramHeight, rows);
        else
            RenderMultiGearGrid(context, w, diagramHeight, rows);

        if (hasModifiers)
            RenderModifiersBar(context, w, diagramHeight + 4);
    }

    private void RenderSequential(DrawingContext context, double w, double h)
    {
        double cx = w / 2.0;
        double topY = 30;
        double botY = h - 30;
        double midY = h / 2.0;

        var trackPen = new Pen(new SolidColorBrush(Color.Parse("#4A4A4A")), 5, lineCap: PenLineCap.Round);
        context.DrawLine(trackPen, new Point(cx, topY), new Point(cx, botY));

        bool up = IsLive && ShiftUpActive;
        bool down = IsLive && ShiftDownActive;
        if (up)
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#60CDFF")), 5, lineCap: PenLineCap.Round), new Point(cx, midY), new Point(cx, topY));
        if (down)
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 5, lineCap: PenLineCap.Round), new Point(cx, midY), new Point(cx, botY));

        DrawNode(context, cx, topY, "+", "B2", up, false, 14);
        DrawNode(context, cx, midY, "SEQ", null, false, true, 14);
        DrawNode(context, cx, botY, "-", "B1", down, true, 14);
    }

    private void RenderClassicHGate(DrawingContext context, double w, double h, List<ShifterSlotRowViewModel> rows)
    {
        var reverseSlots = rows.Where(r => r.IsReverse).ToList();
        var forwardSlots = rows.Where(r => !r.IsReverse).ToList();

        // Build vertical column pairs: Reverse slots first (up to 2 per column), then forward slots in pairs
        var columns = new List<(ShifterSlotRowViewModel? Top, ShifterSlotRowViewModel? Bottom)>();
        for (int i = 0; i < reverseSlots.Count; i += 2)
            columns.Add((reverseSlots[i], i + 1 < reverseSlots.Count ? reverseSlots[i + 1] : null));
        for (int i = 0; i < forwardSlots.Count; i += 2)
            columns.Add((forwardSlots[i], i + 1 < forwardSlots.Count ? forwardSlots[i + 1] : null));

        if (columns.Count == 0) return;

        double padX = 26;
        double topY = 26;
        double botY = Math.Max(topY + 60, h - 28);
        double midY = (topY + botY) / 2.0;
        double spanX = Math.Max(40, w - padX * 2);
        double stepX = columns.Count > 1 ? spanX / (columns.Count - 1) : 0;

        var trackPen = new Pen(new SolidColorBrush(Color.Parse("#464646")), 4, lineCap: PenLineCap.Round);
        double leftX = columns.Count > 1 ? padX : w / 2.0;
        double rightX = columns.Count > 1 ? padX + stepX * (columns.Count - 1) : w / 2.0;

        if (columns.Count > 1)
            context.DrawLine(trackPen, new Point(leftX, midY), new Point(rightX, midY));

        int active = IsLive ? ActiveGear : 0;
        bool showKeys = Mode is ShifterMode.HShifter or ShifterMode.Hybrid;

        for (int c = 0; c < columns.Count; c++)
        {
            double x = columns.Count > 1 ? padX + stepX * c : w / 2.0;
            var (top, bottom) = columns[c];
            double yStart = top != null ? topY : midY;
            double yEnd = bottom != null ? botY : midY;
            context.DrawLine(trackPen, new Point(x, yStart), new Point(x, yEnd));

            if (top != null && active != 0 && top.Gear == active)
            {
                var accent = top.IsReverse ? Color.Parse("#F59E0B") : Color.Parse("#60CDFF");
                context.DrawLine(new Pen(new SolidColorBrush(accent), 4, lineCap: PenLineCap.Round), new Point(x, midY), new Point(x, topY));
            }
            if (bottom != null && active != 0 && bottom.Gear == active)
            {
                var accent = bottom.IsReverse ? Color.Parse("#F59E0B") : Color.Parse("#60CDFF");
                context.DrawLine(new Pen(new SolidColorBrush(accent), 4, lineCap: PenLineCap.Round), new Point(x, midY), new Point(x, botY));
            }

            if (top != null) DrawSlotNode(context, x, topY, top, active == top.Gear, showKeys, 13);
            if (bottom != null) DrawSlotNode(context, x, botY, bottom, active == bottom.Gear, showKeys, 13);
        }

        double neutralX = (leftX + rightX) / 2.0;
        bool neutralActive = IsLive && active == 0;
        var neutralFill = new SolidColorBrush(neutralActive ? Color.Parse("#2B4B5F") : Color.Parse("#262626"));
        var neutralStroke = new Pen(new SolidColorBrush(neutralActive ? Color.Parse("#60CDFF") : Color.Parse("#555555")), 1.5);
        context.DrawEllipse(neutralFill, neutralStroke, new Point(neutralX, midY), 10.5, 10.5);
        DrawCenteredText(context, "N", neutralX, midY, 9.5, FontWeight.SemiBold,
            neutralActive ? Color.Parse("#E0F2FE") : Color.Parse("#BDBDBD"));
    }

    private void RenderMultiGearGrid(DrawingContext context, double w, double h, List<ShifterSlotRowViewModel> rows)
    {
        int count = rows.Count;
        int cols = count <= 12 ? 6 : count <= 18 ? 7 : 8;
        int rowCount = (int)Math.Ceiling(count / (double)cols);
        double padX = 8;
        double padY = 8;
        double cellW = (w - padX * 2) / cols;
        double cellH = Math.Min(42, (h - padY * 2) / Math.Max(1, rowCount));
        double startY = padY + Math.Max(0, (h - padY * 2 - cellH * rowCount) / 2.0);
        int active = IsLive ? ActiveGear : 0;

        for (int i = 0; i < count; i++)
        {
            int r = i / cols;
            int c = i % cols;
            var slot = rows[i];
            var rect = new Rect(padX + c * cellW + 2, startY + r * cellH + 2, Math.Max(14, cellW - 4), Math.Max(18, cellH - 4));
            bool isActive = active != 0 && slot.Gear == active;
            Color fill = isActive
                ? (slot.IsReverse ? Color.Parse("#D97706") : Color.Parse("#0284C7"))
                : Color.Parse("#2B2B2B");
            Color border = isActive
                ? (slot.IsReverse ? Color.Parse("#FBBF24") : Color.Parse("#60CDFF"))
                : (slot.IsReverse ? Color.Parse("#785A28") : Color.Parse("#4B4B4B"));
            Color fg = isActive ? Colors.White : (slot.IsReverse ? Color.Parse("#FBBF24") : Color.Parse("#EDEDED"));

            context.DrawRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(border), isActive ? 1.8 : 1), rect, 4, 4);
            string code = ShortText(slot.GearCode, 4);
            string sub = slot.Button > 0 ? "B" + slot.Button : "—";
            DrawCenteredText(context, code, rect.Center.X, rect.Y + rect.Height * 0.36, 10, FontWeight.SemiBold, fg);
            DrawCenteredText(context, sub, rect.Center.X, rect.Y + rect.Height * 0.74, 8, FontWeight.Normal,
                isActive ? Color.Parse("#E0F2FE") : Color.Parse("#9A9A9A"));
        }
    }

    private void RenderModifiersBar(DrawingContext context, double w, double y)
    {
        var badges = new List<(string Text, bool Active)>();
        if (RangeEnabled) badges.Add(($"RNG: {(IsLive && RangeActive ? "HI" : "LO")}", IsLive && RangeActive));
        if (SplitterEnabled) badges.Add(($"SPL: {(IsLive && SplitterActive ? "HI" : "LO")}", IsLive && SplitterActive));
        if (badges.Count == 0) return;

        double badgeW = 92;
        double gap = 10;
        double totalW = badges.Count * badgeW + (badges.Count - 1) * gap;
        double x = (w - totalW) / 2.0;

        foreach (var (text, active) in badges)
        {
            var rect = new Rect(x, y, badgeW, 20);
            var fill = new SolidColorBrush(active ? Color.Parse("#3D260C") : Color.Parse("#262626"));
            var stroke = new Pen(new SolidColorBrush(active ? Color.Parse("#F59E0B") : Color.Parse("#4B4B4B")), 1);
            context.DrawRectangle(fill, stroke, rect, 4, 4);
            DrawCenteredText(context, text, rect.Center.X, rect.Center.Y, 10, FontWeight.SemiBold,
                active ? Color.Parse("#FBBF24") : Color.Parse("#BDBDBD"));
            x += badgeW + gap;
        }
    }

    private static void DrawSlotNode(DrawingContext context, double x, double y, ShifterSlotRowViewModel row, bool isActive, bool showKeys, double radius)
    {
        string code = ShortText(row.GearCode, 4);
        string sub = showKeys && row.Key != 0
            ? ShortText(KeyNameFormatter.Format(row.Key), 6)
            : (row.Button > 0 ? "B" + row.Button : "—");
        DrawNode(context, x, y, code, sub, isActive, row.IsReverse, radius);
    }

    private static void DrawNode(DrawingContext context, double x, double y, string label, string? subLabel, bool isActive, bool isAccentAlt, double r)
    {
        Color fillColor = isActive
            ? (isAccentAlt ? Color.Parse("#D97706") : Color.Parse("#0284C7"))
            : Color.Parse("#2B2B2B");
        Color borderColor = isActive
            ? (isAccentAlt ? Color.Parse("#FBBF24") : Color.Parse("#60CDFF"))
            : (isAccentAlt ? Color.Parse("#785A28") : Color.Parse("#525252"));
        Color textColor = isActive ? Colors.White : (isAccentAlt ? Color.Parse("#FBBF24") : Color.Parse("#EDEDED"));

        context.DrawEllipse(new SolidColorBrush(fillColor), new Pen(new SolidColorBrush(borderColor), isActive ? 2 : 1.25), new Point(x, y), r, r);
        DrawCenteredText(context, label, x, y, label.Length > 2 ? 8.5 : 10.5, FontWeight.SemiBold, textColor);

        if (!string.IsNullOrEmpty(subLabel))
            DrawCenteredText(context, subLabel, x, y + r + 8, 9, FontWeight.Normal, Color.Parse("#A3A3A3"));
    }

    private static string ShortText(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static void DrawCenteredText(DrawingContext context, string text, double cx, double cy, double size, FontWeight weight, Color color)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, weight),
            size,
            new SolidColorBrush(color));
        context.DrawText(ft, new Point(cx - ft.Width / 2.0, cy - ft.Height / 2.0));
    }
}
