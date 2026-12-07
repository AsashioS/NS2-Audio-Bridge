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

    private static async Task<(int Code, string Text)> Endpoint(string action, string? address = null)
    {
        using var p = Child("Endpoints.exe", action);
        if (address != null) await p.StandardInput.WriteLineAsync(address);
        p.StandardInput.Close();
        var result = p.StandardOutput.ReadToEndAsync();
        try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(24)); }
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
        return "Windows 默认输出";
    }

    private async Task<string> Probe()
    {
        foreach (string file in new[] { "Endpoints.exe", "AudioSession.exe", "Radio.ps1", "Profiles.ps1", "adapter.local.json" })
            if (!File.Exists(Tool(file))) throw new InvalidOperationException("缺少运行组件或本机适配器配置");
        var (code, text) = await Endpoint("probe");
        var devices = text.Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries);
        if (code == 4) throw new InvalidOperationException("检测到多台已配对的 Switch 2");
        if (code != 0 || devices.Length == 0 || devices.Any(d => d.Length != 12 || !d.All(Uri.IsHexDigit)))
            throw new InvalidOperationException("请先在 Windows 中配对 Nintendo Switch 2");
        outputs.AddRange(devices.Skip(1).Distinct());
        return devices[0];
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
        "Busy" => "蓝牙适配器或 USB/IP 正在被其他程序使用",
        "Radio" => "未找到匹配本机配置的蓝牙适配器",
        "Input" => "无法确认蓝牙输入设备的重连状态",
        "Drivers" => "请检查 USB/IP 组件是否已安装",
        "Firewall" => "请检查本机 USB/IP 防火墙规则",
        "Bind" => "蓝牙设备正被占用，请暂停播放和通话再试",
        "Profile" => "Windows 蓝牙音源未就绪",
        "Console" => "未能确认已配对的 Switch 2",
        "Server" => "本机 USB/IP 服务未就绪",
        "Attach" => "虚拟蓝牙接入失败",
        _ => "蓝牙切换未完成，请检查本机配置"
    };

    private async Task WaitFor(string flag, Process admin, Task? relay)
    {
        long deadline = Environment.TickCount64 + 120000;
        while (!Has(flag))
        {
            stop.Token.ThrowIfCancellationRequested();
            if (Has("error") || admin.HasExited) throw new InvalidOperationException(HostError());
            if (relay?.IsCompleted == true) throw new InvalidOperationException("本机转发连接已关闭");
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
            Report("opening", "正在打开 Windows 音频接收");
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
                        throw new InvalidOperationException("蓝牙转发已中断");
                    await Task.WhenAny(line, again, Task.Delay(350, token));
                    if (!line.IsCompleted) continue;
                    string? state = await line;
                    if (state == null)
                    {
                        Report("waiting", "音源暂时不可用，唤醒主机后点重试");
                        while (!again.IsCompleted && !admin.HasExited && !relay.IsCompleted)
                            await Task.WhenAny(again, Task.Delay(400, token));
                        if (!again.IsCompleted) throw new InvalidOperationException("蓝牙转发已中断");
                        break;
                    }
                    if (state == "Opened") Report("playing", "游戏声音由 Windows 默认输出播放");
                    else if (state is "Closed" or "Retry" or "Waiting")
                        Report("waiting", "请唤醒主机，必要时在蓝牙音频中选择这台电脑");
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
            Report("starting", "正在检查配对和音频输出");
            string console = await Probe();
            stop.Token.ThrowIfCancellationRequested();
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NS2AudioBridge", "Sessions", id);
            Directory.CreateDirectory(folder);
            var wire = Convert.FromHexString(console);
            Array.Reverse(wire);
            relay = new LoopbackRelay(wire);
            relay.Listen();
            Report("starting", "请确认 Windows 管理员权限提示");
            admin = await Task.Run(() => Elevate(console, relay.Port));
            Report("starting", "正在检查蓝牙适配器和输入设备");
            await WaitFor("route", admin, null);
            string[] route = File.ReadAllText(FilePath("route")).Split(' ');
            pipe = relay.RunAsync(route[0], Convert.ToUInt32(route[1], 16), endRelay.Token);
            released = outputs.Count > 0;
            if (released)
            {
                Report("starting", "正在暂时断开蓝牙音频输出");
                if (!await SwitchOutputs(false)) throw new InvalidOperationException("请暂停蓝牙音频或通话后重试");
            }
            stop.Token.ThrowIfCancellationRequested();
            Report("starting", "正在切换蓝牙，外设会短暂断开");
            Signal("released");
            await WaitFor("ready", admin, pipe);
            attached = true;
            if (released)
            {
                Report("starting", "正在重新连接蓝牙音频输出");
                if (!await SwitchOutputs(true)) Report("starting", "耳机未自动连接，将使用当前输出");
            }
            await Receive(console, admin, pipe);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { issue = "已取消管理员授权，蓝牙未切换"; }
        catch (InvalidOperationException e) { issue = e.Message; }
        catch (TimeoutException) { issue = "等待设备超时，请稍后重试"; }
        catch (Exception e) { issue = "启动失败 · " + e.GetType().Name; }
        finally
        {
            Report("stopping", "正在恢复常规蓝牙，请稍候");
            if (admin != null)
            {
                if (attached && !admin.HasExited && released) await SwitchOutputs(false);
                try { Signal("stop"); }
                catch (IOException) { issue = "结束信号写入失败，请检查蓝牙状态"; }
                try { await admin.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(110)); }
                catch (TimeoutException) { issue = "恢复时间较长，请检查 Windows 蓝牙状态"; }
                if (!Has("restored")) issue = "未确认蓝牙恢复，请检查 Windows 设备状态";
                if (released && admin.HasExited && !await SwitchOutputs(true))
                    issue = "请在 Windows 中重新连接蓝牙音频输出";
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
