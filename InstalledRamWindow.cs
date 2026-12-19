using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KubuniusXmpEditor;

/// <summary>Lists the memory modules found on the SMBus and lets the user open one in the editor.</summary>
public sealed class InstalledRamWindow : Window
{
    private readonly ListBox _list;
    private readonly IReadOnlyList<DimmSpd> _dimms;

    public DimmSpd? Selected { get; private set; }

    public InstalledRamWindow(IReadOnlyList<DimmSpd> dimms)
    {
        _dimms = dimms;
        Title = "Installed memory modules";
        Theme.Attach(this);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var root = new StackPanel { Margin = new Thickness(10), MinWidth = 380, MaxWidth = 560 };
        root.Children.Add(new TextBlock { Text = "SPD read from the modules in this PC. Choose one to open it in the editor:", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });

        _list = new ListBox { MinHeight = 90 };
        foreach (var d in dimms) _list.Items.Add(d.Summary);
        _list.SelectedIndex = 0;
        _list.MouseDoubleClick += (_, _) => Accept();
        root.Children.Add(_list);

        if (dimms.Any(d => d.Partial))
        {
            root.Children.Add(Theme.Color(new TextBlock
            {
                Text = "[partial] – not the whole SPD could be read. On Intel boards with SPD write protection " +
                       "the DDR5 SPD page cannot be switched, so only the first 128 bytes are available; the rest is left empty.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            }, "Theme.Bad"));
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var load = new Button { Content = "Load into editor", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
        load.Click += (_, _) => Accept();
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 3, 12, 3), IsCancel = true };
        buttons.Children.Add(load);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = root;
    }

    private void Accept()
    {
        if (_list.SelectedIndex < 0) return;
        Selected = _dimms[_list.SelectedIndex];
        DialogResult = true;
    }
}
