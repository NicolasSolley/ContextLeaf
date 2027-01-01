using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace Notes;

public partial class App : Application
{
    private Mutex? instance;
    private EventWaitHandle? wake;
    private RegisteredWaitHandle? wait;
    private const string InstanceId=@"Local\ContextLeaf.Desktop";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            // The installer and installed application use one self-contained bundle.
            string exe = Environment.ProcessPath ?? "";
            if (Distribution.IsSetup(exe))
            {
                MainWindow = new SetupWindow(exe);
                MainWindow.Show();
                return;
            }
            wake = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceId+".Show");
            instance = new Mutex(true, InstanceId, out bool first);
            if (!first)
            {
                instance.Dispose();
                instance = null;
                wake.Set();
                Shutdown();
                return;
            }
            var store = new NoteStore();
            var window = new MainWindow(store);
            MainWindow = window;
            wait = ThreadPool.RegisterWaitForSingleObject(wake, (_,_) => {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(() => {
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    window.Activate();
                });
            }, null, Timeout.Infinite, false);
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show("ContextLeaf couldn't start.\n\n" + ex.Message, "ContextLeaf", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        wait?.Unregister(null);
        wake?.Dispose();
        instance?.ReleaseMutex();
        instance?.Dispose();
        base.OnExit(e);
    }
}
