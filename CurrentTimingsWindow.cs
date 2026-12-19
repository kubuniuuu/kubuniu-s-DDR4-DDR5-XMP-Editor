using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KubuniusXmpEditor;

/// <summary>Shows the timings read from the memory controller and lets the user copy them into SPD / XMP.</summary>
public sealed class CurrentTimingsWindow : Window
{
    private readonly ImcResult _r;
    private readonly Func<int, double, IReadOnlyDictionary<string, int>, string?> _apply;
    private readonly TextBox _rate;
    private readonly ComboBox _channel;

    /// <param name="apply">target (index into <paramref name="targets"/>), data rate MT/s, ticks → message or null.</param>
    public CurrentTimingsWindow(ImcResult r, IReadOnlyList<string> targets, bool canApply, Func<int, double, IReadOnlyDictionary<string, int>, string?> apply)
    {
        _r = r; _apply = apply;
        Title = "Current memory timings";
        Theme.Attach(this);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var root = new StackPanel { Margin = new Thickness(8), MinWidth = 340, MaxWidth = 520 };

        // ---- info ------------------------------------------------------------------
        var info = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddInfo(info, "CPU:", new TextBlock { Text = r.Cpu, TextWrapping = TextWrapping.Wrap });
        AddInfo(info, "Controller:", new TextBlock { Text = r.Controller, TextWrapping = TextWrapping.Wrap });
        AddInfo(info, "Memory:", new TextBlock { Text = r.MemoryType });

        _rate = new TextBox
        {
            Text = Math.Round(r.DataRate).ToString(CultureInfo.InvariantCulture),
            Width = 70,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Data rate used to convert the cycles into SPD values – change it if it was detected wrong.",
        };
        var rateRow = new StackPanel { Orientation = Orientation.Horizontal };
        rateRow.Children.Add(_rate);
        rateRow.Children.Add(new TextBlock { Text = " MT/s", VerticalAlignment = VerticalAlignment.Center });
        AddInfo(info, "Frequency:", rateRow);
        AddInfo(info, "Command rate:", new TextBlock { Text = r.CommandRate });
        root.Children.Add(info);

        // ---- table -----------------------------------------------------------------
        var tg = new Grid();
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        foreach (var unused in r.Channels) tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        Put(tg, Bold("Timing"), 0, 0);
        for (int c = 0; c < r.Channels.Count; c++)
        {
            var h = Bold(r.Channels[c].Name);
            h.HorizontalAlignment = HorizontalAlignment.Right;
            Put(tg, h, 0, c + 1);
        }

        var editorNames = new HashSet<string>(ProfileLayout.Spd.Timings.Select(t => t.Name)
            .Concat(Profile5.Jedec.Timings.Where(t => t.ImcKey is not null).Select(t => t.ImcKey!)));
        int row = 1;
        foreach (var name in ImcReader.Order)
        {
            if (!r.Channels.Any(ch => ch.Ticks.ContainsKey(name))) continue;
            tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            var n = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
            if (!editorNames.Contains(name))
            {
                Theme.Color(n, "Theme.GrayText");
                n.ToolTip = "Information only – the SPD has no field for this value.";
            }
            Put(tg, n, row, 0);
            for (int c = 0; c < r.Channels.Count; c++)
            {
                string v = r.Channels[c].Ticks.TryGetValue(name, out int t) ? t.ToString(CultureInfo.InvariantCulture) : "—";
                Put(tg, new TextBlock { Text = v, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, row, c + 1);
            }
            row++;
        }
        root.Children.Add(new GroupBox { Header = "Timings (clock cycles)", Content = tg, Padding = new Thickness(4) });

        // ---- notes -------------------------------------------------------------------
        if (r.Notes.Count > 0)
        {
            root.Children.Add(Theme.Color(new TextBlock
            {
                Text = string.Join("\n", r.Notes.Select(x => "• " + x)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            }, "Theme.GrayText"));
        }

        // ---- apply -------------------------------------------------------------------
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var src = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        src.Children.Add(new TextBlock { Text = "Use values from: ", VerticalAlignment = VerticalAlignment.Center });
        _channel = new ComboBox { MinWidth = 120 };
        foreach (var ch in r.Channels) _channel.Items.Add(ch.Name);
        _channel.SelectedIndex = 0;
        src.Children.Add(_channel);
        bottom.Children.Add(src);

        var buttons = new WrapPanel();
        var labels = targets.Select(t => "Apply to " + t).ToArray();
        for (int i = 0; i < labels.Length; i++)
        {
            int target = i;
            var b = new Button { Content = labels[i], Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4), IsEnabled = canApply };
            b.Click += (_, _) => Apply(target);
            buttons.Children.Add(b);
        }
        var close = new Button { Content = "Close", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 0, 4), IsCancel = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        bottom.Children.Add(buttons);
        if (!canApply)
            bottom.Children.Add(Theme.Color(new TextBlock { Text = "Open an SPD file to apply these timings." }, "Theme.GrayText"));
        root.Children.Add(bottom);

        Content = root;
    }

    private void Apply(int target)
    {
        string s = _rate.Text.Replace(',', '.').Trim();
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) || rate < 400 || rate > 10000)
        {
            MessageBox.Show(this, "Enter a valid frequency in MT/s (e.g. 3200).", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var ch = _r.Channels[Math.Max(0, _channel.SelectedIndex)];
        string? msg = _apply(target, rate, ch.Ticks);
        if (msg is not null) MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static TextBlock Bold(string t) => new() { Text = t, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };

    private static void Put(Grid g, UIElement e, int r, int c)
    {
        Grid.SetRow(e, r);
        Grid.SetColumn(e, c);
        g.Children.Add(e);
    }

    private static void AddInfo(Grid g, string label, UIElement value)
    {
        int r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, Margin = new Thickness(0, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center };
        if (value is FrameworkElement fe) fe.Margin = new Thickness(0, 2, 0, 2);
        Put(g, l, r, 0);
        Put(g, value, r, 1);
    }
}
