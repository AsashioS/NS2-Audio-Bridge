using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Bridge.Protocol;

namespace Bridge.Transport;

/// <summary>One USB/IP import. The Windows host supplies the physical identity after preflight.</summary>
public sealed class LoopbackRelay : IDisposable
{
    public const int ServerPort = 43240;
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly Ns2MediaPolicy policy;
    private readonly object gate = new();
    private readonly List<byte> events = [];
    private readonly ConcurrentDictionary<uint, Transfer> pending = new();
    private readonly record struct Transfer(uint Pipe, int Size, uint? Cancel);
    private uint deviceId;
    private bool restoreVendorSetup;
    private int changes;
    public int Changes => Volatile.Read(ref changes);
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public LoopbackRelay(ReadOnlySpan<byte> address, bool restoreVendorSetup = false)
    {
        policy = new(address);
        this.restoreVendorSetup = restoreVendorSetup;
    }

    public void Listen() => listener.Start(1);
    public void Dispose() => listener.Stop();

    internal static uint Read32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    internal static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("Unexpected USB/IP frame.");
    }

    private static async Task<byte[]> Read(Stream stream, int length, CancellationToken ct)
    {
        if (length == 0) return [];
        Require(length is > 0 and <= 8 * 1024 * 1024);
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, ct);
        return bytes;
    }

    internal void VerifyImport(string bus, uint product, byte[] request, byte[] response)
    {
        Require(request.Length == 40 && Read32(request, 0) == 0x01118003 && Read32(request, 4) == 0 &&
                Encoding.ASCII.GetString(request, 8, 32).TrimEnd('\0') == bus);
        Require(response.Length == 312 && Read32(response, 300) == product && Read32(response, 296) is 2 or 3 or 5 or 6);
        uint b = Read32(response, 288), d = Read32(response, 292);
        Require(b is > 0 and <= 65535 && d is > 0 and <= 65535 && $"{b}-{d}" == bus);
        deviceId = b << 16 | d;
    }

    public async Task RunAsync(string bus, uint product, CancellationToken ct, bool vendorSetup = false)
    {
        restoreVendorSetup = vendorSetup;
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshake.CancelAfter(TimeSpan.FromSeconds(90));
        var token = handshake.Token;
        using var client = await listener.AcceptTcpClientAsync(token);
        listener.Stop();
        client.NoDelay = true;
        var host = client.GetStream();
        var request = await Read(host, 40, token);
        Require(Read32(request, 0) == 0x01118003 && Read32(request, 4) == 0 &&
                Encoding.ASCII.GetString(request, 8, 32).TrimEnd('\0') == bus);
        using var server = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await server.ConnectAsync(IPAddress.Loopback, ServerPort, token);
        var device = server.GetStream();
        await device.WriteAsync(request, token);
        byte[] status = await Read(device, 8, token);
        Require(Read32(status, 0) == 0x01110003 && Read32(status, 4) == 0);
        byte[] response = await Read(device, 312, token);
        VerifyImport(bus, product, request, response);
        await host.WriteAsync(status, token);
        await host.WriteAsync(response, token);
        handshake.CancelAfter(Timeout.Infinite);
        var up = SubmitAsync(host, device, token);
        var down = CompleteAsync(device, host, token);
        var first = await Task.WhenAny(up, down);
        await handshake.CancelAsync();
        try { await Task.WhenAll(up, down); }
        catch { await first; }
    }

    private void FeedEvents(byte[] body)
    {
        events.AddRange(body);
        while (events.Count >= 2 && events.Count >= events[1] + 2)
        {
            int size = events[1] + 2;
            policy.Event(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(events)[..size]);
            events.RemoveRange(0, size);
        }
    }

    internal async Task SubmitAsync(Stream host, Stream device, CancellationToken ct)
    {
        while (true)
        {
            byte[] header = await Read(host, 48, ct);
            uint command = Read32(header, 0), seq = Read32(header, 4);
            Require(command is 1 or 2 && pending.Count < 4096);
            if (command == 2)
            {
                Require(pending.TryAdd(seq, new(0, 0, Read32(header, 20))));
                await device.WriteAsync(header, ct);
                continue;
            }
            uint dir = Read32(header, 12), ep = Read32(header, 16);
            Require(deviceId != 0 && Read32(header, 8) == deviceId && dir <= 1 && ep <= 15);
            int size = (int)Read32(header, 24), iso = (int)Read32(header, 32);
            Require(size is >= 0 and <= 4194304 && iso is >= -1 and <= 65536);
            var body = await Read(host, (dir == 0 ? size : 0) + Math.Max(iso, 0) * 16, ct);
            if (restoreVendorSetup && ep == 0 && size == 4 && iso <= 0)
                AdapterSetup.Restore(header, dir);
            lock (gate)
            {
                if (ep == 0 && dir == 0 && header[40] == 0x20 && body.AsSpan().SequenceEqual<byte>([3, 12, 0]))
                {
                    policy.Reset();
                    events.Clear();
                }
                if (ep == 2 && dir == 0 && iso <= 0)
                {
                    var wire = policy.Outbound(body);
                    if (!ReferenceEquals(wire, body)) Interlocked.Increment(ref changes);
                    body = wire;
                }
            }
            Require(pending.TryAdd(seq, new(ep | dir << 7, size, null)));
            await device.WriteAsync(header, ct);
            if (body.Length != 0) await device.WriteAsync(body, ct);
        }
    }

    internal async Task CompleteAsync(Stream device, Stream host, CancellationToken ct)
    {
        while (true)
        {
            var header = await Read(device, 48, ct);
            Require(pending.TryRemove(Read32(header, 4), out var transfer));
            int status = (int)Read32(header, 20);
            if (transfer.Cancel is uint target)
            {
                Require(Read32(header, 0) == 4);
                if (status == -104) pending.TryRemove(target, out _);
                await host.WriteAsync(header, ct);
                continue;
            }
            int got = (int)Read32(header, 24), iso = (int)Read32(header, 32);
            Require(Read32(header, 0) == 3 && got >= 0 && got <= transfer.Size && iso is >= -1 and <= 65536);
            byte[] body = await Read(device, (transfer.Pipe >= 128 ? got : 0) + 16 * Math.Max(iso, 0), ct);
            if (status == 0 && got > 0 && iso <= 0)
            {
                lock (gate)
                {
                    if (transfer.Pipe == 0x81) FeedEvents(body);
                    if (transfer.Pipe == 0x82) policy.Inbound(body);
                }
            }
            await host.WriteAsync(header, ct);
            if (body.Length != 0) await host.WriteAsync(body, ct);
        }
    }
}
