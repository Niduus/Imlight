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
    private static readonly List<string> s_history = [];
    private static string s_phase = "Preparing", s_detail = "Starting the update.", s_warning = "";
    private static int s_backup, s_kept, s_unchanged, s_copied;
    private static bool s_enabled, s_finished, s_success;
    private readonly Thread _thread;

    private InstallProgress() {
        lock (s_gate) {
            s_enabled = true;
            s_elapsed.Restart();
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
            if (!s_enabled) return;
            if (phase != s_phase && s_history.LastOrDefault() != s_phase) s_history.Add(s_phase);
            s_phase = phase;
            s_detail = detail;
        }
    }

    internal static void BackupCount(int count) { lock (s_gate) { if (s_enabled) s_backup = count; } }
    internal static void CountKept() { lock (s_gate) { if (s_enabled) s_kept++; } }
    internal static void CountUnchanged() { lock (s_gate) { if (s_enabled) s_unchanged++; } }
    internal static void CountCopied() { lock (s_gate) { if (s_enabled) s_copied++; } }
    internal static void Warning(string message) { lock (s_gate) { if (s_enabled) s_warning = string.IsNullOrEmpty(s_warning) ? message : s_warning + "\n" + message; } }
    internal static void Finish(bool success, string detail) {
        lock (s_gate) {
            if (!s_enabled) return;
            s_finished = true;
            s_success = success;
            s_phase = success ? "Update finished" : "Installation needs attention";
            s_detail = detail;
            s_elapsed.Stop();
        }
    }

    internal sealed record Snapshot(string Phase, string Detail, string Warning, string History, int Backup, int Kept, int Unchanged, int Copied, TimeSpan Elapsed, bool Finished, bool Success);
    internal static Snapshot Read() {
        lock (s_gate) return new(s_phase, s_detail, s_warning, string.Join("  ·  ", s_history), s_backup, s_kept, s_unchanged, s_copied, s_elapsed.Elapsed, s_finished, s_success);
    }

    public void Dispose() {
        // If an unexpected exception escaped, allow the window to explain that installation stopped.
        if (!Read().Finished) Finish(false, "The update stopped unexpectedly. Check setup-log.txt before trying again.");
        if (_thread.IsAlive) _thread.Join();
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

internal sealed class InstallProgressWindow : Window {
    private readonly TextBlock _phase = Text("Preparing", 25, FontWeight.SemiBold);
    private readonly TextBlock _detail = Text("Starting the update.", 14);
    private readonly TextBlock _elapsed = Text("Elapsed  0:00", 13);
    private readonly TextBlock _counts = Text("", 14);
    private readonly TextBlock _history = Text("", 12);
    private readonly TextBlock _warning = Text("", 13);
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, Height = 6 };
    private readonly Button _done = new() { Content = "Close", IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 100 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _finished;
    private DateTime? _closeAfter;

    internal InstallProgressWindow() {
        Title = "Ahziael · Installing update";
        Width = 900; Height = 650; MinWidth = 480; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ManagerTheme.Apply(this);
        var background = new Grid { IsHitTestVisible = false };
        background.Children.Add(Glow(ManagerTheme.ACCENT, HorizontalAlignment.Left, VerticalAlignment.Top));
        background.Children.Add(Glow(ManagerTheme.ACCENT_GLOW, HorizontalAlignment.Right, VerticalAlignment.Bottom));
        var title = Text("AHZIAEL", 19, FontWeight.Bold);
        title.Foreground = ManagerTheme.Brush(ManagerTheme.ACCENT_LIGHT);
        var overline = Text("UPDATE IN PROGRESS", 12, FontWeight.SemiBold);
        overline.Foreground = ManagerTheme.Brush(ManagerTheme.ACCENT_LIGHT);
        _detail.Foreground = ManagerTheme.Brush(ManagerTheme.TEXT_SOFT);
        _history.Foreground = ManagerTheme.MUTED_BRUSH;
        _warning.Foreground = ManagerTheme.Brush(ManagerTheme.WARN);
        AutomationProperties.SetLiveSetting(_phase, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_warning, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_bar, "Installation in progress; total work is unknown");
        _done.Click += (_, _) => Close();
        var card = new Border {
            MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = ManagerTheme.Glass(16), BorderBrush = ManagerTheme.Glass(35), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Padding = new Thickness(28),
            Child = new StackPanel { Spacing = 17, Children = { overline, _phase, _detail, _bar, _elapsed, _counts, _history, _warning, _done } },
        };
        var body = new StackPanel { Spacing = 28, MaxWidth = 740, Margin = new Thickness(28), VerticalAlignment = VerticalAlignment.Center, Children = {
            title, card, Text("Your settings and custom files are kept according to your update settings.", 13),
        } };
        var grid = new Grid();
        grid.Children.Add(background);
        grid.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = grid;
        Closing += (_, e) => { if (!_finished) e.Cancel = true; };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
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
    private void Refresh() {
        var state = InstallProgress.Read();
        _phase.Text = state.Phase;
        _detail.Text = state.Detail;
        _elapsed.Text = $"Elapsed  {(int) state.Elapsed.TotalMinutes}:{state.Elapsed.Seconds:00}";
        _counts.Text = $"Backup: {state.Backup} files added  ·  Compared: {state.Kept} kept, {state.Unchanged} unchanged, {state.Copied} copied";
        _history.Text = state.History.Length == 0 ? "" : "Steps reached: " + state.History;
        _warning.Text = state.Warning;
        _warning.IsVisible = state.Warning.Length > 0;
        _finished = state.Finished;
        _bar.IsVisible = !state.Finished;
        _done.IsVisible = state.Finished;
        if (state.Finished && state.Success && state.Warning.Length == 0) {
            _closeAfter ??= DateTime.UtcNow.AddSeconds(2);
            if (DateTime.UtcNow >= _closeAfter) Close();
        }
    }
}
