using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MyDyIsland;

public partial class App : Application
{
    private const string InstanceName = "MyDyIsland.SingleInstance";
    private EventWaitHandle? _openSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out var isFirst);
        if (!isFirst)
        {
            // Program zaten açık: ikinci bir ada başlatmak yerine açık olanı büyüt.
            _openSignal.Set();
            Shutdown();
            return;
        }

        // Pencere çok küçük; ekran kartını uyandırmamak ve bellek harcamamak için yazılımla çizdiriyoruz.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var window = new IslandWindow(Settings.Load());
        MainWindow = window;
        window.Show();
        ThreadPool.RegisterWaitForSingleObject(_openSignal,
            (_, _) => Dispatcher.BeginInvoke(window.OpenFromOutside), null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
