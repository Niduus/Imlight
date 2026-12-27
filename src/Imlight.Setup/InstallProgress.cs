/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 *
 * ========================================================================
 * INSTALL PROGRESS
 * ========================================================================
 *
 * PURPOSE: Show the apply process while the manager is being replaced.
 * USAGE EXAMPLE: The manager starts --apply-update with --wait-pid.
 * NOTE: Presentation must not stop installation if the window cannot open.
 * TODO:
 *
 * Created by: Toontown Super with Codex (GPT-6)
 * Version: KALI 1.0
 * Last Updated: 12/26/2026
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Imlight.Setup;

/// <summary>A separate window owned by the apply process, never by the manager being replaced.</summary>
internal sealed class InstallProgress : IDisposable {
    private static readonly object s_gate = new();
    private static readonly Stopwatch s_elapsed = new();
    private static List<string> s_history = [];
    private static string s_phase = "Preparing", s_detail = "Starting the update.", s_warning = "";
    private static int s_backup, s_backupChecked, s_kept, s_unchanged, s_copied;
    private static bool s_enabled, s_finished, s_success;
    private static int s_lastPublished;
    private static TimeSpan s_lastPublishedAt, s_senderElapsed;
    private static bool s_hasPublished, s_receiver, s_emitWire;
    private readonly Thread _thread;

    private InstallProgress(string installFolder) {
        lock (s_gate) {
            Begin(false);
            s_emitWire = false; // The standalone view reads state directly.
        }
        _thread = new Thread(() => {
            try {
                ManagerMotion.Load(installFolder);
                AppBuilder.Configure<InstallProgressApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime([]);
            }
            catch (Exception) {
                // A presentation failure must never interrupt or cancel installation.
            }
        }) { IsBackground = true, Name = "Install progress" };
        if (OperatingSystem.IsWindows()) {
            _thread.SetApartmentState(ApartmentState.STA);
        }
        _thread.Start();
    }

    internal static void BeginPublisher() { lock (s_gate) Begin(false); }
    internal static void BeginReceiver() { lock (s_gate) Begin(true); }
    private static void Begin(bool receiver) {
        s_enabled = true; s_receiver = receiver; s_emitWire = !receiver; s_finished = false; s_success = false; s_phase = "Preparing";
        s_detail = receiver ? "Waiting for installer progress." : "Starting the update."; s_warning = ""; s_history.Clear();
        s_backup = s_backupChecked = s_kept = s_unchanged = s_copied = s_lastPublished = 0;
        s_lastPublishedAt = s_senderElapsed = TimeSpan.Zero; s_hasPublished = false; s_elapsed.Restart();
    }
    internal static void BeginEmbedded() => BeginPublisher();

    internal static InstallProgress? Start(string installFolder) {
        try {
            return new(installFolder);
        }
        catch (Exception) {
            lock (s_gate) s_enabled = false;
            return null;
        }
    }

    internal static void Report(string phase, string detail) {
        lock (s_gate) {
            if (!s_enabled || s_receiver) return;
            if (phase != s_phase && s_history.LastOrDefault() != s_phase) s_history.Add(s_phase);
            s_phase = phase;
            s_detail = detail;
            PublishLocked(true);
        }
    }

    internal static void BackupCount(int count) { lock (s_gate) { if (s_enabled && !s_receiver) { s_backup = count; PublishLocked(false); } } }
    internal static void BackupChecked() { lock (s_gate) { if (s_enabled && !s_receiver) { s_backupChecked++; PublishLocked(false); } } }
    internal static void CountKept() { lock (s_gate) { if (s_enabled && !s_receiver) { s_kept++; PublishLocked(false); } } }
    internal static void CountUnchanged() { lock (s_gate) { if (s_enabled && !s_receiver) { s_unchanged++; PublishLocked(false); } } }
    internal static void CountCopied() { lock (s_gate) { if (s_enabled && !s_receiver) { s_copied++; PublishLocked(false); } } }
    private static void PublishLocked(bool force) {
        if (!s_emitWire) return;
        var work = s_backupChecked + s_backup + s_kept + s_unchanged + s_copied;
        var now = s_elapsed.Elapsed;
        if (!force && s_hasPublished && now - s_lastPublishedAt < TimeSpan.FromMilliseconds(200)) return;
        s_lastPublished = work;
        s_lastPublishedAt = now; s_hasPublished = true;
        try {
            var payload = JsonSerializer.Serialize(new Snapshot(s_phase, s_detail, s_warning, string.Join("  ·  ", s_history), s_backup, s_backupChecked, s_kept, s_unchanged, s_copied, now, s_finished, s_success));
            Console.WriteLine("@@AHZIAEL_PROGRESS|" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)));
        }
        catch (Exception) { /* Losing the progress reader must never interrupt installation. */ }
    }
    internal static bool TryApplyWire(string? line) {
        if (line is null || line.Length > 8192 || !line.StartsWith("@@AHZIAEL_PROGRESS|", StringComparison.Ordinal)) return false;
        try {
            var incoming = JsonSerializer.Deserialize<Snapshot>(Convert.FromBase64String(line[19..]));
            if (incoming is null || incoming.Phase is null || incoming.Detail is null || incoming.Warning is null || incoming.History is null
                || !new[] { "Preparing", "Recovery", "Backup", "Read file history", "Compare and copy", "History and settings", "Cleanup", "Finishing", "Update finished", "Installation needs attention", "Update waiting for restart", "Update installed; manager reopening" }.Contains(incoming.Phase)
                || incoming.Detail.Length > 1000 || incoming.Warning.Length > 2000 || incoming.History.Length > 2000 || incoming.Backup < 0 || incoming.BackupChecked < 0 || incoming.Kept < 0 || incoming.Unchanged < 0 || incoming.Copied < 0 || incoming.Elapsed < TimeSpan.Zero
                || incoming.Success && !incoming.Finished
                || incoming.Finished && incoming.Success && incoming.Phase is not ("Update finished" or "Update installed; manager reopening" or "Update waiting for restart")
                || incoming.Finished && !incoming.Success && incoming.Phase != "Installation needs attention"
                || !incoming.Finished && incoming.Phase is "Update finished" or "Update installed; manager reopening" or "Update waiting for restart" or "Installation needs attention") return false;
            lock (s_gate) {
                if (!s_enabled || !s_receiver || s_finished || incoming.Elapsed < s_senderElapsed || incoming.Backup < s_backup || incoming.BackupChecked < s_backupChecked || incoming.Kept < s_kept || incoming.Unchanged < s_unchanged || incoming.Copied < s_copied) return false;
                s_phase=incoming.Phase; s_detail=incoming.Detail; s_warning=incoming.Warning; s_history=incoming.History.Split("  ·  ", StringSplitOptions.RemoveEmptyEntries).ToList(); s_backup=incoming.Backup; s_backupChecked=incoming.BackupChecked; s_kept=incoming.Kept; s_unchanged=incoming.Unchanged; s_copied=incoming.Copied; s_senderElapsed=incoming.Elapsed; s_elapsed.Restart();
                if (incoming.Finished) { s_finished=true; s_success=incoming.Success; s_elapsed.Stop(); }
            }
            return true;
        } catch (Exception) { return false; }
    }
    internal static void Warning(string message) { lock (s_gate) { if (s_enabled && !s_receiver && message is not null) { s_warning = string.IsNullOrEmpty(s_warning) ? message : s_warning + "\n" + message; PublishLocked(true); } } }
    internal static void CompleteReceiver(bool success, string detail, string? phase = null) {
        lock (s_gate) {
            if (!s_enabled || !s_receiver) return;
            if (s_finished && s_success == success) return;
            if (s_history.LastOrDefault() != s_phase) s_history.Add(s_phase);
            if (!s_finished) s_senderElapsed += s_elapsed.Elapsed;
            s_finished = true; s_success = success; s_phase = phase ?? (success ? "Update finished" : "Installation needs attention");
            s_detail = detail; s_elapsed.Stop();
        }
    }

    internal static void Finish(bool success, string detail, string? phase = null) {
        lock (s_gate) {
            if (!s_enabled || s_receiver) return;
            if (s_history.LastOrDefault() != s_phase) s_history.Add(s_phase);
            s_finished = true;
            s_success = success;
            s_phase = phase ?? (success ? "Update finished" : "Installation needs attention");
            s_detail = detail;
            s_elapsed.Stop();
            PublishLocked(true);
        }
    }

    internal static void EndReceiver() {
        lock (s_gate) {
            if (s_receiver) { s_enabled = false; s_emitWire = false; s_elapsed.Stop(); }
        }
    }

    internal sealed record Snapshot(string Phase, string Detail, string Warning, string History, int Backup, int BackupChecked, int Kept, int Unchanged, int Copied, TimeSpan Elapsed, bool Finished, bool Success);
    internal static Snapshot Read() {
        lock (s_gate) return new(s_phase, s_detail, s_warning, string.Join("  ·  ", s_history), s_backup, s_backupChecked, s_kept, s_unchanged, s_copied, s_receiver ? s_senderElapsed + (s_finished ? TimeSpan.Zero : s_elapsed.Elapsed) : s_elapsed.Elapsed, s_finished, s_success);
    }

    public void Dispose() {
        // If an unexpected exception escaped, allow the window to explain that installation stopped.
        if (!Read().Finished) Finish(false, "The update stopped unexpectedly. Check setup-log.txt before trying again.");
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(10)); // Presentation cannot hold an installer open indefinitely.
        lock (s_gate) s_enabled = false;
    }
}

internal sealed class InstallProgressApp : Application {
    public override void Initialize() {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new InstallProgressWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class InstallProgressControl : UserControl {
    private readonly TextBlock _phase = new() { Text = "Preparing", FontFamily = ManagerTheme.SERIF, FontSize = 23, FontWeight = FontWeight.SemiBold, Foreground = ManagerTheme.TEXT_BRUSH, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detail = Text("Starting the update.", 14);
    private readonly TextBlock _elapsed = new() { Text = "Elapsed  0:00", FontSize = 12.5, FontFamily = ManagerTheme.MONO, Foreground = ManagerTheme.MUTED_BRUSH };
    private readonly Grid _metrics = new();
    private readonly StackPanel _steps = new() { Spacing = 8 };
    private readonly ScrollViewer _stepsScroll;
    private readonly TextBlock _history = Text("", 12);
    private readonly TextBlock _warning = Text("", 13);
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, Height = 5 };
    private readonly Button _done = new() { Content = "Close", Classes = { "ui", "accent" }, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 104 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Border _card;
    private readonly StackPanel _cardStack;
    private readonly StackPanel _body;
    private readonly TextBlock _footnote;
    private bool _compact;
    private SnapshotViewKey? _lastVisual;
    private sealed record SnapshotViewKey(string Phase, string History, int Backup, int Checked, int Kept, int Unchanged, int Copied, bool Finished, bool Success, bool Compact);
    private readonly TextBlock _statusPillText = new() { Text = "Updating", FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _statusPill;
    private ManagerMotion.OrbitalHandle? _orbital;
    private readonly ObservatoryEventBus _observatoryBus = new();
    private readonly AstralBackdropControl _installerBackdrop = new();
    private string? _lastPhase;
    private long _lastWorkTotal;

    internal InstallProgressControl() {
        _installerBackdrop.AttachEventBus(_observatoryBus, installerMode: true);
        _installerBackdrop.SetServerMood(BackdropMood.Starting);
        _installerBackdrop.SetPauseWhenUnfocused(ManagerMotion.PauseBackgroundWhenUnfocused);
        var brand = ManagerTheme.BrandLockup(Edition.NAME, "Update installer", emblemSize: 36, wordHeight: 17, onOrbitalRing: ring => _orbital = ManagerMotion.AttachOrbitalRotation(ring));
        _statusPill = new Border {
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_PILL),
            Padding = new Thickness(10, 4),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _statusPillText,
        };
        _detail.Foreground = ManagerTheme.Brush(ManagerTheme.TEXT_SOFT);
        _history.Foreground = ManagerTheme.MUTED_BRUSH;
        _warning.Foreground = ManagerTheme.Brush(ManagerTheme.WARN);
        AutomationProperties.SetLiveSetting(_phase, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_warning, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_bar, "Installation in progress; total work is unknown");
        AutomationProperties.SetName(_done, "Close installation progress");
        _done.Click += (_, _) => {
            if (TopLevel.GetTopLevel(this) is InstallProgressWindow window && InstallProgress.Read().Finished) window.Close();
        };

        var headerRow = new DockPanel {
            Children = {
                WithDock(_elapsed, Dock.Right),
                _statusPill,
            },
        };
        _elapsed.VerticalAlignment = VerticalAlignment.Center;

        _stepsScroll = new ScrollViewer {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel { Spacing = 6, Children = { _steps, _history } },
        };
        var metricsLedger = new Border {
            Background = ManagerTheme.Brush(ManagerTheme.FIELD, 210),
            BorderBrush = ManagerTheme.LINE_BRUSH,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL),
            Padding = new Thickness(10, 8),
            Child = _metrics,
        };
        _cardStack = new StackPanel { Spacing = 14, Children = { headerRow, _phase, _detail, _bar, _warning, metricsLedger, _stepsScroll, _done } };
        var topAccentRule = new Border {
            Height = 2,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = {
                    new GradientStop(ManagerTheme.GOLD, 0),
                    new GradientStop(ManagerTheme.JADE, 0.55),
                    new GradientStop(Color.FromArgb(0, ManagerTheme.JADE.R, ManagerTheme.JADE.G, ManagerTheme.JADE.B), 1),
                },
            },
        };
        _card = new Border {
            MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = ManagerTheme.FOLIO_BRUSH, BorderBrush = ManagerTheme.Brush(ManagerTheme.LINE_STRONG), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS), Padding = new Thickness(24),
            ClipToBounds = true,
            Child = new StackPanel { Spacing = 12, Children = { topAccentRule, _cardStack } },
        };
        _footnote = Text("Your settings and custom files are kept according to your update settings.", 12.5);
        _footnote.Foreground = ManagerTheme.MUTED_BRUSH;
        _body = new StackPanel {
            Spacing = 18, MaxWidth = 740, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Center,
            Children = { brand, ManagerTheme.BrandStarRule(13), _card, _footnote },
        };
        var grid = new Grid { Background = ManagerTheme.BACKGROUND_BRUSH };
        grid.Children.Add(_installerBackdrop);
        grid.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = grid;
        SizeChanged += (_, e) => ApplyCompactLayout(e.NewSize.Width, e.NewSize.Height);
        _timer.Tick += (_, _) => Refresh();
        DetachedFromVisualTree += (_, _) => {
            _timer.Stop();
            ManagerMotion.Cancel(_phase);
            _orbital?.Dispose();
            _orbital = null;
            _installerBackdrop.DisposeResources();
        };
        AttachedToVisualTree += (_, _) => {
            Refresh();
            if (!InstallProgress.Read().Finished) _timer.Start();
            ApplyCompactLayout(Bounds.Width, Bounds.Height);
        };
        Refresh();
    }

    private void ApplyCompactLayout(double width, double height) {
        var compact = (width > 0 && width < 580) || (height > 0 && height < 480);
        if (compact == _compact && _lastVisual is not null) {
            return;
        }

        _compact = compact;
        _body.Margin = compact ? new Thickness(12, 6) : new Thickness(24);
        _body.Spacing = compact ? 6 : 18;
        _body.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Center;
        _card.Padding = compact ? new Thickness(14, 8) : new Thickness(24);
        _cardStack.Spacing = compact ? 5 : 14;
        _phase.FontSize = compact ? 18 : 23;
        _detail.FontSize = compact ? 12.5 : 14;
        _steps.Spacing = compact ? 4 : 8;
        _stepsScroll.MaxHeight = compact ? 80 : double.PositiveInfinity;
        _footnote.IsVisible = !compact;
        Refresh();
    }
    private static T WithDock<T>(T control, Dock dock) where T : Control {
        DockPanel.SetDock(control, dock);
        return control;
    }
    private static TextBlock Text(string text, double size, FontWeight weight = default) => new() {
        Text = text, FontSize = size, FontWeight = weight == default ? FontWeight.Normal : weight,
        Foreground = ManagerTheme.TEXT_BRUSH, TextWrapping = TextWrapping.Wrap,
    };
    internal void ApplyWireEvent(string wire) => InstallProgress.TryApplyWire(wire);

    private void Refresh() {
        var state = InstallProgress.Read();
        if (_lastPhase != state.Phase) {
            _lastPhase = state.Phase;
            if (!state.Finished) ManagerMotion.AnimateEntrance(_phase, 4, ManagerMotion.DELIBERATE);
            else {
                ManagerMotion.Cancel(_phase);
                _phase.Opacity = 1;
                _phase.RenderTransform = null;
            }
            _observatoryBus.Emit(ObservatoryImpulseKind.InstallPhase, new Rect(0, 0, 0, 0),
                state.Finished ? (state.Success ? ManagerTheme.JADE_LIGHT : ManagerTheme.WARN) : ManagerTheme.GOLD_LIGHT);
        }

        var workTotal = (long)state.Backup + state.BackupChecked + state.Kept + state.Unchanged + state.Copied;
        if (workTotal != _lastWorkTotal) {
            _lastWorkTotal = workTotal;
            if (!state.Finished) {
                _observatoryBus.Emit(ObservatoryImpulseKind.InstallTick, new Rect(0, 0, 0, 0));
            }
        }

        _installerBackdrop.SetServerMood(state.Finished ? (state.Success ? BackdropMood.Running : BackdropMood.Stopped) : BackdropMood.Starting);
        _installerBackdrop.SetMovingEnabled(!state.Finished);

        _phase.Text = state.Phase;
        _phase.Foreground = state.Finished && !state.Success ? ManagerTheme.Brush(ManagerTheme.WARN) : ManagerTheme.TEXT_BRUSH;
        _detail.Text = state.Detail;
        _elapsed.Text = $"Elapsed  {(int) state.Elapsed.TotalMinutes}:{state.Elapsed.Seconds:00}";
        _orbital?.SetActive(!state.Finished);

        var pillColor = state.Finished ? (state.Success ? ManagerTheme.GOOD : ManagerTheme.WARN) : ManagerTheme.ACCENT_LIGHT;
        _statusPillText.Text = state.Finished ? (state.Success ? (state.Phase == "Update waiting for restart" ? "Restart required" : "Update complete") : "Needs attention") : "Updating";
        _statusPillText.Foreground = ManagerTheme.Brush(pillColor);
        _statusPill.Background = ManagerTheme.Brush(pillColor, 28);
        _statusPill.BorderBrush = ManagerTheme.Brush(pillColor, 110);

        var visual = new SnapshotViewKey(state.Phase, state.History, state.Backup, state.BackupChecked, state.Kept, state.Unchanged, state.Copied, state.Finished, state.Success, _compact);
        if (visual != _lastVisual) {
            var rebuildSteps = _lastVisual is null || _lastVisual.Phase != visual.Phase || _lastVisual.History != visual.History
                || _lastVisual.Finished != visual.Finished || _lastVisual.Success != visual.Success || _lastVisual.Compact != visual.Compact;
            _lastVisual = visual;
            _metrics.Children.Clear();
            var columns = _compact ? 3 : 5;
            _metrics.ColumnDefinitions = new ColumnDefinitions(_compact ? "*,*,*" : "*,*,*,*,*");
            _metrics.RowDefinitions = new RowDefinitions(_compact ? "Auto,Auto" : "Auto");
            var metricItems = new[] { ("Verified", state.BackupChecked), ("Archived", state.Backup), ("Kept", state.Kept), ("Unchanged", state.Unchanged), ("Copied", state.Copied) };
            for (var i = 0; i < metricItems.Length; i++) {
                var (label, value) = metricItems[i];
                var labelText = new TextBlock { Text = label, FontSize = _compact ? 10 : 11, FontWeight = FontWeight.Medium, Foreground = ManagerTheme.MUTED_BRUSH, TextWrapping = TextWrapping.Wrap };
                var valueText = new TextBlock { Text = value.ToString(), FontFamily = ManagerTheme.MONO, FontSize = _compact ? 14 : 18, FontWeight = FontWeight.Bold, Foreground = ManagerTheme.TEXT_BRUSH, TextWrapping = TextWrapping.Wrap };
                var cell = new Border {
                    BorderBrush = ManagerTheme.LINE_BRUSH,
                    BorderThickness = i % columns == 0 ? new Thickness(0) : new Thickness(1, 0, 0, 0),
                    Padding = new Thickness(i % columns == 0 ? 2 : (_compact ? 8 : 12), 2, 4, 2),
                    Child = new StackPanel { Spacing = _compact ? 1 : 2, Children = { labelText, valueText } },
                };
                Grid.SetColumn(cell, i % columns);
                Grid.SetRow(cell, i / columns);
                _metrics.Children.Add(cell);
            }
            if (rebuildSteps) {
                _steps.Children.Clear();
                var phaseNames = new[] { "Recovery", "Backup", "Read file history", "Compare and copy", "History and settings", "Cleanup", "Finishing" };
                var reached = state.History.Split("  ·  ", StringSplitOptions.RemoveEmptyEntries);
                var last = reached.LastOrDefault();
                TextBlock? highlightedStep = null;
                foreach (var step in phaseNames) {
                    var active = step == state.Phase && !state.Finished;
                    var failed = state.Finished && !state.Success && step == last;
                    var visited = reached.Contains(step);
                    var mark = failed ? "!" : active ? "✦" : visited ? "✓" : state.Finished ? "–" : "○";
                    var row = new TextBlock {
                        Text = $"{mark}   {step}",
                        FontSize = 12.5,
                        FontWeight = active || failed ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = failed
                            ? ManagerTheme.Brush(ManagerTheme.WARN)
                            : active
                                ? ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT)
                                : visited
                                    ? ManagerTheme.Brush(ManagerTheme.GOOD)
                                    : ManagerTheme.MUTED_BRUSH,
                        TextWrapping = TextWrapping.Wrap,
                    };
                    _steps.Children.Add(row);
                    if (active || failed || (state.Finished && step == last)) highlightedStep = row;
                }
                if (_compact && highlightedStep is { } highlight) {
                    Dispatcher.UIThread.Post(() => {
                        if (_steps.Children.Contains(highlight)) highlight.BringIntoView();
                    }, DispatcherPriority.Loaded);
                }
            }
        }
        _history.Text = state.History.Length == 0 ? "" : "Steps reached: " + state.History;
        _warning.Text = state.Warning;
        _warning.IsVisible = state.Warning.Length > 0;
        _bar.IsVisible = !state.Finished;
        _done.IsVisible = state.Finished;
        if (_compact) {
            _stepsScroll.MaxHeight = state.Finished && state.Warning.Length > 0 ? 48 : 64;
        }
        if (state.Finished) {
            _timer.Stop();
            _done.Content = "Close";
        }
    }
}

internal sealed class InstallProgressWindow : Window {
    internal InstallProgressWindow() {
        Title = $"{Edition.NAME} | Installing update";
        Width = 900; Height = 650; MinWidth = 480; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ManagerTheme.Apply(this);
        Content = new InstallProgressControl();
        Closing += (_, e) => { if (!InstallProgress.Read().Finished) e.Cancel = true; };
        // Bounded terminal presentation: the installer may exit even if nobody clicks Close.
        var finishTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        DateTime? closeAt = null;
        finishTimer.Tick += (_, _) => {
            var state = InstallProgress.Read();
            if (!state.Finished) return;
            closeAt ??= DateTime.UtcNow.AddSeconds(state.Success && state.Warning.Length == 0 ? 2 : 8);
            if (DateTime.UtcNow >= closeAt.Value) Close();
        };
        Closed += (_, _) => finishTimer.Stop();
        finishTimer.Start();
    }
}
