using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Imlight.Setup;

internal sealed class ObservatoryEchoOverlay : Control {

    private const int ACTIVE_INTERVAL_MS = 33;

    private readonly ObservatoryEventBus _bus;
    private readonly DispatcherTimer _timer;
    private bool _movingEnabled = true;

    internal long RenderCount { get; private set; }
    internal bool IsTimerActive => _timer.IsEnabled;

    internal ObservatoryEchoOverlay(ObservatoryEventBus bus) {
        _bus = bus;
        IsHitTestVisible = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ACTIVE_INTERVAL_MS) };
        _timer.Tick += OnTick;
        _bus.Changed += OnBusChanged;
        ManagerMotion.Changed += OnMotionChanged;
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    internal void SetMovingEnabled(bool enabled) {
        _movingEnabled = enabled;
        if (!enabled) {
            _timer.Stop();
        }

        InvalidateVisual();
    }

    internal void DisposeResources() {
        _timer.Stop();
        _bus.Changed -= OnBusChanged;
        ManagerMotion.Changed -= OnMotionChanged;
    }

    private void OnBusChanged() {
        if (!_movingEnabled || ManagerMotion.IsReducedMotion) {
            return;
        }

        if (!_timer.IsEnabled) {
            _timer.Start();
        }

        InvalidateVisual();
    }

    private void OnMotionChanged() => Dispatcher.UIThread.Post(() => {
        if (ManagerMotion.IsReducedMotion || !_movingEnabled) {
            _timer.Stop();
        }

        InvalidateVisual();
    });

    private void OnTick(object? sender, EventArgs e) {
        if (!_movingEnabled || ManagerMotion.IsReducedMotion || !_bus.HasActiveImpulses(_bus.NowSeconds)) {
            _timer.Stop();
            InvalidateVisual();
            return;
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context) {
        if (!_movingEnabled || ManagerMotion.IsReducedMotion) {
            return;
        }

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 1 || h <= 1) {
            return;
        }

        Span<ObservatoryImpulse> impulses = stackalloc ObservatoryImpulse[ObservatoryEventBus.MAX_IMPULSES];
        var now = _bus.NowSeconds;
        var count = _bus.CopyActive(now, impulses);
        if (count == 0) {
            return;
        }

        for (var i = 0; i < count; i++) {
            var imp = impulses[i];
            if (imp.Bounds.Width <= 1 || imp.Bounds.Height <= 1) {
                continue;
            }

            var progress = Math.Clamp((now - imp.CreatedAt) / Math.Max(0.05, imp.Duration), 0.0, 1.0);
            var ease = 1.0 - Math.Pow(1.0 - progress, 3.0);
            var fade = 1.0 - progress;

            switch (imp.Kind) {
                case ObservatoryImpulseKind.PrimaryAction:
                    DrawPerimeterFrame(context, imp.Bounds.Inflate(1.5 + ease * 5.0), imp.Accent, (byte)(155 * fade), 1.8);
                    DrawCornerGlints(context, imp.Bounds.Inflate(2.0 + ease * 3.0), ManagerTheme.GOLD_LIGHT, (byte)(175 * fade), 6.0);
                    break;
                case ObservatoryImpulseKind.StandardAction:
                    DrawPerimeterFrame(context, imp.Bounds.Inflate(1.0 + ease * 3.5), imp.Accent, (byte)(120 * fade), 1.25);
                    break;
                case ObservatoryImpulseKind.DestructiveAction:
                    var inset = 4.0 * (1.0 - ease);
                    DrawPerimeterFrame(context, imp.Bounds.Inflate(inset), imp.Accent, (byte)(145 * fade), 1.5);
                    break;
                case ObservatoryImpulseKind.SwitchOn:
                    DrawSwitchSweep(context, imp.Bounds, imp.Accent, ease, fade, leftToRight: true);
                    break;
                case ObservatoryImpulseKind.SwitchOff:
                    DrawSwitchSweep(context, imp.Bounds, imp.Accent, ease, fade, leftToRight: false);
                    break;
                case ObservatoryImpulseKind.SwitchIndeterminate:
                    DrawPerimeterFrame(context, imp.Bounds.Inflate(1.5), imp.Accent, (byte)(125 * fade), 1.3);
                    break;
                case ObservatoryImpulseKind.SectionExpand:
                case ObservatoryImpulseKind.SectionCollapse:
                    DrawSectionMarginFlare(context, imp.Bounds, imp.Accent, ease, fade, imp.Kind == ObservatoryImpulseKind.SectionExpand);
                    break;
                case ObservatoryImpulseKind.RowSelect:
                    var railAlpha = (byte)(150 * fade);
                    var railPen = new Pen(new SolidColorBrush(Color.FromArgb(railAlpha, imp.Accent.R, imp.Accent.G, imp.Accent.B)), 2.2);
                    context.DrawLine(railPen, new Point(imp.Bounds.Left + 1, imp.Bounds.Top + 3), new Point(imp.Bounds.Left + 1, imp.Bounds.Bottom - 3));
                    break;
            }
        }

        RenderCount++;
    }

    private static void DrawPerimeterFrame(DrawingContext context, Rect rect, Color color, byte alpha, double thickness) {
        if (alpha <= 2 || rect.Width <= 2 || rect.Height <= 2) {
            return;
        }

        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), thickness);
        context.DrawRectangle(null, pen, rect, 6.0, 6.0);
    }

    private static void DrawCornerGlints(DrawingContext context, Rect rect, Color color, byte alpha, double arm) {
        if (alpha <= 2) {
            return;
        }

        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 1.5);
        context.DrawLine(pen, new Point(rect.Left, rect.Top + arm), new Point(rect.Left, rect.Top));
        context.DrawLine(pen, new Point(rect.Left, rect.Top), new Point(rect.Left + arm, rect.Top));
        context.DrawLine(pen, new Point(rect.Right - arm, rect.Top), new Point(rect.Right, rect.Top));
        context.DrawLine(pen, new Point(rect.Right, rect.Top), new Point(rect.Right, rect.Top + arm));
        context.DrawLine(pen, new Point(rect.Left, rect.Bottom - arm), new Point(rect.Left, rect.Bottom));
        context.DrawLine(pen, new Point(rect.Left, rect.Bottom), new Point(rect.Left + arm, rect.Bottom));
        context.DrawLine(pen, new Point(rect.Right - arm, rect.Bottom), new Point(rect.Right, rect.Bottom));
        context.DrawLine(pen, new Point(rect.Right, rect.Bottom), new Point(rect.Right, rect.Bottom - arm));
    }

    private static void DrawSwitchSweep(DrawingContext context, Rect bounds, Color color, double ease, double fade, bool leftToRight) {
        var alpha = (byte)(160 * fade);
        if (alpha <= 2) {
            return;
        }

        var rect = bounds.Inflate(2.0);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 1.6);
        context.DrawRectangle(null, pen, rect, 12.0, 12.0);

        var x = leftToRight
            ? rect.Left + rect.Width * ease
            : rect.Right - rect.Width * ease;
        var sparkBrush = new SolidColorBrush(Color.FromArgb((byte)(190 * fade), color.R, color.G, color.B));
        context.DrawEllipse(sparkBrush, null, new Point(x, rect.Top), 2.6, 2.6);
        context.DrawEllipse(sparkBrush, null, new Point(x, rect.Bottom), 2.2, 2.2);
    }

    private static void DrawSectionMarginFlare(DrawingContext context, Rect bounds, Color color, double ease, double fade, bool expanding) {
        var alpha = (byte)(155 * fade);
        if (alpha <= 2) {
            return;
        }

        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 2.2);
        var height = Math.Min(bounds.Height, 120.0);
        var y0 = bounds.Top + 2;
        var y1 = expanding ? y0 + height * ease : y0 + height * (1.0 - ease);
        context.DrawLine(pen, new Point(bounds.Left + 1, y0), new Point(bounds.Left + 1, Math.Max(y0 + 4, y1)));
    }

}
