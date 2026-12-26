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

    private InstallProgress() {
        lock (s_gate) {
            Begin(false);
            s_emitWire = false; // The standalone view reads state directly.
        }
        _thread = new Thread(() => {
            try {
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

    internal static InstallProgress? Start() {
        try {
            return new();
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
    private readonly TextBlock _phase = Text("Preparing", 25, FontWeight.SemiBold);
    private readonly TextBlock _detail = Text("Starting the update.", 14);
    private readonly TextBlock _elapsed = Text("Elapsed  0:00", 13);
    private readonly WrapPanel _metrics = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _steps = new() { Spacing = 7 };
    private readonly TextBlock _history = Text("", 12);
    private readonly TextBlock _warning = Text("", 13);
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, Height = 6 };
    private readonly Button _done = new() { Content = "Close", IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 100 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private SnapshotViewKey? _lastVisual;
    private sealed record SnapshotViewKey(string Phase, string History, int Backup, int Checked, int Kept, int Unchanged, int Copied, bool Finished, bool Success);
    private readonly TextBlock _eyebrow = Text("UPDATE IN PROGRESS", 12, FontWeight.SemiBold);


    internal InstallProgressControl() {

        var background = new Grid { IsHitTestVisible = false };
        background.Children.Add(Glow(ManagerTheme.ACCENT, HorizontalAlignment.Left, VerticalAlignment.Top));
        background.Children.Add(Glow(ManagerTheme.ACCENT_GLOW, HorizontalAlignment.Right, VerticalAlignment.Bottom));
        var title = Text("AHZIAEL", 19, FontWeight.Bold);
        title.Foreground = ManagerTheme.Brush(ManagerTheme.ACCENT_LIGHT);
        var overline = _eyebrow;
        overline.Foreground = ManagerTheme.Brush(ManagerTheme.ACCENT_LIGHT);
        _detail.Foreground = ManagerTheme.Brush(ManagerTheme.TEXT_SOFT);
        _history.Foreground = ManagerTheme.MUTED_BRUSH;
        _warning.Foreground = ManagerTheme.Brush(ManagerTheme.WARN);
        AutomationProperties.SetLiveSetting(_phase, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_warning, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_bar, "Installation in progress; total work is unknown");
        _done.Click += (_, _) => {
            if (TopLevel.GetTopLevel(this) is InstallProgressWindow window && InstallProgress.Read().Finished) window.Close();
        };
        var card = new Border {
            MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = ManagerTheme.Glass(16), BorderBrush = ManagerTheme.Glass(35), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Padding = new Thickness(28),
            Child = new StackPanel { Spacing = 12, Children = { overline, _phase, _detail, _bar, _elapsed, _metrics, _steps, _history, _warning, _done } },
        };
        var body = new StackPanel { Spacing = 28, MaxWidth = 740, Margin = new Thickness(28), VerticalAlignment = VerticalAlignment.Center, Children = {
            title, card, Text("Your settings and custom files are kept according to your update settings.", 13),
        } };
        var grid = new Grid { Background = ManagerTheme.BACKGROUND_BRUSH };
        grid.Children.Add(background);
        grid.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = grid;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        AttachedToVisualTree += (_, _) => _timer.Start();
        Refresh();
    }
    private static TextBlock Text(string text, double size, FontWeight weight = default) => new() {
        Text = text, FontSize = size, FontWeight = weight == default ? FontWeight.Normal : weight,
        Foreground = ManagerTheme.TEXT_BRUSH, TextWrapping = TextWrapping.Wrap,
    };
    private static Border Glow(Color color, HorizontalAlignment horizontal, VerticalAlignment vertical) => new() {
        Width = 650, Height = 650, HorizontalAlignment = horizontal, VerticalAlignment = vertical,
        Background = new RadialGradientBrush { GradientStops = {
            new GradientStop(Color.FromArgb(95, color.R, color.G, color.B), 0),
            new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
        } },
    };
    internal void ApplyWireEvent(string wire) => InstallProgress.TryApplyWire(wire);

    private void Refresh() {
        var state = InstallProgress.Read();
        _phase.Text = state.Phase;
        _phase.Foreground = state.Finished && !state.Success ? ManagerTheme.Brush(ManagerTheme.WARN) : ManagerTheme.TEXT_BRUSH;
        _detail.Text = state.Detail;
        _elapsed.Text = $"Elapsed  {(int) state.Elapsed.TotalMinutes}:{state.Elapsed.Seconds:00}";
        _eyebrow.Text = state.Finished ? (state.Success ? "UPDATE STATUS" : "UPDATE INTERRUPTED") : "UPDATE IN PROGRESS";
        var visual = new SnapshotViewKey(state.Phase, state.History, state.Backup, state.BackupChecked, state.Kept, state.Unchanged, state.Copied, state.Finished, state.Success);
        if (visual != _lastVisual) {
        _lastVisual = visual;
        _metrics.Children.Clear();
        foreach (var (label, value) in new[] { ("Verified", state.BackupChecked), ("Archived", state.Backup), ("Kept", state.Kept), ("Unchanged", state.Unchanged), ("Copied", state.Copied) }) {
            var metric = new StackPanel { Spacing = 3, Children = { Text(label, 11, FontWeight.SemiBold), Text(value.ToString(), 19, FontWeight.Bold) } };
            _metrics.Children.Add(new Border { MinWidth = 92, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10), Background = ManagerTheme.Glass(12), BorderBrush = ManagerTheme.Glass(32), BorderThickness = new Thickness(1), Child = metric });
        }
        _steps.Children.Clear();
        var phaseNames = new[] { "Recovery", "Backup", "Read file history", "Compare and copy", "History and settings", "Cleanup", "Finishing" };
        var reached = state.History.Split("  ·  ", StringSplitOptions.RemoveEmptyEntries);
        var last = reached.LastOrDefault();
        foreach (var step in phaseNames) {
            var active = step == state.Phase && !state.Finished;
            var failed = state.Finished && !state.Success && step == last;
            var visited = reached.Contains(step);
            var mark = failed ? "!" : active ? "●" : visited ? "✓" : state.Finished ? "–" : "○";
            var row = Text($"{mark}   {step}", 12, active || failed ? FontWeight.SemiBold : FontWeight.Normal);
            row.Foreground = failed ? ManagerTheme.Brush(ManagerTheme.WARN) : active ? ManagerTheme.Brush(ManagerTheme.ACCENT_LIGHT) : ManagerTheme.MUTED_BRUSH;
            _steps.Children.Add(row);
        }
        }
        _history.Text = state.History.Length == 0 ? "" : "Steps reached: " + state.History;
        _warning.Text = state.Warning;
        _warning.IsVisible = state.Warning.Length > 0;
        _bar.IsVisible = !state.Finished;
        _done.IsVisible = state.Finished;
        if (state.Finished) {
            _timer.Stop();
            _done.Content = "Close";
        }
    }
}

internal sealed class InstallProgressWindow : Window {
    internal InstallProgressWindow() {
        Title = "Ahziael | Installing update";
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
