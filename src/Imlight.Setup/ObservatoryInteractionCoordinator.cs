using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Imlight.Setup;

internal static class ObservatoryInteraction {

    internal static readonly AttachedProperty<bool> SuppressOwnButtonImpulseProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("SuppressOwnButtonImpulse", typeof(ObservatoryInteraction), false);

    internal static readonly AttachedProperty<bool> AsyncCommitProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("AsyncCommit", typeof(ObservatoryInteraction), false);

    private static readonly ConditionalWeakTable<TopLevel, ObservatoryInteractionCoordinator> s_coordinators = new();
    private static int s_globalSuppressDepth;

    internal static bool IsGloballySuppressed => s_globalSuppressDepth > 0;

    internal static void SetSuppressOwnButtonImpulse(Control control, bool suppress) => control.SetValue(SuppressOwnButtonImpulseProperty, suppress);
    internal static bool GetSuppressOwnButtonImpulse(Control control) => control.GetValue(SuppressOwnButtonImpulseProperty);

    internal static void SetAsyncCommit(Control control, bool asyncCommit) => control.SetValue(AsyncCommitProperty, asyncCommit);
    internal static bool GetAsyncCommit(Control control) => control.GetValue(AsyncCommitProperty);

    internal static void RegisterCoordinator(TopLevel root, ObservatoryInteractionCoordinator coordinator) {
        s_coordinators.Remove(root);
        s_coordinators.Add(root, coordinator);
    }

    internal static void UnregisterCoordinator(TopLevel root) => s_coordinators.Remove(root);

    internal static long BeginAsyncToggle(ToggleButton toggle) {
        if (TopLevel.GetTopLevel(toggle) is { } top && s_coordinators.TryGetValue(top, out var coord)) {
            return coord.CaptureAsyncGeneration(toggle);
        }

        return 0;
    }

    internal static void CompleteAsyncToggle(ToggleButton toggle, long generation, bool accepted, bool? finalState) {
        if (TopLevel.GetTopLevel(toggle) is { } top && s_coordinators.TryGetValue(top, out var coord)) {
            coord.CompleteAsyncToggle(toggle, generation, accepted, finalState);
        }
    }

    internal static IDisposable SuppressScope() {
        s_globalSuppressDepth++;
        return new ScopeToken();
    }

    private sealed class ScopeToken : IDisposable {
        private bool _disposed;
        public void Dispose() {
            if (_disposed) {
                return;
            }

            _disposed = true;
            if (s_globalSuppressDepth > 0) {
                s_globalSuppressDepth--;
            }
        }
    }

}

internal sealed class ObservatoryInteractionCoordinator : IDisposable {

    private sealed class ToggleTransaction {
        public bool PointerActive;
        public bool KeyActive;
        public Key ActiveKey;
        public bool ClickActive;
        public bool AutomationActive;
        public bool HasSettledState;
        public bool? LastSettledState;
        public long Generation;
        public long ScheduledGeneration;
        public bool PendingAsync;
        public long PendingAsyncGeneration;
        public bool? PendingAsyncPriorState;
        public bool PendingAsyncHadPrior;
        public int ControlSuppressDepth;
    }

    private readonly TopLevel _root;
    private readonly ObservatoryEventBus? _bus;
    private readonly ConditionalWeakTable<ToggleButton, ToggleTransaction> _transactions = new();
    private WeakReference<ToggleButton>? _activeKeyToggle;
    private bool _disposed;

    internal long ToggleFeedbackCount { get; private set; }
    internal long ButtonImpulseCount { get; private set; }
    internal long SuppressedProgrammaticCount { get; private set; }
    internal long AsyncRollbackCount { get; private set; }
    internal long StaleAsyncIgnoredCount { get; private set; }

    internal ObservatoryInteractionCoordinator(TopLevel root, ObservatoryEventBus? bus) {
        _root = root;
        _bus = bus;
        ObservatoryInteraction.RegisterCoordinator(_root, this);
        _root.AddHandler(InputElement.PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleasedTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLostTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.KeyUpEvent, OnKeyUpTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _root.AddHandler(InputElement.LostFocusEvent, OnLostFocusTunnel, RoutingStrategies.Bubble, handledEventsToo: true);
        _root.AddHandler(Button.ClickEvent, OnButtonClickBubble, RoutingStrategies.Bubble, handledEventsToo: true);
        _root.AddHandler(ToggleButton.IsCheckedChangedEvent, OnToggleCheckedChangedBubble, RoutingStrategies.Bubble, handledEventsToo: true);
        if (_root is Window win) {
            win.Deactivated += OnWindowDeactivated;
        }
    }

    internal void MarkAutomationToggle(ToggleButton toggle) {
        var tx = GetTx(toggle);
        if (!tx.HasSettledState) {
            tx.LastSettledState = toggle.IsChecked;
            tx.HasSettledState = true;
        }

        tx.AutomationActive = true;
        tx.Generation++;
        ScheduleClear(toggle, tx.Generation, clearPointer: false, clearKey: false, clearClick: false, clearAutomation: true);
    }

    internal long CaptureAsyncGeneration(ToggleButton toggle) {
        var tx = GetTx(toggle);
        if (ObservatoryInteraction.IsGloballySuppressed || tx.ControlSuppressDepth > 0) {
            return 0;
        }

        var hasUserOrigin = tx.PointerActive || tx.KeyActive || tx.ClickActive || tx.AutomationActive || tx.PendingAsync;
        if (!hasUserOrigin) {
            return 0;
        }

        if (!tx.PendingAsync || tx.PendingAsyncGeneration != tx.Generation) {
            tx.PendingAsync = true;
            tx.PendingAsyncGeneration = tx.Generation;
            tx.PendingAsyncPriorState = tx.LastSettledState;
            tx.PendingAsyncHadPrior = tx.HasSettledState;
        }

        return tx.PendingAsyncGeneration;
    }

    internal void CompleteAsyncToggle(ToggleButton toggle, long generation, bool accepted, bool? finalState) {
        if (_disposed || generation <= 0) {
            return;
        }

        var tx = GetTx(toggle);
        if (!tx.PendingAsync || tx.PendingAsyncGeneration != generation || tx.Generation != generation) {
            StaleAsyncIgnoredCount++;
            return;
        }

        tx.PendingAsync = false;
        var prior = tx.PendingAsyncPriorState;
        var hadPrior = tx.PendingAsyncHadPrior;

        if (!accepted) {
            AsyncRollbackCount++;
            using (SuppressControl(toggle)) {
                if (toggle.IsChecked != finalState) {
                    toggle.IsChecked = finalState;
                }
            }

            tx.LastSettledState = finalState;
            tx.HasSettledState = true;
            return;
        }

        tx.LastSettledState = finalState;
        tx.HasSettledState = true;
        if (!toggle.IsEnabled || !toggle.IsVisible) {
            return;
        }

        if (hadPrior && finalState == prior) {
            SuppressedProgrammaticCount++;
            return;
        }

        EmitToggleFeedback(toggle, finalState);
    }

    internal void CancelPendingToggle(ToggleButton toggle) {
        var tx = GetTx(toggle);
        tx.PendingAsync = false;
        tx.Generation++;
        tx.LastSettledState = toggle.IsChecked;
        tx.HasSettledState = true;
    }

    internal IDisposable SuppressControl(ToggleButton toggle) {
        var tx = GetTx(toggle);
        tx.ControlSuppressDepth++;
        return new ControlSuppressToken(tx);
    }

    internal Rect GetWindowBounds(Visual visual) {
        try {
            var origin = visual.TranslatePoint(new Point(0, 0), _root);
            if (origin is { } pt) {
                return new Rect(pt, visual.Bounds.Size);
            }
        }
        catch (Exception) {
        }

        return new Rect(0, 0, 0, 0);
    }

    private ToggleTransaction GetTx(ToggleButton tb) => _transactions.GetOrCreateValue(tb);

    private void ClearActiveKeyToggle() {
        if (_activeKeyToggle is not null && _activeKeyToggle.TryGetTarget(out var prev)) {
            var prevTx = GetTx(prev);
            prevTx.KeyActive = false;
            prevTx.ActiveKey = Key.None;
        }

        _activeKeyToggle = null;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => ClearActiveKeyToggle();

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e) {
        if (FindAncestorToggle(e.Source as Visual) is { } tb && tb.IsEnabled) {
            var tx = GetTx(tb);
            if (!tx.PendingAsync) {
                tx.LastSettledState = tb.IsChecked;
                tx.HasSettledState = true;
            }
            tx.PointerActive = true;
            tx.PendingAsync = false;
            tx.Generation++;
        }
    }

    private void OnPointerReleasedTunnel(object? sender, PointerReleasedEventArgs e) {
        if (FindAncestorToggle(e.Source as Visual) is { } tb) {
            var tx = GetTx(tb);
            ScheduleClear(tb, tx.Generation, clearPointer: true, clearKey: false, clearClick: false, clearAutomation: false);
        }
    }

    private void OnPointerCaptureLostTunnel(object? sender, PointerCaptureLostEventArgs e) {
        if (FindAncestorToggle(e.Source as Visual) is { } tb) {
            var tx = GetTx(tb);
            ScheduleClear(tb, tx.Generation, clearPointer: true, clearKey: false, clearClick: false, clearAutomation: false);
        }
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e) {
        if (e.Key is not (Key.Space or Key.Enter)) {
            return;
        }

        var target = _root.FocusManager?.GetFocusedElement() as Visual ?? e.Source as Visual;
        if (FindAncestorToggle(target) is { } tb && tb.IsEnabled) {
            var tx = GetTx(tb);
            if (tx.KeyActive && tx.ActiveKey == e.Key) {
                return;
            }

            ClearActiveKeyToggle();
            if (!tx.PendingAsync) {
                tx.LastSettledState = tb.IsChecked;
                tx.HasSettledState = true;
            }
            tx.KeyActive = true;
            tx.ActiveKey = e.Key;
            tx.PendingAsync = false;
            tx.Generation++;
            _activeKeyToggle = new WeakReference<ToggleButton>(tb);
        }
    }

    private void OnKeyUpTunnel(object? sender, KeyEventArgs e) {
        if (e.Key is not (Key.Space or Key.Enter)) {
            return;
        }

        ToggleButton? tb = null;
        if (_activeKeyToggle is not null && _activeKeyToggle.TryGetTarget(out var tracked)) {
            tb = tracked;
        }
        else {
            var target = _root.FocusManager?.GetFocusedElement() as Visual ?? e.Source as Visual;
            tb = FindAncestorToggle(target);
        }

        if (tb is null) {
            return;
        }

        var tx = GetTx(tb);
        if (tx.KeyActive && (tx.ActiveKey == e.Key || tx.ActiveKey == Key.None)) {
            ScheduleClear(tb, tx.Generation, clearPointer: false, clearKey: true, clearClick: false, clearAutomation: false);
        }
    }

    private void OnLostFocusTunnel(object? sender, RoutedEventArgs e) {
        if (FindAncestorToggle(e.Source as Visual) is { } tb) {
            var tx = GetTx(tb);
            tx.KeyActive = false;
            tx.ActiveKey = Key.None;
        }
    }

    private void OnButtonClickBubble(object? sender, RoutedEventArgs e) {
        if (e.Source is ToggleButton tb) {
            if (tb.IsEnabled) {
                var tx = GetTx(tb);
                if (!tx.PointerActive && !tx.KeyActive && !tx.AutomationActive) {
                    if (!tx.PendingAsync) {
                        tx.LastSettledState = tb.IsChecked;
                        tx.HasSettledState = true;
                    }
                    tx.PendingAsync = false;
                    tx.Generation++;
                }

                tx.ClickActive = true;
                ScheduleClear(tb, tx.Generation, clearPointer: false, clearKey: false, clearClick: true, clearAutomation: false);
            }

            return;
        }

        if (e.Source is Button btn && btn.IsEnabled && btn.IsVisible) {
            if (ObservatoryInteraction.GetSuppressOwnButtonImpulse(btn)) {
                return;
            }

            if (btn.Classes.Contains("section-header")
                || btn.Classes.Contains("spine-btn")
                || btn.Classes.Contains("chapter-btn")) {
                return;
            }

            var bounds = GetWindowBounds(btn);
            var kind = ClassifyButton(btn);
            _bus?.Emit(kind, bounds);
            ButtonImpulseCount++;
        }
    }

    private void OnToggleCheckedChangedBubble(object? sender, RoutedEventArgs e) {
        if (e.Source is not ToggleButton tb || !tb.IsEnabled || !tb.IsVisible) {
            return;
        }

        var tx = GetTx(tb);
        if (ObservatoryInteraction.IsGloballySuppressed || tx.ControlSuppressDepth > 0) {
            tx.LastSettledState = tb.IsChecked;
            tx.HasSettledState = true;
            SuppressedProgrammaticCount++;
            return;
        }

        if (tb is RadioButton && tb.IsChecked != true) {
            tx.LastSettledState = tb.IsChecked;
            tx.HasSettledState = true;
            SuppressedProgrammaticCount++;
            return;
        }

        var hasUserOrigin = tx.PointerActive || tx.KeyActive || tx.ClickActive || tx.AutomationActive;
        if (!hasUserOrigin) {
            tx.LastSettledState = tb.IsChecked;
            tx.HasSettledState = true;
            SuppressedProgrammaticCount++;
            return;
        }

        if (ObservatoryInteraction.GetAsyncCommit(tb)) {
            if (!tx.PendingAsync || tx.PendingAsyncGeneration != tx.Generation) {
                tx.PendingAsync = true;
                tx.PendingAsyncGeneration = tx.Generation;
                tx.PendingAsyncPriorState = tx.LastSettledState;
                tx.PendingAsyncHadPrior = tx.HasSettledState;
            }

            return;
        }

        var capturedGen = tx.Generation;
        if (tx.ScheduledGeneration == capturedGen) {
            return;
        }

        tx.ScheduledGeneration = capturedGen;
        var priorSettled = tx.HasSettledState ? tx.LastSettledState : null;
        var hadSettled = tx.HasSettledState;

        Dispatcher.UIThread.Post(() => {
            if (_disposed || tx.Generation != capturedGen) {
                return;
            }

            var finalState = tb.IsChecked;
            tx.LastSettledState = finalState;
            tx.HasSettledState = true;

            if (!tb.IsEnabled || !tb.IsVisible) {
                return;
            }

            if (hadSettled && finalState == priorSettled) {
                SuppressedProgrammaticCount++;
                return;
            }

            EmitToggleFeedback(tb, finalState);
        }, DispatcherPriority.Input);
    }

    private void EmitToggleFeedback(ToggleButton tb, bool? state) {
        ToggleFeedbackCount++;
        var bounds = GetWindowBounds(tb);
        var impulseKind = state switch {
            true => ObservatoryImpulseKind.SwitchOn,
            false => ObservatoryImpulseKind.SwitchOff,
            null => ObservatoryImpulseKind.SwitchIndeterminate,
        };
        _bus?.Emit(impulseKind, bounds);
    }

    private void ScheduleClear(ToggleButton tb, long gen, bool clearPointer, bool clearKey, bool clearClick, bool clearAutomation) {
        Dispatcher.UIThread.Post(() => {
            var tx = GetTx(tb);
            if (tx.Generation != gen) {
                return;
            }

            if (clearPointer) {
                tx.PointerActive = false;
            }

            if (clearKey) {
                tx.KeyActive = false;
                tx.ActiveKey = Key.None;
            }

            if (clearClick) {
                tx.ClickActive = false;
            }

            if (clearAutomation) {
                tx.AutomationActive = false;
            }
        }, DispatcherPriority.Background);
    }

    private static ToggleButton? FindAncestorToggle(Visual? visual) {
        var current = visual;
        while (current is not null) {
            if (current is ToggleButton tb) {
                return tb;
            }

            current = current.GetVisualParent();
        }

        return null;
    }

    private static ObservatoryImpulseKind ClassifyButton(Button btn) {
        if (btn.Classes.Contains("accent")) {
            return ObservatoryImpulseKind.PrimaryAction;
        }

        if (btn.Classes.Contains("danger")) {
            return ObservatoryImpulseKind.DestructiveAction;
        }

        var label = ExtractText(btn.Content);
        if (label.Contains("Stop", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Delete", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Remove", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Discard", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Cancel", StringComparison.OrdinalIgnoreCase)) {
            return ObservatoryImpulseKind.DestructiveAction;
        }

        return ObservatoryImpulseKind.StandardAction;
    }

    private static string ExtractText(object? content) {
        if (content is string s) {
            return s;
        }

        if (content is TextBlock tb) {
            return tb.Text ?? "";
        }

        if (content is Panel panel) {
            foreach (var child in panel.Children) {
                if (child is TextBlock childTb && !string.IsNullOrEmpty(childTb.Text)) {
                    return childTb.Text;
                }
            }
        }

        return "";
    }

    public void Dispose() {
        if (_disposed) {
            return;
        }

        _disposed = true;
        ClearActiveKeyToggle();
        ObservatoryInteraction.UnregisterCoordinator(_root);
        _root.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressedTunnel);
        _root.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleasedTunnel);
        _root.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLostTunnel);
        _root.RemoveHandler(InputElement.KeyDownEvent, OnKeyDownTunnel);
        _root.RemoveHandler(InputElement.KeyUpEvent, OnKeyUpTunnel);
        _root.RemoveHandler(InputElement.LostFocusEvent, OnLostFocusTunnel);
        _root.RemoveHandler(Button.ClickEvent, OnButtonClickBubble);
        _root.RemoveHandler(ToggleButton.IsCheckedChangedEvent, OnToggleCheckedChangedBubble);
        if (_root is Window win) {
            win.Deactivated -= OnWindowDeactivated;
        }
    }

    private sealed class ControlSuppressToken(ToggleTransaction tx) : IDisposable {
        private bool _disposed;
        public void Dispose() {
            if (_disposed) {
                return;
            }

            _disposed = true;
            if (tx.ControlSuppressDepth > 0) {
                tx.ControlSuppressDepth--;
            }
        }
    }

}
