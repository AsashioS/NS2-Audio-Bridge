using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Bridge.Desktop;

public partial class SetupWindow : Window
{
    private string? target;
    private bool busy, writing;
    private int state = -1;

    public SetupWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Run(CheckPc);
        Closing += (_, e) =>
        {
            if (!writing) return;
            e.Cancel = true;
            Status.Text = "Wait for Windows to finish configuring the console.";
        };
    }

    private void Open(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
        catch { Status.Text = "Could not open the link. See the README for setup instructions."; }
    }

    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        Pair.IsEnabled = Enable.IsEnabled = Check.IsEnabled = false;
        try { await action(); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Status.Text = "Administrator prompt canceled."; }
        catch (TimeoutException) { Status.Text = "The device timed out. Keep the console awake and try again."; }
        catch { Status.Text = "Check that the entire ZIP was extracted and Windows can run the included helpers."; }
        finally
        {
            busy = writing = false;
            Pair.IsEnabled = state == 14;
            Enable.IsEnabled = state == 15 && target != null;
            Check.IsEnabled = true;
        }
    }

    private static string Describe(int result) => result switch
    {
        0 => "Checks passed. Select Done, then Start receiving.",
        10 => "Install both USB/IP drivers, then select Check again.",
        11 => "Use the driver versions shown in step 1, then check again.",
        12 => "Release other USB/IP shares and attachments before continuing.",
        13 => "Connect one dedicated USB Bluetooth adapter. Mixed-function devices are unsupported.",
        14 => "Follow step 2. Keep the console on the Bluetooth Audio screen during pairing.",
        15 => "Console paired. Select Enable audio source to finish setup.",
        16 => "Administrator access is required to enable audio.",
        17 => "Close other Bluetooth audio apps, wait for the console to disconnect and retry.",
        18 => "The console service cache is unavailable. Reconnect the console in Windows and check again.",
        _ => "Windows could not run the setup check. See the README for PowerShell and driver requirements."
    };

    private async Task CheckPc()
    {
        Status.Text = "Checking drivers, Bluetooth and the paired console…";
        target = null;
        state = -1;
        var (code, text) = await Session.Endpoint("probe");
        if (code == 4) { Status.Text = "Multiple paired consoles found. This preview supports one Switch 2."; return; }
        if (code == 0)
        {
            string value = text.Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries).First();
            if (value.Length != 12 || !value.All(Uri.IsHexDigit)) throw new FormatException();
            target = value;
        }
        state = await Session.Setup(target, false);
        Status.Text = Describe(state);
    }

    private async Task PairConsole()
    {
        Status.Text = "Looking for a Switch 2 for 45 seconds. Select this PC on the console now.";
        var (code, value) = await Session.Endpoint("find");
        if (!IsVisible) return;
        if (code != 0 || value.Length != 12 || !value.All(Uri.IsHexDigit))
        {
            Status.Text = code == 4 ? "More than one Switch 2 was found. Pair just one in Windows." :
                "Console not found. Keep Add device open in Windows and try step 2 again.";
            return;
        }
        if (MessageBox.Show(this, "Pair with Nintendo Switch 2 ending in " + value[^4..] +
            "? Continue only if you just selected this PC on your console. Confirm any matching Windows prompts.",
            "Pair console", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        { Status.Text = "Pairing canceled."; return; }
        writing = true;
        Status.Text = "Pairing in Windows. Keep the console awake and confirm matching prompts.";
        var result = await Session.Endpoint("pair", value);
        if (result.Code != 0) { Status.Text = "Pairing failed. Keep Bluetooth Audio open and try again."; return; }
        await CheckPc();
    }

    private async Task EnableAudio()
    {
        if (target == null || state != 15) return;
        writing = true;
        Status.Text = "Approve the administrator prompt to enable the Windows audio source.";
        int code = await Session.Setup(target, true);
        if (code == 0) await CheckPc();
        else Status.Text = Describe(code);
    }

    private void Server_Click(object sender, RoutedEventArgs e) => Open("https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0");
    private void Client_Click(object sender, RoutedEventArgs e) => Open("https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1");
    private void Settings_Click(object sender, RoutedEventArgs e) => Open("ms-settings:bluetooth");
    private async void Pair_Click(object sender, RoutedEventArgs e) => await Run(PairConsole);
    private async void Enable_Click(object sender, RoutedEventArgs e) => await Run(EnableAudio);
    private async void Check_Click(object sender, RoutedEventArgs e) => await Run(CheckPc);
    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
