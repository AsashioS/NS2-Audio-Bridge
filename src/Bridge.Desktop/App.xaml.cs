using System;
using System.Threading;
using System.Windows;

namespace Bridge.Desktop;

public partial class App : Application
{
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, @"Local\NS2AudioBridge.Desktop", out bool created);
        if (!created)
        {
            MessageBox.Show("NS2 Audio Bridge is already running. Open it from the system tray.", "NS2 Audio Bridge");
            Shutdown();
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args is ["--connect"]) window.Begin();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
