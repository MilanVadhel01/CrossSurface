using System.Windows;
using System.Windows.Threading;

namespace CrossSurface.App;

public partial class App : System.Windows.Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        System.Windows.MessageBox.Show(
            $"Unexpected UI error:\n{e.Exception.Message}\n\n{e.Exception.StackTrace}",
            "CrossSurface Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
