using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Imlight.Setup;

internal enum BackdropMood {
    Stopped,
    Starting,
    Running,
}

internal sealed class AstralBackdropControl : Control {

    private const int ACTIVE_INTERVAL_MS = 33;
    private const int UNFOCUSED_INTERVAL_MS = 100;

    private readonly record struct StarSpec(double X, double Y, double Radius, double DriftX, double DriftY, double Phase, double Speed, int PaletteKind, double Depth);

    private static readonly StarSpec[] s_stars = BuildStars();
    private static readonly (int A, int B)[] s_constellation = [
        (1, 4), (4, 9), (9, 13), (2, 7), (7, 15), (12, 18), (18, 24),
        (5, 11), (11, 20), (20, 29), (16, 27), (27, 36), (22, 33), (33, 42),
    ];

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Stopwatch _renderClock = new();
    private ObservatoryEventBus? _bus;
    private Window? _window;
    private bool _movingEnabled = true;
    private bool _pauseWhenUnfocused;
    private bool _windowActive = true;
    private bool _windowMinimized;
    private bool _installerMode;
    private BackdropMood _mood = BackdropMood.Stopped;
    private double _elapsedSeconds;
    private double _lastStepSeconds;
    private double _chapterStepAngle;
    private double _targetChapterStepAngle;

    private readonly LinearGradientBrush _washBrush;
    private readonly GradientStop _washStop0;
    private readonly GradientStop _washStop1;
    private readonly GradientStop _washStop2;
    private readonly RadialGradientBrush _orreryGlowBrush;
    private readonly GradientStop _orreryStop0;
    private readonly RadialGradientBrush _lowerGlowBrush;
    private readonly GradientStop _lowerStop0;
    private readonly RadialGradientBrush _midDriftGlowBrush;
    private readonly GradientStop _midDriftStop0;

    private readonly SolidColorBrush _arcOuterBrush = new(Color.FromArgb(112, ManagerTheme.JADE_LIGHT.R, ManagerTheme.JADE_LIGHT.G, ManagerTheme.JADE_LIGHT.B));
    private readonly SolidColorBrush _arcMidBrush = new(Color.FromArgb(118, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _arcInnerBrush = new(Color.FromArgb(92, ManagerTheme.ACCENT_LIGHT.R, ManagerTheme.ACCENT_LIGHT.G, ManagerTheme.ACCENT_LIGHT.B));
    private readonly SolidColorBrush _arcLowerBrush = new(Color.FromArgb(72, ManagerTheme.GOLD.R, ManagerTheme.GOLD.G, ManagerTheme.GOLD.B));
    private readonly SolidColorBrush _tickBrush = new(Color.FromArgb(128, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _constellationBrush = new(Color.FromArgb(62, ManagerTheme.JADE_LIGHT.R, ManagerTheme.JADE_LIGHT.G, ManagerTheme.JADE_LIGHT.B));
    private readonly SolidColorBrush _motifBrush = new(Color.FromArgb(88, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _impulseBrush = new(Color.FromArgb(120, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _impulseFillBrush = new(Color.FromArgb(32, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _nodeGoldBrush = new(Color.FromArgb(215, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B));
    private readonly SolidColorBrush _nodeJadeBrush = new(Color.FromArgb(205, ManagerTheme.JADE_LIGHT.R, ManagerTheme.JADE_LIGHT.G, ManagerTheme.JADE_LIGHT.B));
    private readonly SolidColorBrush _nodeTintBrush = new(Color.FromArgb(195, ManagerTheme.ACCENT_LIGHT.R, ManagerTheme.ACCENT_LIGHT.G, ManagerTheme.ACCENT_LIGHT.B));

    private readonly Pen _arcPenOuter;
    private readonly Pen _arcPenMiddle;
    private readonly Pen _arcPenInner;
    private readonly Pen _arcPenLower;
    private readonly Pen _tickPen;
    private readonly Pen _constellationPen;
    private readonly Pen _motifPen;
    private readonly Pen _impulsePen;
    private readonly SolidColorBrush[] _starGoldPalette = BuildAlphaPalette(ManagerTheme.GOLD_LIGHT, 8, 52, 205);
    private readonly SolidColorBrush[] _starJadePalette = BuildAlphaPalette(ManagerTheme.JADE_LIGHT, 8, 48, 192);
    private readonly SolidColorBrush[] _starCoolPalette = BuildAlphaPalette(Color.FromRgb(226, 236, 250), 8, 42, 178);

    internal bool IsMotionActive => _timer.IsEnabled;
    internal int CurrentIntervalMs => (int)_timer.Interval.TotalMilliseconds;
    internal BackdropMood CurrentMood => _mood;
    internal ObservatoryRealm CurrentRealm => _bus?.CurrentRealm ?? ObservatoryRealm.Home;
    internal long TickCount { get; private set; }
    internal long RenderCount { get; private set; }
    internal double LastRenderMs { get; private set; }

    internal AstralBackdropControl() {
        IsHitTestVisible = false;

        _arcPenOuter = new Pen(_arcOuterBrush, 1.5);
        _arcPenMiddle = new Pen(_arcMidBrush, 1.3);
        _arcPenInner = new Pen(_arcInnerBrush, 1.15);
        _arcPenLower = new Pen(_arcLowerBrush, 1.1);
        _tickPen = new Pen(_tickBrush, 1.15);
        _constellationPen = new Pen(_constellationBrush, 0.95);
        _motifPen = new Pen(_motifBrush, 1.15);
        _impulsePen = new Pen(_impulseBrush, 1.8);

        _washStop0 = new GradientStop(Color.FromArgb(78, ManagerTheme.JADE_DARK.R, ManagerTheme.JADE_DARK.G, ManagerTheme.JADE_DARK.B), 0);
        _washStop1 = new GradientStop(Color.FromArgb(14, ManagerTheme.BACKGROUND.R, ManagerTheme.BACKGROUND.G, ManagerTheme.BACKGROUND.B), 0.50);
        _washStop2 = new GradientStop(Color.FromArgb(62, ManagerTheme.GOLD_DARK.R, ManagerTheme.GOLD_DARK.G, ManagerTheme.GOLD_DARK.B), 1);
        _washBrush = new LinearGradientBrush {
            StartPoint = new RelativePoint(0.0, 0.0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1.0, 1.0, RelativeUnit.Relative),
            GradientStops = { _washStop0, _washStop1, _washStop2 },
        };

        _orreryStop0 = new GradientStop(Color.FromArgb(88, ManagerTheme.JADE.R, ManagerTheme.JADE.G, ManagerTheme.JADE.B), 0);
        _orreryGlowBrush = new RadialGradientBrush {
            Center = new RelativePoint(0.76, 0.28, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.76, 0.28, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.54, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.54, RelativeUnit.Relative),
            GradientStops = {
                _orreryStop0,
                new GradientStop(Color.FromArgb(0, ManagerTheme.BACKGROUND.R, ManagerTheme.BACKGROUND.G, ManagerTheme.BACKGROUND.B), 1),
            },
        };

        _lowerStop0 = new GradientStop(Color.FromArgb(64, ManagerTheme.GOLD_DARK.R, ManagerTheme.GOLD_DARK.G, ManagerTheme.GOLD_DARK.B), 0);
        _lowerGlowBrush = new RadialGradientBrush {
            Center = new RelativePoint(0.14, 0.86, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.14, 0.86, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.46, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.46, RelativeUnit.Relative),
            GradientStops = {
                _lowerStop0,
                new GradientStop(Color.FromArgb(0, ManagerTheme.BACKGROUND.R, ManagerTheme.BACKGROUND.G, ManagerTheme.BACKGROUND.B), 1),
            },
        };

        _midDriftStop0 = new GradientStop(Color.FromArgb(54, ManagerTheme.ACCENT.R, ManagerTheme.ACCENT.G, ManagerTheme.ACCENT.B), 0);
        _midDriftGlowBrush = new RadialGradientBrush {
            Center = new RelativePoint(0.42, 0.56, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.42, 0.56, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.44, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.44, RelativeUnit.Relative),
            GradientStops = {
                _midDriftStop0,
                new GradientStop(Color.FromArgb(0, ManagerTheme.BACKGROUND.R, ManagerTheme.BACKGROUND.G, ManagerTheme.BACKGROUND.B), 1),
            },
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ACTIVE_INTERVAL_MS) };
        _timer.Tick += OnTick;
        ManagerMotion.Changed += OnMotionPreferenceChanged;
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    internal void AttachEventBus(ObservatoryEventBus bus, bool installerMode = false) {
        if (ReferenceEquals(_bus, bus)) {
            _installerMode = installerMode;
            return;
        }

        if (_bus is not null) {
            _bus.Changed -= OnBusChanged;
        }

        _bus = bus;
        _installerMode = installerMode;
        _bus.Changed += OnBusChanged;
        InvalidateVisual();
    }

    private void OnBusChanged() {
        if (_bus is not null) {
            Span<ObservatoryImpulse> active = stackalloc ObservatoryImpulse[ObservatoryEventBus.MAX_IMPULSES];
            var n = _bus.CopyActive(_bus.NowSeconds, active);
            for (var i = 0; i < n; i++) {
                if (active[i].Kind == ObservatoryImpulseKind.ChapterStep && (_bus.NowSeconds - active[i].CreatedAt) < 0.06) {
                    _targetChapterStepAngle += Math.PI / 12.0;
                }
            }
        }

        InvalidateVisual();
    }

    internal void SetServerMood(BackdropMood mood) {
        if (_mood == mood) {
            return;
        }

        _mood = mood;
        InvalidateVisual();
    }

    internal void SetMovingEnabled(bool enabled) {
        if (_movingEnabled == enabled) {
            return;
        }

        _movingEnabled = enabled;
        UpdateTimerState();
        InvalidateVisual();
    }

    internal void SetPauseWhenUnfocused(bool pause) {
        if (_pauseWhenUnfocused == pause) {
            return;
        }

        _pauseWhenUnfocused = pause;
        UpdateTimerState();
    }

    internal void SetWindowFocusStateForTests(bool active, bool minimized) {
        _windowActive = active;
        _windowMinimized = minimized;
        UpdateTimerState();
    }

    internal void StepForTests(double deltaSeconds) {
        var dt = Math.Max(0, deltaSeconds);
        _elapsedSeconds += dt;
        _bus?.AdvanceManualClockForTests(dt);
        _chapterStepAngle += (_targetChapterStepAngle - _chapterStepAngle) * Math.Min(1.0, dt * 8.0);
        TickCount++;
        InvalidateVisual();
    }

    internal void DisposeResources() {
        _timer.Stop();
        ManagerMotion.Changed -= OnMotionPreferenceChanged;
        if (_bus is not null) {
            _bus.Changed -= OnBusChanged;
            _bus = null;
        }

        DetachWindow();
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) {
        AttachWindow(TopLevel.GetTopLevel(this) as Window);
        UpdateTimerState();
        InvalidateVisual();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) {
        _timer.Stop();
        DetachWindow();
    }

    private void AttachWindow(Window? window) {
        if (ReferenceEquals(_window, window)) {
            return;
        }

        DetachWindow();
        _window = window;
        if (_window is null) {
            return;
        }

        _windowActive = _window.IsActive;
        _windowMinimized = _window.WindowState == WindowState.Minimized;
        _window.Activated += OnWindowActivated;
        _window.Deactivated += OnWindowDeactivated;
        _window.PropertyChanged += OnWindowPropertyChanged;
        _window.Closed += OnWindowClosed;
    }

    private void DetachWindow() {
        if (_window is null) {
            return;
        }

        _window.Activated -= OnWindowActivated;
        _window.Deactivated -= OnWindowDeactivated;
        _window.PropertyChanged -= OnWindowPropertyChanged;
        _window.Closed -= OnWindowClosed;
        _window = null;
    }

    private void OnWindowActivated(object? sender, EventArgs e) {
        _windowActive = true;
        UpdateTimerState();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) {
        _windowActive = false;
        UpdateTimerState();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e) {
        if (e.Property == Window.WindowStateProperty && _window is not null) {
            _windowMinimized = _window.WindowState == WindowState.Minimized;
            UpdateTimerState();
        }
        else if (e.Property == IsVisibleProperty) {
            UpdateTimerState();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e) => DisposeResources();

    private void OnMotionPreferenceChanged() => Dispatcher.UIThread.Post(() => {
        UpdateTimerState();
        InvalidateVisual();
    });

    private void UpdateTimerState() {
        var visible = IsVisible && (_window is null || _window.IsVisible);
        var shouldRun = _movingEnabled
            && !ManagerMotion.IsReducedMotion
            && visible
            && !_windowMinimized
            && (_windowActive || !_pauseWhenUnfocused);

        if (!shouldRun) {
            _timer.Stop();
            return;
        }

        var targetMs = _windowActive ? ACTIVE_INTERVAL_MS : UNFOCUSED_INTERVAL_MS;
        if ((int)_timer.Interval.TotalMilliseconds != targetMs) {
            _timer.Interval = TimeSpan.FromMilliseconds(targetMs);
        }

        if (!_timer.IsEnabled) {
            _lastStepSeconds = _clock.Elapsed.TotalSeconds;
            _timer.Start();
        }
    }

    private void OnTick(object? sender, EventArgs e) {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastStepSeconds, 0.0, 0.25);
        _lastStepSeconds = now;
        _elapsedSeconds += dt;
        _chapterStepAngle += (_targetChapterStepAngle - _chapterStepAngle) * Math.Min(1.0, dt * 8.0);
        TickCount++;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) {
        _renderClock.Restart();
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 1 || h <= 1) {
            return;
        }

        var animated = _movingEnabled && !ManagerMotion.IsReducedMotion;
        var t = animated ? _elapsedSeconds : 0.0;
        var nowBus = _bus?.NowSeconds ?? t;

        var curSig = ObservatoryEventBus.GetSignature(_bus?.CurrentRealm ?? ObservatoryRealm.Home);
        var prevSig = ObservatoryEventBus.GetSignature(_bus?.PreviousRealm ?? ObservatoryRealm.Home);
        var realmBlend = _bus is not null && animated
            ? EaseOutCubic(Math.Clamp((nowBus - _bus.RealmChangedAt) / 0.45, 0.0, 1.0))
            : 1.0;

        var primaryColor = LerpColor(prevSig.Primary, curSig.Primary, realmBlend);
        var secondaryColor = LerpColor(prevSig.Secondary, curSig.Secondary, realmBlend);
        var arcTint = LerpColor(prevSig.ArcTint, curSig.ArcTint, realmBlend);
        var focusX = Lerp(prevSig.FocusX, curSig.FocusX, realmBlend);
        var focusY = Lerp(prevSig.FocusY, curSig.FocusY, realmBlend);
        var speedScale = Lerp(prevSig.SpeedScale, curSig.SpeedScale, realmBlend);

        if (_mood == BackdropMood.Running) {
            primaryColor = LerpColor(primaryColor, ManagerTheme.JADE, 0.45);
            arcTint = LerpColor(arcTint, ManagerTheme.JADE_LIGHT, 0.35);
        }
        else if (_mood == BackdropMood.Starting) {
            secondaryColor = LerpColor(secondaryColor, ManagerTheme.GOLD, 0.55);
            speedScale *= 1.45;
        }

        if (_installerMode) {
            focusX = 0.50;
            focusY = 0.44;
        }

        var apertureT = _bus is not null && animated
            ? EaseOutCubic(Math.Clamp((nowBus - _bus.SearchApertureChangedAt) / 0.28, 0.0, 1.0))
            : 1.0;
        var apertureFactor = _bus?.SearchApertureActive == true ? apertureT : (1.0 - apertureT);
        focusX = Lerp(focusX, 0.50, apertureFactor * 0.42);
        focusY = Lerp(focusY, 0.46, apertureFactor * 0.42);

        var primaryAlpha = (byte)Math.Round((_mood == BackdropMood.Running ? 88 : 74) + 14 * Math.Sin(t * 0.32));
        var secondaryAlpha = (byte)Math.Round((_mood == BackdropMood.Starting ? 76 : 58) + 12 * Math.Cos(t * 0.25 + 0.7));
        _washStop0.Color = Color.FromArgb(primaryAlpha, primaryColor.R, primaryColor.G, primaryColor.B);
        _washStop2.Color = Color.FromArgb(secondaryAlpha, secondaryColor.R, secondaryColor.G, secondaryColor.B);
        context.FillRectangle(_washBrush, new Rect(0, 0, w, h));

        var glowX = focusX + 0.045 * Math.Sin(t * 0.24);
        var glowY = focusY + 0.040 * Math.Cos(t * 0.19);
        _orreryGlowBrush.Center = new RelativePoint(glowX, glowY, RelativeUnit.Relative);
        _orreryGlowBrush.GradientOrigin = new RelativePoint(glowX, glowY, RelativeUnit.Relative);
        _orreryStop0.Color = Color.FromArgb((byte)(animated ? 92 : 66), arcTint.R, arcTint.G, arcTint.B);
        context.FillRectangle(_orreryGlowBrush, new Rect(0, 0, w, h));

        var lowerX = 0.15 + 0.04 * Math.Cos(t * 0.17);
        var lowerY = 0.85 + 0.03 * Math.Sin(t * 0.21);
        _lowerGlowBrush.Center = new RelativePoint(lowerX, lowerY, RelativeUnit.Relative);
        _lowerGlowBrush.GradientOrigin = new RelativePoint(lowerX, lowerY, RelativeUnit.Relative);
        _lowerStop0.Color = Color.FromArgb((byte)(animated ? 66 : 48), secondaryColor.R, secondaryColor.G, secondaryColor.B);
        context.FillRectangle(_lowerGlowBrush, new Rect(0, 0, w, h));

        var midX = 0.42 + 0.11 * Math.Sin(t * 0.22 + 0.9);
        var midY = 0.54 + 0.09 * Math.Cos(t * 0.18 + 0.4);
        _midDriftGlowBrush.Center = new RelativePoint(midX, midY, RelativeUnit.Relative);
        _midDriftGlowBrush.GradientOrigin = new RelativePoint(midX, midY, RelativeUnit.Relative);
        _midDriftStop0.Color = Color.FromArgb((byte)(animated ? 56 : 38), primaryColor.R, primaryColor.G, primaryColor.B);
        context.FillRectangle(_midDriftGlowBrush, new Rect(0, 0, w, h));

        _arcOuterBrush.Color = Color.FromArgb(112, arcTint.R, arcTint.G, arcTint.B);
        _arcMidBrush.Color = Color.FromArgb(118, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B);
        _arcInnerBrush.Color = Color.FromArgb(92, primaryColor.R, primaryColor.G, primaryColor.B);
        _arcLowerBrush.Color = Color.FromArgb(72, secondaryColor.R, secondaryColor.G, secondaryColor.B);
        _tickBrush.Color = Color.FromArgb(128, ManagerTheme.GOLD_LIGHT.R, ManagerTheme.GOLD_LIGHT.G, ManagerTheme.GOLD_LIGHT.B);
        _constellationBrush.Color = Color.FromArgb(62, arcTint.R, arcTint.G, arcTint.B);
        _motifBrush.Color = Color.FromArgb(88, arcTint.R, arcTint.G, arcTint.B);
        _nodeTintBrush.Color = Color.FromArgb(200, arcTint.R, arcTint.G, arcTint.B);

        var cx = w * focusX;
        var cy = h * focusY;
        var apertureScale = 1.0 - 0.12 * apertureFactor;
        var baseR = Math.Min(w, h) * (_installerMode ? 0.42 : 0.44) * apertureScale;
        var outerR = Math.Max(150, baseR * 1.32);
        var midR = Math.Max(105, baseR * 0.94);
        var innerR = Math.Max(64, baseR * 0.56);

        var outerAngle = t * 0.055 * speedScale;
        var midAngle = -t * 0.038 * speedScale + 1.1 + _chapterStepAngle;
        var innerAngle = t * 0.082 * speedScale + 2.4;

        DrawArcRing(context, cx, cy, outerR, outerAngle, 2.55, _arcPenOuter);
        DrawArcRing(context, cx, cy, outerR, outerAngle + Math.PI, 1.75, _arcPenOuter);
        DrawArcRing(context, cx, cy, midR, midAngle, 2.95, _arcPenMiddle);
        DrawArcRing(context, cx, cy, midR, midAngle + Math.PI + 0.3, 1.25, _arcPenMiddle);
        DrawArcRing(context, cx, cy, innerR, innerAngle, 2.35, _arcPenInner);
        DrawArcRing(context, cx, cy, innerR, innerAngle + Math.PI, 1.15, _arcPenInner);

        DrawArcRing(context, w * 0.11, h * 0.91, Math.Max(135, baseR * 0.92), -0.85 + t * 0.028, 1.95, _arcPenLower);

        for (var i = 0; i < 24; i++) {
            var a = midAngle * 0.65 + i * (Math.PI / 12.0);
            var r0 = midR - 4;
            var r1 = midR + (i % 6 == 0 ? 11 : i % 3 == 0 ? 7 : 4);
            var cos = Math.Cos(a);
            var sin = Math.Sin(a);
            context.DrawLine(_tickPen, new Point(cx + cos * r0, cy + sin * r0), new Point(cx + cos * r1, cy + sin * r1));
        }

        DrawRealmMotif(context, curSig.MotifIndex, cx, cy, innerR, midR, outerR, t * speedScale, w, h);

        DrawOrbitingNode(context, cx, cy, midR, midAngle + 0.65, 3.2, _nodeGoldBrush, _arcPenMiddle);
        DrawOrbitingNode(context, cx, cy, outerR, outerAngle + 0.95, 2.9, _nodeJadeBrush, _arcPenOuter);
        DrawOrbitingNode(context, cx, cy, innerR, innerAngle + 1.85, 2.4, _nodeTintBrush, _arcPenInner);

        Span<ObservatoryImpulse> impulses = stackalloc ObservatoryImpulse[ObservatoryEventBus.MAX_IMPULSES];
        var impulseCount = _bus is not null && animated ? _bus.CopyActive(nowBus, impulses) : 0;

        Span<Point> positions = stackalloc Point[s_stars.Length];
        for (var i = 0; i < s_stars.Length; i++) {
            var star = s_stars[i];
            var nx = WrapUnit(star.X + star.DriftX * t * speedScale + (focusX - 0.76) * star.Depth * 0.18);
            var ny = WrapUnit(star.Y + star.DriftY * t * speedScale + (focusY - 0.28) * star.Depth * 0.18);
            var px = nx * w;
            var py = ny * h;

            for (var k = 0; k < impulseCount; k++) {
                var imp = impulses[k];
                if (imp.Origin.X <= 0 && imp.Origin.Y <= 0) {
                    continue;
                }

                var age = Math.Clamp((nowBus - imp.CreatedAt) / Math.Max(0.05, imp.Duration), 0.0, 1.0);
                var dx = px - imp.Origin.X;
                var dy = py - imp.Origin.Y;
                var distSq = dx * dx + dy * dy;
                var maxR = imp.MaxRadius * 1.1;
                if (distSq > 4.0 && distSq < maxR * maxR) {
                    var dist = Math.Sqrt(distSq);
                    var push = (1.0 - dist / maxR) * (1.0 - age) * 9.0;
                    if (imp.Kind is ObservatoryImpulseKind.DestructiveAction or ObservatoryImpulseKind.SwitchOff) {
                        push = -push * 0.7;
                    }

                    px += (dx / dist) * push;
                    py += (dy / dist) * push;
                }
            }

            positions[i] = new Point(px, py);

            var twinkle = 0.5 + 0.5 * Math.Sin(t * star.Speed + star.Phase);
            var palette = star.PaletteKind switch {
                0 => _starGoldPalette,
                1 => _starJadePalette,
                _ => _starCoolPalette,
            };
            var idx = Math.Clamp((int)Math.Round(twinkle * (palette.Length - 1)), 0, palette.Length - 1);
            context.DrawEllipse(palette[idx], null, positions[i], star.Radius, star.Radius);
        }

        foreach (var (a, b) in s_constellation) {
            if (a >= positions.Length || b >= positions.Length) {
                continue;
            }

            var pa = positions[a];
            var pb = positions[b];
            var dx = pa.X - pb.X;
            var dy = pa.Y - pb.Y;
            if (dx * dx + dy * dy < (w * 0.34) * (w * 0.34)) {
                context.DrawLine(_constellationPen, pa, pb);
            }
        }

        if (impulseCount > 0) {
            RenderImpulses(context, impulses[..impulseCount], nowBus, w, h, cx, cy, outerR, positions);
        }

        _renderClock.Stop();
        RenderCount++;
        LastRenderMs = _renderClock.Elapsed.TotalMilliseconds;
    }

    private void DrawRealmMotif(DrawingContext context, int motif, double cx, double cy, double innerR, double midR, double outerR, double t, double w, double h) {
        switch (motif) {
            case 1:
                for (var i = 0; i < 6; i++) {
                    var a = t * 0.04 + i * (Math.PI / 3.0);
                    var p0 = new Point(cx + Math.Cos(a) * (innerR * 0.72), cy + Math.Sin(a) * (innerR * 0.72));
                    var p1 = new Point(cx + Math.Cos(a) * (outerR * 0.88), cy + Math.Sin(a) * (outerR * 0.88));
                    context.DrawLine(_motifPen, p0, p1);
                }
                break;
            case 2:
                for (var i = 0; i < 8; i++) {
                    var a = t * 0.025 + i * (Math.PI / 4.0);
                    var len = i % 2 == 0 ? midR * 0.92 : innerR * 0.85;
                    context.DrawLine(_motifPen, new Point(cx, cy), new Point(cx + Math.Cos(a) * len, cy + Math.Sin(a) * len));
                }
                break;
            case 3:
                for (var i = 1; i <= 4; i++) {
                    DrawArcRing(context, cx, cy + 28, innerR * 0.45 * i, Math.PI + 0.35 + t * 0.02 * i, Math.PI - 0.7, _motifPen);
                }
                break;
            case 4:
                for (var i = 1; i <= 3; i++) {
                    var x = w * (0.22 * i);
                    context.DrawLine(_constellationPen, new Point(x, 0), new Point(x + 28 * Math.Sin(t * 0.15 + i), h));
                }
                DrawArcRing(context, cx, cy, outerR * 1.18, -0.4 + t * 0.02, 2.2, _motifPen);
                break;
            case 5:
                DrawPolygon(context, cx, cy, innerR * 0.88, 6, t * 0.06, _motifPen);
                DrawPolygon(context, cx, cy, midR * 0.72, 3, -t * 0.045, _motifPen);
                break;
            case 6:
                DrawPolygon(context, cx, cy, midR * 0.82, 8, t * 0.03, _motifPen);
                break;
            case 7:
                var pulseR = innerR * (0.65 + 0.08 * Math.Sin(t * 1.4));
                DrawArcRing(context, cx, cy, pulseR, 0, Math.PI * 2.0, _motifPen);
                break;
            case 8:
                DrawArcRing(context, cx, cy, innerR * 0.75, 0, Math.PI * 2.0, _motifPen);
                DrawArcRing(context, cx, cy, midR * 1.06, 0.5 + t * 0.02, 4.8, _motifPen);
                break;
            default:
                DrawPolygon(context, cx, cy, innerR * 0.76, 4, t * 0.035 + Math.PI / 4.0, _motifPen);
                break;
        }
    }

    private void RenderImpulses(DrawingContext context, ReadOnlySpan<ObservatoryImpulse> impulses, double now, double w, double h, double cx, double cy, double outerR, ReadOnlySpan<Point> stars) {
        for (var i = 0; i < impulses.Length; i++) {
            var imp = impulses[i];
            var progress = Math.Clamp((now - imp.CreatedAt) / Math.Max(0.05, imp.Duration), 0.0, 1.0);
            var ease = EaseOutCubic(progress);
            var fade = 1.0 - progress;

            switch (imp.Kind) {
                case ObservatoryImpulseKind.PrimaryAction: {
                    var r = 16.0 + ease * imp.MaxRadius;
                    var alpha = (byte)(172 * fade);
                    _impulseBrush.Color = Color.FromArgb(alpha, imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 2.0;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r, 0, Math.PI * 2.0, _impulsePen);
                    for (var c = 0; c < 4; c++) {
                        var ca = ease * 0.45 + c * (Math.PI * 0.5);
                        var cos = Math.Cos(ca);
                        var sin = Math.Sin(ca);
                        context.DrawLine(_impulsePen,
                            new Point(imp.Origin.X + cos * (r - 5), imp.Origin.Y + sin * (r - 5)),
                            new Point(imp.Origin.X + cos * (r + 7), imp.Origin.Y + sin * (r + 7)));
                    }
                    _impulseBrush.Color = Color.FromArgb((byte)(118 * fade), ManagerTheme.GOLD.R, ManagerTheme.GOLD.G, ManagerTheme.GOLD.B);
                    _impulsePen.Thickness = 1.25;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r * 0.68, ease * 1.4, Math.PI * 1.5, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.StandardAction: {
                    var r = 12.0 + ease * imp.MaxRadius;
                    _impulseBrush.Color = Color.FromArgb((byte)(125 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.5;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r, 0, Math.PI * 2.0, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.DestructiveAction: {
                    var r = Math.Max(10.0, imp.MaxRadius * (1.0 - ease * 0.85));
                    _impulseBrush.Color = Color.FromArgb((byte)(145 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.8;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r, 0, Math.PI * 2.0, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.SwitchOn: {
                    var r = 10.0 + ease * imp.MaxRadius;
                    _impulseBrush.Color = Color.FromArgb((byte)(148 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.7;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r, -0.4 + ease * 0.8, Math.PI * 1.65, _impulsePen);
                    _impulseFillBrush.Color = Color.FromArgb((byte)(38 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    context.DrawEllipse(_impulseFillBrush, null, imp.Origin, r * 0.55, r * 0.55);
                    break;
                }
                case ObservatoryImpulseKind.SwitchOff: {
                    var r = Math.Max(8.0, imp.MaxRadius * (1.0 - ease * 0.82));
                    _impulseBrush.Color = Color.FromArgb((byte)(118 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.4;
                    DrawArcRing(context, imp.Origin.X, imp.Origin.Y, r, 0, Math.PI * 2.0, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.RealmShift:
                case ObservatoryImpulseKind.InstallPhase: {
                    var sweepX = w * ease;
                    _impulseBrush.Color = Color.FromArgb((byte)(115 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 2.0;
                    context.DrawLine(_impulsePen, new Point(sweepX, 0), new Point(sweepX - 42, h));
                    var ringR = outerR * (0.45 + 0.72 * ease);
                    _impulsePen.Thickness = 1.6;
                    DrawArcRing(context, cx, cy, ringR, 0, Math.PI * 2.0, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.OperationStart:
                case ObservatoryImpulseKind.ServerReady:
                case ObservatoryImpulseKind.ServerStopped:
                case ObservatoryImpulseKind.Attention: {
                    var ringR = 40.0 + ease * Math.Max(w, h) * 0.42;
                    _impulseBrush.Color = Color.FromArgb((byte)(130 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.8;
                    DrawArcRing(context, cx, cy, ringR, 0, Math.PI * 2.0, _impulsePen);
                    break;
                }
                case ObservatoryImpulseKind.SectionExpand:
                case ObservatoryImpulseKind.SectionCollapse: {
                    if (imp.Bounds.Width > 4) {
                        var alpha = (byte)(42 * fade);
                        _impulseFillBrush.Color = Color.FromArgb(alpha, imp.Accent.R, imp.Accent.G, imp.Accent.B);
                        var grow = imp.Kind == ObservatoryImpulseKind.SectionExpand ? ease * 14.0 : (1.0 - ease) * 10.0;
                        context.FillRectangle(_impulseFillBrush, imp.Bounds.Inflate(grow));
                    }
                    break;
                }
                case ObservatoryImpulseKind.RowSelect: {
                    if (stars.Length > 0 && imp.Bounds.Width > 4) {
                        var anchor = new Point(imp.Bounds.Left, imp.Bounds.Center.Y);
                        var nearest = stars[0];
                        var bestDist = double.MaxValue;
                        for (var s = 0; s < stars.Length; s++) {
                            var dx = stars[s].X - anchor.X;
                            var dy = stars[s].Y - anchor.Y;
                            var d = dx * dx + dy * dy;
                            if (d < bestDist) {
                                bestDist = d;
                                nearest = stars[s];
                            }
                        }

                        _impulseBrush.Color = Color.FromArgb((byte)(120 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                        _impulsePen.Thickness = 1.1;
                        context.DrawLine(_impulsePen, nearest, anchor);
                    }
                    break;
                }
                case ObservatoryImpulseKind.InstallTick: {
                    var r = 24.0 + ease * imp.MaxRadius;
                    _impulseBrush.Color = Color.FromArgb((byte)(105 * fade), imp.Accent.R, imp.Accent.G, imp.Accent.B);
                    _impulsePen.Thickness = 1.3;
                    DrawArcRing(context, cx, cy, r, ease * 2.0, Math.PI * 1.2, _impulsePen);
                    break;
                }
            }
        }
    }

    private static void DrawOrbitingNode(DrawingContext context, double cx, double cy, double r, double angle, double radius, IBrush nodeBrush, Pen trailPen) {
        DrawArcRing(context, cx, cy, r, angle - 0.28, 0.28, trailPen);
        context.DrawEllipse(nodeBrush, null, new Point(cx + Math.Cos(angle) * r, cy + Math.Sin(angle) * r), radius, radius);
    }

    private static void DrawPolygon(DrawingContext context, double cx, double cy, double r, int sides, double startAngle, Pen pen) {
        var step = (Math.PI * 2.0) / sides;
        var prev = new Point(cx + Math.Cos(startAngle) * r, cy + Math.Sin(startAngle) * r);
        for (var i = 1; i <= sides; i++) {
            var a = startAngle + i * step;
            var next = new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
            context.DrawLine(pen, prev, next);
            prev = next;
        }
    }

    private static void DrawArcRing(DrawingContext context, double cx, double cy, double radius, double startRad, double sweepRad, Pen pen) {
        const int segments = 48;
        var prev = new Point(cx + Math.Cos(startRad) * radius, cy + Math.Sin(startRad) * radius);
        for (var i = 1; i <= segments; i++) {
            var a = startRad + sweepRad * (i / (double)segments);
            var next = new Point(cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius);
            context.DrawLine(pen, prev, next);
            prev = next;
        }
    }

    private static double EaseOutCubic(double x) => 1.0 - Math.Pow(1.0 - x, 3.0);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Color LerpColor(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));

    private static double WrapUnit(double v) {
        var m = v % 1.0;
        return m < 0 ? m + 1.0 : m;
    }

    private static SolidColorBrush[] BuildAlphaPalette(Color baseColor, int steps, byte minAlpha, byte maxAlpha) {
        var result = new SolidColorBrush[steps];
        for (var i = 0; i < steps; i++) {
            var frac = i / (double)(steps - 1);
            var alpha = (byte)Math.Round(minAlpha + (maxAlpha - minAlpha) * frac);
            result[i] = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        }

        return result;
    }

    private static StarSpec[] BuildStars() {
        var rng = new Random(20261226);
        var stars = new StarSpec[48];
        for (var i = 0; i < stars.Length; i++) {
            var depth = 0.4 + rng.NextDouble() * 0.9;
            stars[i] = new StarSpec(
                X: rng.NextDouble(),
                Y: rng.NextDouble(),
                Radius: 1.05 + rng.NextDouble() * 1.45,
                DriftX: (rng.NextDouble() - 0.35) * 0.0085 * depth,
                DriftY: (rng.NextDouble() - 0.5) * 0.0062 * depth,
                Phase: rng.NextDouble() * Math.PI * 2.0,
                Speed: 0.75 + rng.NextDouble() * 1.15,
                PaletteKind: i % 3,
                Depth: depth);
        }

        return stars;
    }

}
