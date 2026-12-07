// Built against the Windows SDK and the system .NET Framework WinRT projection.
using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

static class AudioSession
{
    static readonly ManualResetEvent Stop = new ManualResetEvent(false);
    static readonly ManualResetEvent Found = new ManualResetEvent(false);
    static string id;

    static bool Matches(string value, string address)
    {
        return value != null && value.Replace(":", "").Replace("-", "")
            .IndexOf(address, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    [MTAThread]
    static int Main()
    {
        try
        {
            string target = Console.ReadLine();
            ulong parsed;
            if (target == null || target.Length != 12 ||
                !ulong.TryParse(target, System.Globalization.NumberStyles.HexNumber, null, out parsed)) return 2;
            Task.Run(() => { Console.ReadLine(); Stop.Set(); });
            const string address = "System.Devices.Aep.DeviceAddress";
            var watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector(), new[] { address });
            watcher.Added += (s, d) => {
                object value;
                if (Matches(d.Id, target) || (d.Properties.TryGetValue(address, out value) && Matches(value as string, target)))
                {
                    Interlocked.CompareExchange(ref id, d.Id, null);
                    Found.Set();
                }
            };
            watcher.Start();
            try
            {
                int result = WaitHandle.WaitAny(new WaitHandle[] { Stop, Found }, 15000);
                if (result == 0) return 0;
                if (result != 1) return 3;
                using (var connection = AudioPlaybackConnection.TryCreateFromId(id))
                {
                    if (connection == null) return 4;
                    connection.StateChanged += (s, e) => {
                        try { Console.WriteLine(s.State.ToString()); } catch (ObjectDisposedException) { }
                    };
                    connection.StartAsync().AsTask().GetAwaiter().GetResult();
                    Console.WriteLine("Waiting");
                    var opened = connection.OpenAsync().AsTask().GetAwaiter().GetResult();
                    Console.WriteLine(connection.State.ToString());
                    if (opened.Status != AudioPlaybackConnectionOpenResultStatus.Success) Console.WriteLine("Retry");
                    Stop.WaitOne();
                }
            }
            finally { watcher.Stop(); }
            return 0;
        }
        catch (Exception) { return 5; }
    }
}
