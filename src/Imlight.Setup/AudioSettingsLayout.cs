using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Imlight.Setup;

// Keep labels independent of control widths. A long asset name in the preview
// selector must never squeeze a sibling title into one-character wrapping.
internal static class AudioSettingsLayout {
    internal static StackPanel Row(string title, Control control, string help, IBrush? muted) => new() {
        Spacing = 4, Margin = new Thickness(0, 4),
        Children = {
            new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = help, Foreground = muted, TextWrapping = TextWrapping.Wrap },
            control,
        },
    };
}
