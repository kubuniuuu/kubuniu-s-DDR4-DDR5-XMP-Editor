using System.Windows;
using System.Windows.Threading;

namespace KubuniusXmpEditor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Theme.Init(this);
        base.OnStartup(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.ToString(), "kubuniu's DDR4 XMP Editor – error",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
