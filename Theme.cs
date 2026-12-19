using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace KubuniusXmpEditor;

/// <summary>
/// Light / dark theme that follows the Windows "app mode" setting (Settings → Personalization → Colors)
/// and switches live when it changes.
/// </summary>
public static class Theme
{
    private static ResourceDictionary? _current;
    private static Application? _app;

    public static bool IsDark { get; private set; }

    public static void Init(Application app)
    {
        _app = app;
        Apply(SystemPrefersDark());
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                app.Dispatcher.BeginInvoke(() => Apply(SystemPrefersDark()));
        };
    }

    /// <summary>Call from every window's constructor.</summary>
    public static void Attach(Window w)
    {
        w.SetResourceReference(Window.BackgroundProperty, "Theme.WindowBg");
        w.SetResourceReference(Window.ForegroundProperty, "Theme.Text");
        w.SourceInitialized += (_, _) => ApplyTitleBar(w);
    }

    /// <summary>Gives a TextBlock a theme colour: "Theme.GrayText", "Theme.Ok", "Theme.Bad" or "Theme.Text".</summary>
    public static T Color<T>(T tb, string key) where T : TextBlock
    {
        tb.SetResourceReference(TextBlock.ForegroundProperty, key);
        return tb;
    }

    private static void Apply(bool dark)
    {
        if (_app is null || (_current is not null && dark == IsDark)) return;

        var dict = new ResourceDictionary
        {
            Source = new Uri($"/KubuniusXmpEditor;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative),
        };
        if (_current is not null) _app.Resources.MergedDictionaries.Remove(_current);
        _app.Resources.MergedDictionaries.Add(dict);
        _current = dict;
        IsDark = dark;

        foreach (Window w in _app.Windows) ApplyTitleBar(w);
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    // ---- dark title bar (Windows 10 1809+ / Windows 11) ------------------------------------
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static void ApplyTitleBar(Window w)
    {
        IntPtr h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        int on = IsDark ? 1 : 0;
        if (DwmSetWindowAttribute(h, 20, ref on, sizeof(int)) != 0)      // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(h, 19, ref on, sizeof(int));           // older Windows 10 builds
    }
}
