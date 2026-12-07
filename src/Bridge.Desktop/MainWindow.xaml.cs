using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace Bridge.Desktop;

public partial class MainWindow : Window
{
    private readonly Forms.NotifyIcon tray = new()
    {
        Icon = System.Drawing.SystemIcons.Application,
        Text = "NS2 Audio Bridge",
        Visible = true
    };
    private Session? active;
    private bool exiting, stopping;
    private readonly DispatcherTimer outputTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private bool reading;

    public MainWindow()
    {
        InitializeComponent();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show window", null, (_, _) => Restore());
        menu.Items.Add("Stop and exit", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Restore();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Hide(); };
        Closing += ClosingWindow;
        Closed += (_, _) =>
        {
            SystemEvents.PowerModeChanged -= PowerChanged;
            outputTimer.Stop();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
        };
        SystemEvents.PowerModeChanged += PowerChanged;
        outputTimer.Tick += async (_, _) => await RefreshOutput();
        Loaded += async (_, _) => await RefreshOutput();
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Dispatcher.BeginInvoke(Stop);
    }

    private void Restore()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async Task RefreshOutput()
    {
        if (reading) return;
        reading = true;
        try { Output.Text = await Session.OutputName(); }
        finally { reading = false; }
    }

    private void Present(string phase, string detail)
    {
        if (stopping && phase != "stopping") return;
        bool playing = phase == "playing";
        if (phase == "stopping") stopping = true;
        Heading.Text = phase switch
        {
            "starting" => "Preparing Bluetooth", "stopping" => "Restoring Bluetooth",
            "opening" => "Connecting", "waiting" => "Waiting for Switch 2",
            "playing" => "Switch 2 connected", "error" => "Action needed", _ => "Ready to connect"
        };
        Detail.Text = detail;
        tray.Text = "NS2 Audio Bridge · " + Heading.Text;
        Link.Stroke = new SolidColorBrush(playing ? Color.FromRgb(116,226,202) : Color.FromRgb(82,103,118));
        Toggle.Content = stopping ? "Stopping…" : active == null ? "Start receiving" :
            phase == "starting" ? "Cancel" : "Stop receiving";
        Toggle.IsEnabled = !stopping;
        SetupButton.IsEnabled = active == null;
        Reconnect.Visibility = phase is "waiting" or "opening" ? Visibility.Visible : Visibility.Collapsed;
        if (phase is "playing" or "waiting" or "opening")
        {
            outputTimer.Start();
            _ = RefreshOutput();
        }
        else outputTimer.Stop();
    }

    public async void Begin()
    {
        if (active != null || setupOpen) return;
        var session = new Session(Present);
        active = session;
        string? problem;
        try { problem = await session.Run(); }
        catch { problem = "Check your Bluetooth devices in Windows Settings."; }
        active = null;
        stopping = false;
        Present(problem == null ? "idle" : "error", problem ?? "Reception stopped. Bluetooth is back to normal.");
        if (exiting && problem == null) { Close(); return; }
        exiting = false;
        if (problem != null) Restore();
        await RefreshOutput();
    }

    private void Stop()
    {
        if (active == null || stopping) return;
        Present("stopping", "Closing the audio session and restoring Bluetooth.");
        active.Stop();
    }

    private bool setupOpen;

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        if (active != null || setupOpen) return;
        setupOpen = true;
        try { new SetupWindow { Owner = this }.ShowDialog(); }
        finally { setupOpen = false; }
        _ = RefreshOutput();
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (active == null) Begin();
        else Stop();
    }
    private void Retry_Click(object sender, RoutedEventArgs e) => active?.Retry();
    private void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (active == null) return;
        e.Cancel = true;
        exiting = true;
        Stop();
    }
}
