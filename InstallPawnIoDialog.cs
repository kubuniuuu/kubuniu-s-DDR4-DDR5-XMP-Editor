using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KubuniusXmpEditor;

/// <summary>Shown when PawnIO is not installed: one click downloads and installs it.</summary>
public sealed class InstallPawnIoDialog : Window
{
    public InstallPawnIoDialog()
    {
        Title = "PawnIO is not installed";
        Theme.Attach(this);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var root = new StackPanel { Margin = new Thickness(14), MaxWidth = 420 };
        root.Children.Add(new TextBlock
        {
            Text = "PawnIO was not found on this computer.",
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 6),
        });
        root.Children.Add(new TextBlock
        {
            Text = "It is the driver used to read the memory timings from the memory controller.\n\n" +
                   "Click \"Install PawnIO\" and the program will download the official installer " +
                   "(github.com/namazso/PawnIO.Setup), install it silently and download the required module " +
                   "for your CPU. Windows will ask for administrator rights.",
            TextWrapping = TextWrapping.Wrap,
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var install = new Button { Content = "Install PawnIO", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
        install.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 3, 12, 3), IsCancel = true };
        buttons.Children.Add(install);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = root;
    }
}
