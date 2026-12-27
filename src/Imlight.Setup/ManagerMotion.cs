using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Imlight.Setup;

internal static class ManagerMotion {

    internal const string REDUCED_MOTION_FILE = "reduced-motion.txt";
    internal const string PAUSE_UNFOCUSED_FILE = "pause-background-unfocused.txt";
    /// <summary>Calm mode (Settings > Ahziael > Look): one switch for slower PCs, kept as this file in the install folder.</summary>
    internal const string CALM_MODE_FILE = "calm-mode.txt";

    internal static readonly TimeSpan MICRO = TimeSpan.FromMilliseconds(90);
    internal static readonly TimeSpan FAST = TimeSpan.FromMilliseconds(140);
    internal static readonly TimeSpan STANDARD = TimeSpan.FromMilliseconds(180);
    internal static readonly TimeSpan MODAL = TimeSpan.FromMilliseconds(160);
    internal static readonly TimeSpan DELIBERATE = TimeSpan.FromMilliseconds(260);
    internal static readonly TimeSpan ORBITAL = TimeSpan.FromMilliseconds(2800);

    internal static readonly Easing EASE_OUT = new CubicEaseOut();
    internal static readonly Easing EASE_IN = new CubicEaseIn();

    private static readonly ConditionalWeakTable<Control, CancellationTokenSource> s_active = new();
    private static bool s_userReducedMotion;
    private static bool s_pauseBackgroundUnfocused;
    private static bool s_calm;

    internal static event Action? Changed;

    internal static bool UserReducedMotion => s_userReducedMotion;
    internal static bool PauseBackgroundWhenUnfocused => s_pauseBackgroundUnfocused;

    internal static bool OsPrefersReducedMotion {
        get {
            if (!OperatingSystem.IsWindows()) {
                return false;
            }

            try {
                var animationsEnabled = true;
                if (SystemParametersInfo(0x1042, 0, ref animationsEnabled, 0)) {
                    return !animationsEnabled;
                }
            }
            catch (Exception) {
            }

            return false;
        }
    }

    /// <summary>
    /// Calm mode: the background is a still, plain colour (nothing drawn behind the pages), nothing moves or glows, and
    /// nothing is redrawn while Ahziael sits beside the game. For slower PCs.
    /// </summary>
    internal static bool Calm => s_calm;

    internal static bool IsReducedMotion => s_calm || s_userReducedMotion || OsPrefersReducedMotion;

    internal static void Load(string installFolder) {
        try {
            s_userReducedMotion = File.Exists(Path.Combine(installFolder, REDUCED_MOTION_FILE));
            s_pauseBackgroundUnfocused = File.Exists(Path.Combine(installFolder, PAUSE_UNFOCUSED_FILE));
            s_calm = File.Exists(Path.Combine(installFolder, CALM_MODE_FILE));
        }
        catch (Exception) {
            s_calm = false;
            s_userReducedMotion = false;
            s_pauseBackgroundUnfocused = false;
        }
    }

    internal static void SetUserReducedMotion(string installFolder, bool reduced) {
        s_userReducedMotion = reduced;
        var path = Path.Combine(installFolder, REDUCED_MOTION_FILE);
        try {
            if (reduced) {
                File.WriteAllText(path, "Delete this file to re-enable Ahziael interface motion.");
            }
            else if (File.Exists(path)) {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }

        Changed?.Invoke();
    }

    internal static void SetCalm(string installFolder, bool calm) {
        s_calm = calm;
        var path = Path.Combine(installFolder, CALM_MODE_FILE);
        try {
            if (calm) {
                File.WriteAllText(path, "Calm mode is on: Ahziael's background stays still and plain. Delete this file to turn it off.");
            }
            else if (File.Exists(path)) {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }

        Changed?.Invoke();
    }

    internal static void SetPauseBackgroundWhenUnfocused(string installFolder, bool pause) {
        s_pauseBackgroundUnfocused = pause;
        var path = Path.Combine(installFolder, PAUSE_UNFOCUSED_FILE);
        try {
            if (pause) {
                File.WriteAllText(path, "Delete this file to keep Ahziael's celestial background moving gently while unfocused.");
            }
            else if (File.Exists(path)) {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }

        Changed?.Invoke();
    }

    internal static void Cancel(Control control) {
        if (s_active.TryGetValue(control, out var existing)) {
            s_active.Remove(control);
            try {
                existing.Cancel();
            }
            catch (ObjectDisposedException) {
            }

            existing.Dispose();
        }
    }

    private static CancellationToken BeginToken(Control control) {
        Cancel(control);
        var cts = new CancellationTokenSource();
        s_active.Add(control, cts);
        return cts.Token;
    }

    internal static void AnimateEntrance(Control control, double offsetY = 6, TimeSpan? duration = null) {
        Cancel(control);
        if (IsReducedMotion) {
            control.Opacity = 1;
            control.RenderTransform = null;
            return;
        }

        var token = BeginToken(control);
        control.RenderTransform = new TranslateTransform(0, offsetY);
        control.Opacity = 0.72;
        var anim = new Animation {
            Duration = duration ?? STANDARD,
            Easing = EASE_OUT,
            FillMode = FillMode.Forward,
            Children = {
                new KeyFrame {
                    Cue = new Cue(0),
                    Setters = {
                        new Setter(Visual.OpacityProperty, 0.72),
                        new Setter(TranslateTransform.YProperty, offsetY),
                    },
                },
                new KeyFrame {
                    Cue = new Cue(1),
                    Setters = {
                        new Setter(Visual.OpacityProperty, 1.0),
                        new Setter(TranslateTransform.YProperty, 0.0),
                    },
                },
            },
        };
        _ = RunSettlingAsync(control, anim, token);
    }

    internal static void AnimateModalEntrance(Control panel, Control? dim = null) {
        Cancel(panel);
        if (dim is not null) {
            Cancel(dim);
        }

        if (IsReducedMotion) {
            panel.Opacity = 1;
            panel.RenderTransform = null;
            if (dim is not null) {
                dim.Opacity = 1;
            }

            return;
        }

        var panelToken = BeginToken(panel);
        panel.RenderTransformOrigin = RelativePoint.Center;
        panel.RenderTransform = new ScaleTransform(0.97, 0.97);
        var panelAnim = new Animation {
            Duration = MODAL,
            Easing = EASE_OUT,
            FillMode = FillMode.Forward,
            Children = {
                new KeyFrame {
                    Cue = new Cue(0),
                    Setters = {
                        new Setter(Visual.OpacityProperty, 0.0),
                        new Setter(ScaleTransform.ScaleXProperty, 0.97),
                        new Setter(ScaleTransform.ScaleYProperty, 0.97),
                    },
                },
                new KeyFrame {
                    Cue = new Cue(1),
                    Setters = {
                        new Setter(Visual.OpacityProperty, 1.0),
                        new Setter(ScaleTransform.ScaleXProperty, 1.0),
                        new Setter(ScaleTransform.ScaleYProperty, 1.0),
                    },
                },
            },
        };
        _ = RunSettlingAsync(panel, panelAnim, panelToken);

        if (dim is not null) {
            var dimToken = BeginToken(dim);
            var dimAnim = new Animation {
                Duration = FAST,
                Easing = EASE_OUT,
                FillMode = FillMode.Forward,
                Children = {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0.0) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1.0) } },
                },
            };
            _ = RunSettlingAsync(dim, dimAnim, dimToken);
        }
    }

    private static async System.Threading.Tasks.Task RunSettlingAsync(Control control, Animation anim, CancellationToken token) {
        try {
            await anim.RunAsync(control, token);
        }
        catch (OperationCanceledException) {
        }
        finally {
            if (!token.IsCancellationRequested) {
                control.Opacity = 1;
            }
        }
    }

    internal static OrbitalHandle AttachOrbitalRotation(Control target) => new(target);

    internal sealed class OrbitalHandle : IDisposable {
        private readonly Control _target;
        private CancellationTokenSource? _cts;
        private bool _active;

        internal OrbitalHandle(Control target) {
            _target = target;
            _target.RenderTransformOrigin = RelativePoint.Center;
            Changed += OnMotionChanged;
        }

        internal void SetActive(bool active) {
            _active = active;
            Update();
        }

        private void OnMotionChanged() => Dispatcher.UIThread.Post(Update);

        private void Update() {
            if (_active && !IsReducedMotion) {
                if (_cts is not null) {
                    return;
                }

                _cts = new CancellationTokenSource();
                _target.RenderTransform = new RotateTransform(0);
                var anim = new Animation {
                    Duration = ORBITAL,
                    IterationCount = IterationCount.Infinite,
                    Children = {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0.0) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360.0) } },
                    },
                };
                _ = anim.RunAsync(_target, _cts.Token);
            }
            else {
                Stop();
            }
        }

        private void Stop() {
            if (_cts is not null) {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            _target.RenderTransform = new RotateTransform(0);
        }

        public void Dispose() {
            Changed -= OnMotionChanged;
            Stop();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref bool pvParam, uint fWinIni);

}
