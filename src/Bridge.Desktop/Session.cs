using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bridge.Transport;

namespace Bridge.Desktop;

internal sealed class Session(Action<string,string> update)
{
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim retry = new(0, 1);
    private readonly List<string> outputs = [];
    private string folder = "";
    private string FilePath(string name) => Path.Combine(folder, name);
    private bool Has(string name) => File.Exists(FilePath(name));
    private void Signal(string name) => File.WriteAllText(FilePath(name), "1");
    private static string Tool(string name) => Path.Combine(AppContext.BaseDirectory, name);
    private void Report(string phase, string detail)
    {
        // Keep only coarse state in the temporary session folder. No endpoint names or IDs.
        if (folder.Length > 0)
        {
            try { File.WriteAllText(FilePath("phase"), phase); }
            catch (IOException) { }
        }
        update(phase, detail);
    }
    public void Stop() => stop.Cancel();
    public void Retry() { if (retry.CurrentCount == 0) retry.Release(); }

    private static Process Child(string name, string argument = "")
    {
        var start = new ProcessStartInfo(Tool(name))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        if (argument.Length > 0) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException();
    }

    internal static async Task<(int Code, string Text)> Endpoint(string action, string? address = null)
    {
        using var p = Child("Endpoints.exe", action);
        if (address != null) await p.StandardInput.WriteLineAsync(address);
        p.StandardInput.Close();
        var result = p.StandardOutput.ReadToEndAsync();
        try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(action switch { "find" => 60, "pair" => 120, _ => 24 })); }
        catch (TimeoutException) { if (!p.HasExited) p.Kill(); throw; }
        return (p.ExitCode, (await result).Trim());
    }

    public static async Task<string> OutputName()
    {
        try
        {
            var (_, text) = await Endpoint("output");
            if (text.Length > 0) return text;
        }
        catch { }
        return "Windows default output";
    }

    private async Task<string> Probe()
    {
        foreach (string file in new[] { "Endpoints.exe", "AudioSession.exe", "Radio.ps1", "Profiles.ps1", "Hardware.ps1" })
            if (!File.Exists(Tool(file))) throw new InvalidOperationException("A component is missing. Extract the entire ZIP and try again.");
        var (code, text) = await Endpoint("probe");
        var devices = text.Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries);
        if (code == 4) throw new InvalidOperationException("Only one paired Switch 2 is supported at a time.");
        if (code != 0 || devices.Length == 0 || devices.Any(d => d.Length != 12 || !d.All(Uri.IsHexDigit)))
            throw new InvalidOperationException("Open Setup to pair your Nintendo Switch 2.");
        outputs.AddRange(devices.Skip(1).Distinct());
        return devices[0];
    }

    internal static async Task<int> Setup(string? target, bool enable)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = enable, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = !enable,
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (enable) start.Verb = "runas";
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", Tool("Setup.ps1"),
            "-Action", enable ? "Enable" : "Check" }) start.ArgumentList.Add(arg);
        if (target != null)
        {
            start.ArgumentList.Add("-Fingerprint");
            start.ArgumentList.Add(Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(target))));
        }
        using var process = await Task.Run(() => Process.Start(start) ?? throw new IOException());
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private Process Elevate(string target, int port)
    {
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(target)));
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = AppContext.BaseDirectory
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", Tool("Radio.ps1"),
            "-Session", id, "-Owner", Environment.ProcessId.ToString(), "-Port", port.ToString(),
            "-Fingerprint", fingerprint }) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException();
    }

    private string HostError() => (Has("error") ? File.ReadAllText(FilePath("error")) : "") switch
    {
        "Busy" => "Another app is using Bluetooth or USB/IP. Close it and retry.",
        "Radio" => "Use one USB Bluetooth radio with no unrelated functions.",
        "Input" => "Check your Bluetooth input devices before switching.",
        "Drivers" => "Open Setup to install the two required USB/IP drivers.",
        "Version" => "Install the driver versions listed in Setup.",
        "Firewall" => "Windows could not block external access to the local relay.",
        "Bind" => "Bluetooth is busy. Pause playback and end calls, then retry.",
        "Profile" => "Open Setup and enable the Switch 2 audio source.",
        "Console" => "Could not verify the paired console. Open Setup.",
        "Server" => "The local USB/IP server did not start.",
        "Attach" => "The virtual adapter did not attach. Check the USB/IP drivers.",
        _ => "Bluetooth could not switch. Open Setup to check this PC."
    };

    private async Task WaitFor(string flag, Process admin, Task? relay)
    {
        long deadline = Environment.TickCount64 + 120000;
        while (!Has(flag))
        {
            stop.Token.ThrowIfCancellationRequested();
            if (Has("error") || admin.HasExited) throw new InvalidOperationException(HostError());
            if (relay?.IsCompleted == true) throw new InvalidOperationException("The local relay stopped. Check the adapter and retry.");
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
            await Task.Delay(200, stop.Token);
        }
        stop.Token.ThrowIfCancellationRequested();
    }

    private async Task<bool> SwitchOutputs(bool connect)
    {
        bool ok = true;
        foreach (var address in outputs)
        {
            try
            {
                int attempts = connect ? 2 : 1;
                for (int i = 0; i < attempts; i++)
                {
                    var result = await Endpoint(connect ? "connect" : "disconnect", address);
                    if (result.Code == 0) break;
                    if (i + 1 == attempts) ok = false;
                    else await Task.Delay(1200);
                }
            }
            catch { ok = false; }
        }
        return ok;
    }

    private async Task Receive(string target, Process admin, Task relay)
    {
        while (!stop.IsCancellationRequested)
        {
            Report("opening", "Opening the Windows audio connection.");
            using var player = Child("AudioSession.exe");
            await player.StandardInput.WriteLineAsync(target);
            var token = stop.Token;
            var line = player.StandardOutput.ReadLineAsync();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task again = retry.WaitAsync(attempt.Token);
            try
            {
                while (!token.IsCancellationRequested && !again.IsCompleted)
                {
                    if (admin.HasExited || Has("error") || relay.IsCompleted)
                        throw new InvalidOperationException("The Bluetooth relay disconnected.");
                    await Task.WhenAny(line, again, Task.Delay(350, token));
                    if (!line.IsCompleted) continue;
                    string? state = await line;
                    if (state == null)
                    {
                        Report("waiting", "Wake the console, then select Retry.");
                        while (!again.IsCompleted && !admin.HasExited && !relay.IsCompleted)
                            await Task.WhenAny(again, Task.Delay(400, token));
                        if (!again.IsCompleted) throw new InvalidOperationException("The Bluetooth relay disconnected.");
                        break;
                    }
                    if (state == "Opened") Report("playing", "Game audio is routed to the Windows default output.");
                    else if (state is "Closed" or "Retry" or "Waiting")
                        Report("waiting", "Wake the console. If needed, select this PC under Bluetooth Audio.");
                    line = player.StandardOutput.ReadLineAsync();
                }
            }
            finally
            {
                attempt.Cancel();
                try { player.StandardInput.Close(); } catch (IOException) { }
                if (!player.HasExited)
                {
                    try { await player.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6)); }
                    catch (TimeoutException) { if (!player.HasExited) player.Kill(); }
                }
            }
        }
    }

    public async Task<string?> Run()
    {
        Process? admin = null;
        LoopbackRelay? relay = null;
        using var endRelay = new CancellationTokenSource();
        Task? pipe = null;
        bool released = false, attached = false;
        string? issue = null;
        try
        {
            Report("starting", "Checking pairing and audio outputs.");
            string console = await Probe();
            stop.Token.ThrowIfCancellationRequested();
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NS2AudioBridge", "Sessions", id);
            Directory.CreateDirectory(folder);
            var wire = Convert.FromHexString(console);
            Array.Reverse(wire);
            relay = new LoopbackRelay(wire);
            relay.Listen();
            Report("starting", "Approve the Windows administrator prompt.");
            admin = await Task.Run(() => Elevate(console, relay.Port));
            Report("starting", "Checking the adapter and input devices.");
            await WaitFor("route", admin, null);
            string[] route = File.ReadAllText(FilePath("route")).Split(' ');
            pipe = relay.RunAsync(route[0], Convert.ToUInt32(route[1], 16), endRelay.Token, route.Length == 3 && route[2] == "vendor");
            released = outputs.Count > 0;
            if (released)
            {
                Report("starting", "Temporarily disconnecting Bluetooth audio.");
                if (!await SwitchOutputs(false)) throw new InvalidOperationException("Pause Bluetooth audio and end calls, then retry.");
            }
            stop.Token.ThrowIfCancellationRequested();
            Report("starting", "Switching Bluetooth. Devices will disconnect briefly.");
            Signal("released");
            await WaitFor("ready", admin, pipe);
            attached = true;
            if (released)
            {
                Report("starting", "Reconnecting Bluetooth audio.");
                if (!await SwitchOutputs(true)) Report("starting", "Headphones are offline. Using the current output.");
            }
            await Receive(console, admin, pipe);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { issue = "Administrator prompt canceled. Bluetooth is unchanged."; }
        catch (InvalidOperationException e) { issue = e.Message; }
        catch (TimeoutException) { issue = "The device timed out. Try again."; }
        catch (Exception e) { issue = "Could not start · " + e.GetType().Name; }
        finally
        {
            Report("stopping", "Restoring your Bluetooth devices. Please wait.");
            if (admin != null)
            {
                if (attached && !admin.HasExited && released) await SwitchOutputs(false);
                try { Signal("stop"); }
                catch (IOException) { issue = "Could not stop the session. Check Bluetooth in Windows Settings."; }
                try { await admin.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(110)); }
                catch (TimeoutException) { issue = "Restoration is taking longer than expected. Check Windows Settings."; }
                if (!Has("restored")) issue = "Could not confirm recovery. Check Bluetooth in Windows Settings.";
                if (released && admin.HasExited && !await SwitchOutputs(true))
                    issue = "Reconnect your Bluetooth audio device in Windows Settings.";
                admin.Dispose();
            }
            await endRelay.CancelAsync();
            relay?.Dispose();
            if (pipe != null) { try { await pipe; } catch { } }
            if (folder.Length > 0 && (admin == null || Has("restored")))
            {
                try
                {
                    foreach (string file in new[] { "route","released","ready","stop","restored","error","phase" })
                        File.Delete(FilePath(file));
                    Directory.Delete(folder);
                }
                catch (IOException) { }
            }
        }
        return issue;
    }
}
