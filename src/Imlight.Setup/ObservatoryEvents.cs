using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Media;

namespace Imlight.Setup;

internal enum ObservatoryRealm {
    Home,
    Play,
    Quests,
    Progress,
    Database,
    Create,
    GameRules,
    Server,
    Help,
}

internal enum ObservatoryImpulseKind {
    PrimaryAction,
    StandardAction,
    DestructiveAction,
    SwitchOn,
    SwitchOff,
    SwitchIndeterminate,
    RealmShift,
    ChapterStep,
    SectionExpand,
    SectionCollapse,
    RowSelect,
    SearchFocus,
    SearchRelease,
    OperationStart,
    ServerReady,
    ServerStopped,
    Attention,
    InstallPhase,
    InstallTick,
}

internal readonly record struct ObservatoryImpulse(
    ObservatoryImpulseKind Kind,
    Point Origin,
    Rect Bounds,
    Color Accent,
    double CreatedAt,
    double Duration,
    double MaxRadius);

internal readonly record struct RealmSignature(
    double FocusX,
    double FocusY,
    Color Primary,
    Color Secondary,
    Color ArcTint,
    double SpeedScale,
    int MotifIndex);

internal sealed class ObservatoryEventBus {

    internal const int MAX_IMPULSES = 12;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ObservatoryImpulse[] _impulses = new ObservatoryImpulse[MAX_IMPULSES];
    private int _count;
    private double _testClockOffset;
    private bool _useManualClock;
    private double _manualSeconds;

    internal ObservatoryRealm CurrentRealm { get; private set; } = ObservatoryRealm.Home;
    internal ObservatoryRealm PreviousRealm { get; private set; } = ObservatoryRealm.Home;
    internal double RealmChangedAt { get; private set; } = -10.0;
    internal bool SearchApertureActive { get; private set; }
    internal double SearchApertureChangedAt { get; private set; } = -10.0;
    internal long TotalEmittedCount { get; private set; }

    internal event Action? Changed;

    internal double NowSeconds => _useManualClock ? _manualSeconds : _clock.Elapsed.TotalSeconds + _testClockOffset;

    internal void SetManualClockForTests(double seconds) {
        _useManualClock = true;
        _manualSeconds = seconds;
    }

    internal void AdvanceManualClockForTests(double deltaSeconds) {
        if (!_useManualClock) {
            _manualSeconds = _clock.Elapsed.TotalSeconds;
            _useManualClock = true;
        }

        _manualSeconds += Math.Max(0.0, deltaSeconds);
    }

    internal void ResetClockOffsetForTests(double offsetSeconds) {
        _useManualClock = false;
        _testClockOffset = offsetSeconds;
    }

    internal void SetRealm(ObservatoryRealm realm) {
        if (CurrentRealm == realm) {
            return;
        }

        PreviousRealm = CurrentRealm;
        CurrentRealm = realm;
        RealmChangedAt = NowSeconds;
        Emit(ObservatoryImpulseKind.RealmShift, new Rect(0, 0, 0, 0), GetSignature(realm).ArcTint);
    }

    internal void SetSearchAperture(bool active) {
        if (SearchApertureActive == active) {
            return;
        }

        SearchApertureActive = active;
        SearchApertureChangedAt = NowSeconds;
        Emit(active ? ObservatoryImpulseKind.SearchFocus : ObservatoryImpulseKind.SearchRelease, new Rect(0, 0, 0, 0));
    }

    internal void Emit(ObservatoryImpulseKind kind, Rect bounds, Color? colorOverride = null) {
        var now = NowSeconds;
        var origin = bounds.Width > 0 || bounds.Height > 0
            ? bounds.Center
            : new Point(0, 0);
        var (duration, radius, defaultColor) = SpecOf(kind, CurrentRealm);
        var impulse = new ObservatoryImpulse(
            kind,
            origin,
            bounds,
            colorOverride ?? defaultColor,
            now,
            duration,
            radius);

        PruneExpired(now);
        if (_count < MAX_IMPULSES) {
            _impulses[_count++] = impulse;
        }
        else {
            var oldestIdx = 0;
            var oldestTime = _impulses[0].CreatedAt;
            for (var i = 1; i < _count; i++) {
                if (_impulses[i].CreatedAt < oldestTime) {
                    oldestTime = _impulses[i].CreatedAt;
                    oldestIdx = i;
                }
            }

            _impulses[oldestIdx] = impulse;
        }

        TotalEmittedCount++;
        Changed?.Invoke();
    }

    internal int CopyActive(double now, Span<ObservatoryImpulse> dest) {
        PruneExpired(now);
        var n = Math.Min(_count, dest.Length);
        for (var i = 0; i < n; i++) {
            dest[i] = _impulses[i];
        }

        return n;
    }

    internal bool HasActiveImpulses(double now) {
        PruneExpired(now);
        return _count > 0;
    }

    internal void Clear() {
        _count = 0;
        Changed?.Invoke();
    }

    private void PruneExpired(double now) {
        var write = 0;
        for (var i = 0; i < _count; i++) {
            var imp = _impulses[i];
            if (now - imp.CreatedAt < imp.Duration) {
                _impulses[write++] = imp;
            }
        }

        _count = write;
    }

    internal static ObservatoryRealm RealmOf(string? groupOrTab) => groupOrTab switch {
        "Play" => ObservatoryRealm.Play,
        "Quests" => ObservatoryRealm.Quests,
        "Progress" => ObservatoryRealm.Progress,
        "Database" => ObservatoryRealm.Database,
        "Create" => ObservatoryRealm.Create,
        "Game Rules" => ObservatoryRealm.GameRules,
        "Server" => ObservatoryRealm.Server,
        "Help" => ObservatoryRealm.Help,
        _ => ObservatoryRealm.Home,
    };

    // In any look other than the Observatory one, each page's tint leans towards that look's colours (ManagerTheme.Tinted).
    internal static RealmSignature GetSignature(ObservatoryRealm realm) {
        var sig = RawSignature(realm);

        return sig with {
            Primary = ManagerTheme.Tinted(sig.Primary),
            Secondary = ManagerTheme.Tinted(sig.Secondary, second: true),
            ArcTint = ManagerTheme.Tinted(sig.ArcTint, second: true),
        };
    }

    private static RealmSignature RawSignature(ObservatoryRealm realm) => realm switch {
        ObservatoryRealm.Play => new RealmSignature(0.72, 0.34, Color.FromRgb(32, 148, 128), Color.FromRgb(212, 165, 72), ManagerTheme.JADE_LIGHT, 1.15, 1),
        ObservatoryRealm.Quests => new RealmSignature(0.68, 0.25, Color.FromRgb(186, 134, 52), Color.FromRgb(82, 92, 184), ManagerTheme.GOLD_LIGHT, 1.0, 2),
        ObservatoryRealm.Progress => new RealmSignature(0.78, 0.30, Color.FromRgb(208, 158, 62), Color.FromRgb(56, 168, 146), ManagerTheme.GOLD, 1.1, 3),
        ObservatoryRealm.Database => new RealmSignature(0.80, 0.23, Color.FromRgb(48, 118, 196), Color.FromRgb(74, 178, 196), Color.FromRgb(118, 196, 245), 0.92, 4),
        ObservatoryRealm.Create => new RealmSignature(0.70, 0.38, Color.FromRgb(196, 98, 62), Color.FromRgb(142, 96, 224), Color.FromRgb(236, 146, 104), 1.18, 5),
        ObservatoryRealm.GameRules => new RealmSignature(0.74, 0.26, Color.FromRgb(52, 156, 112), Color.FromRgb(196, 152, 66), Color.FromRgb(116, 214, 168), 1.0, 6),
        ObservatoryRealm.Server => new RealmSignature(0.78, 0.28, Color.FromRgb(46, 148, 138), Color.FromRgb(166, 126, 62), ManagerTheme.JADE, 1.05, 7),
        ObservatoryRealm.Help => new RealmSignature(0.66, 0.30, Color.FromRgb(56, 136, 178), Color.FromRgb(176, 152, 112), Color.FromRgb(148, 206, 232), 0.85, 8),
        _ => new RealmSignature(0.76, 0.28, Color.FromRgb(36, 112, 136), Color.FromRgb(198, 148, 64), ManagerTheme.GOLD_LIGHT, 1.0, 0),
    };

    private static (double Duration, double MaxRadius, Color DefaultColor) SpecOf(ObservatoryImpulseKind kind, ObservatoryRealm realm) {
        var sig = GetSignature(realm);
        return kind switch {
            ObservatoryImpulseKind.PrimaryAction => (0.58, 190.0, ManagerTheme.GOLD_LIGHT),
            ObservatoryImpulseKind.StandardAction => (0.38, 105.0, sig.ArcTint),
            ObservatoryImpulseKind.DestructiveAction => (0.42, 120.0, ManagerTheme.BAD),
            ObservatoryImpulseKind.SwitchOn => (0.42, 92.0, ManagerTheme.JADE_LIGHT),
            ObservatoryImpulseKind.SwitchOff => (0.34, 72.0, Color.FromRgb(126, 154, 188)),
            ObservatoryImpulseKind.SwitchIndeterminate => (0.32, 68.0, ManagerTheme.GOLD),
            ObservatoryImpulseKind.RealmShift => (0.62, 320.0, sig.ArcTint),
            ObservatoryImpulseKind.ChapterStep => (0.34, 140.0, ManagerTheme.GOLD_LIGHT),
            ObservatoryImpulseKind.SectionExpand => (0.36, 135.0, ManagerTheme.GOLD_LIGHT),
            ObservatoryImpulseKind.SectionCollapse => (0.28, 95.0, Color.FromRgb(138, 160, 192)),
            ObservatoryImpulseKind.RowSelect => (0.36, 84.0, sig.ArcTint),
            ObservatoryImpulseKind.SearchFocus => (0.36, 220.0, ManagerTheme.ACCENT_LIGHT),
            ObservatoryImpulseKind.SearchRelease => (0.28, 160.0, sig.ArcTint),
            ObservatoryImpulseKind.OperationStart => (0.68, 340.0, ManagerTheme.GOLD_LIGHT),
            ObservatoryImpulseKind.ServerReady => (0.76, 360.0, ManagerTheme.JADE_LIGHT),
            ObservatoryImpulseKind.ServerStopped => (0.54, 240.0, Color.FromRgb(132, 152, 184)),
            ObservatoryImpulseKind.Attention => (0.60, 220.0, ManagerTheme.WARN),
            ObservatoryImpulseKind.InstallPhase => (0.65, 300.0, ManagerTheme.GOLD_LIGHT),
            ObservatoryImpulseKind.InstallTick => (0.32, 90.0, ManagerTheme.JADE_LIGHT),
            _ => (0.36, 100.0, sig.ArcTint),
        };
    }

}
