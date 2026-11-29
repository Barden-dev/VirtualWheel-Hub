using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SimRacingHub.Application.Features.KeyBindings;
using SimRacingHub.Application.Features.Shifter;
using SimRacingHub.Avalonia.Controls;

namespace SimRacingHub.Avalonia.Views.Shifter;

public partial class ShifterView : UserControl
{
    private TopLevel? _topLevel;
    private DispatcherTimer? _previewTimer;

    public ShifterView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachPreviewListeners();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachPreviewListeners();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachPreviewListeners()
    {
        DetachPreviewListeners();
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel == null) return;

        _topLevel.AddHandler(InputElement.KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.PointerReleasedEvent, OnWindowPointerReleased, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(InputElement.PointerWheelChangedEvent, OnWindowPointerWheelChanged, RoutingStrategies.Tunnel);
        if (_topLevel is Window window)
            window.Deactivated += OnWindowDeactivated;

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _previewTimer.Tick += OnPreviewTimerTick;
    }

    private void DetachPreviewListeners()
    {
        if (_previewTimer != null)
        {
            _previewTimer.Stop();
            _previewTimer.Tick -= OnPreviewTimerTick;
            _previewTimer = null;
        }
        if (_topLevel != null)
        {
            _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnWindowKeyDown);
            _topLevel.RemoveHandler(InputElement.KeyUpEvent, OnWindowKeyUp);
            _topLevel.RemoveHandler(InputElement.PointerPressedEvent, OnWindowPointerPressed);
            _topLevel.RemoveHandler(InputElement.PointerReleasedEvent, OnWindowPointerReleased);
            _topLevel.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWindowPointerWheelChanged);
            if (_topLevel is Window window)
                window.Deactivated -= OnWindowDeactivated;
            _topLevel = null;
        }
        if (DataContext is ShifterViewModel vm)
            vm.ResetPreview();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (DataContext is ShifterViewModel vm)
            vm.ResetPreview();
        _previewTimer?.Stop();
    }

    private void OnPreviewTimerTick(object? sender, EventArgs e)
    {
        if (DataContext is not ShifterViewModel vm || !IsEffectivelyVisible || !vm.IsPreviewActive)
        {
            _previewTimer?.Stop();
            return;
        }
        vm.TickPreview(0.033);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e) => HandleWindowKey(e, isDown: true);
    private void OnWindowKeyUp(object? sender, KeyEventArgs e) => HandleWindowKey(e, isDown: false);

    private void HandleWindowKey(KeyEventArgs e, bool isDown)
    {
        if (!IsEffectivelyVisible || DataContext is not ShifterViewModel vm) return;
        if (IsEditingTextOrCapturingKey()) return;

        int vk = ResolveVirtualKey(e);
        if (vk == 0) return;

        if (vm.HandlePreviewKey(vk, isDown))
        {
            EnsurePreviewTimerRunning(vm);
        }
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e) => HandleWindowMouseButton(e, isDown: true);
    private void OnWindowPointerReleased(object? sender, PointerReleasedEventArgs e) => HandleWindowMouseButton(e, isDown: false);

    private void OnWindowPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!IsEffectivelyVisible || DataContext is not ShifterViewModel vm) return;
        if (e.Delta.Y == 0 || IsEditingTextOrCapturingKey()) return;

        int vk = e.Delta.Y > 0 ? CanonicalKeyMapper.MouseWheelUp : CanonicalKeyMapper.MouseWheelDown;
        if (vm.HandlePreviewKey(vk, isDown: true))
        {
            vm.HandlePreviewKey(vk, isDown: false);
            EnsurePreviewTimerRunning(vm);
        }
    }

    private void HandleWindowMouseButton(PointerEventArgs e, bool isDown)
    {
        if (!IsEffectivelyVisible || DataContext is not ShifterViewModel vm) return;
        if (e.Pointer.Type != PointerType.Mouse || IsEditingTextOrCapturingKey()) return;

        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        int vk = kind switch
        {
            PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => CanonicalKeyMapper.MouseMiddle,
            PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => CanonicalKeyMapper.MouseXButton1,
            PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => CanonicalKeyMapper.MouseXButton2,
            _ => 0
        };
        if (vk == 0) return;

        if (vm.HandlePreviewKey(vk, isDown))
        {
            EnsurePreviewTimerRunning(vm);
        }
    }

    private void EnsurePreviewTimerRunning(ShifterViewModel vm)
    {
        if (_previewTimer != null && vm.IsPreviewActive && !_previewTimer.IsEnabled)
            _previewTimer.Start();
    }

    private bool IsEditingTextOrCapturingKey()
    {
        var focused = _topLevel?.FocusManager?.GetFocusedElement();
        if (focused is TextBox or NumericUpDown) return true;
        if (focused is Visual visual && visual.GetVisualAncestors().Any(a => a is TextBox or NumericUpDown))
            return true;
        return this.GetVisualDescendants().OfType<KeyBindControl>().Any(k => k.IsListening);
    }

    private static int ResolveVirtualKey(KeyEventArgs e)
    {
        if (CanonicalKeyMapper.TryMapPhysicalKeyToVirtualKey(e.PhysicalKey.ToString(), out int vk) && vk != 0)
            return vk;
        if (CanonicalKeyMapper.TryMapKeyNameToVirtualKey(e.Key.ToString(), out vk) && vk != 0)
            return vk;
        return 0;
    }
}
