using System.Buffers.Binary;

namespace Bridge.Protocol;

/// <summary>
/// Tracks one console on a single controller. Deliver HCI events and ACL transfers
/// in order, without H4 type bytes. Serialize calls and reset on controller reset.
/// </summary>
public sealed class Ns2MediaPolicy
{
    // The caller selects the console locally. Never infer it from nearby devices.
    private readonly byte[] target;
    private int handle = -1;
    private bool encrypted;
    private enum Step { Signal, SignalReply, Set, SetReply, Open, OpenReply, Media, MediaReply, Config, Done }
    private Step step = Step.Done;
    private int initiator, identifier, scid, localSignal, remoteSignal, remoteMedia, transaction;
    private readonly byte[] prefix = new byte[24];
    private int received, size;

    /// <param name="address">Six bytes in HCI wire order.</param>
    public Ns2MediaPolicy(ReadOnlySpan<byte> address)
    {
        if (address.Length != 6 || address.IndexOfAnyExcept((byte)0) < 0 ||
            address.IndexOfAnyExcept((byte)255) < 0)
            throw new ArgumentException("Expected a single verified Bluetooth device.");
        target = address.ToArray();
    }

    private static int U16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt16LittleEndian(b);

    public void Reset()
    {
        handle = -1;
        encrypted = false;
        step = Step.Done;
        received = size = 0;
    }

    public void Event(ReadOnlySpan<byte> e)
    {
        if (e.Length < 2 || e.Length != e[1] + 2) { Reset(); return; }
        if (e[0] == 3 && e.Length == 13 && e[2] == 0)
        {
            int h = U16(e[3..]);
            bool ours = e[11] == 1 && e.Slice(5, 6).SequenceEqual(target);
            if (h == handle || ours)
            {
                handle = ours && h <= 0xeff ? h : -1;
                step = Step.Signal;
                encrypted = e[12] is 1 or 2;
            }
        }
        else if (e[0] == 0x3e && e.Length >= 6 && e[2] is 1 or 10 or 0x29 &&
                 e[3] == 0 && U16(e[4..]) == handle) handle = -1;
        else if (e.Length >= 5 && U16(e[3..]) == handle)
        {
            if (e[0] == 5 && e[2] == 0) handle = -1;
            if (e[0] is 8 or 0x59)
            {
                encrypted = e.Length >= 6 && e[2] == 0 && e[5] is 1 or 2;
                if (!encrypted) step = Step.Done;
            }
        }
    }

    // USB input can split or concatenate HCI packets. Retain at most 24 bytes.
    public void Inbound(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int n = Math.Min(data.Length, (size == 0 ? 4 : size) - received);
            if (received < prefix.Length)
                data[..Math.Min(n, prefix.Length - received)].CopyTo(prefix.AsSpan(received));
            data = data[n..];
            received += n;
            if (received == 4 && size == 0) size = 4 + U16(prefix.AsSpan(2));
            if (received == size)
            {
                Process(prefix.AsSpan(0, Math.Min(size, prefix.Length)), 1);
                received = size = 0;
            }
        }
    }

    /// <summary>
    /// Returns the input instance for pass-through traffic. On a match, only
    /// the four-byte option in a same-length copy is replaced.
    /// </summary>
    public byte[] Outbound(byte[] original)
    {
        ReadOnlySpan<byte> packets = original;
        // Only accept whole HCI packets. Never guess an offset in an unknown transfer.
        for (int i = 0; i < packets.Length;)
        {
            if (packets.Length - i < 4 || U16(packets[(i + 2)..]) > packets.Length - i - 4)
            { step = Step.Done; return original; }
            i += 4 + U16(packets[(i + 2)..]);
        }
        int selected = -1;
        while (!packets.IsEmpty)
        {
            int length = 4 + U16(packets[2..]);
            if (Process(packets[..length], 0)) selected = original.Length - packets.Length;
            packets = packets[length..];
        }
        if (selected < 0) return original;
        // L2CAP Flush Timeout (96 ms) -> MTU (672 bytes), little-endian.
        byte[] wire = (byte[])original.Clone();
        ReadOnlySpan<byte> mtu = [0x01, 0x02, 0xa0, 0x02];
        mtu.CopyTo(wire.AsSpan(selected + 16));
        return wire;
    }

    private bool Process(ReadOnlySpan<byte> packet, int direction)
    {
        if (step == Step.Done || !encrypted || (U16(packet) & 0xfff) != handle) return false;
        // Only complete, point-to-point, basic-mode PDUs with the observed PB flags.
        if ((U16(packet) >> 12) != direction * 2 || packet.Length < 8)
        { step = Step.Done; return false; }
        int cid = U16(packet[6..]);
        if (cid != 1 && (step < Step.Set || cid != (direction == 1 ? localSignal : remoteSignal))) return false;
        if (U16(packet[2..]) != packet.Length - 4 || U16(packet[4..]) != packet.Length - 8)
        { step = Step.Done; return false; }
        var body = packet[8..];
        if (cid == 1 && direction == 0 && step == Step.Config && body.Length >= 1 && body[0] == 4)
        {
            step = Step.Done;
            return body.Length == 12 && body[1] != 0 && U16(body[2..]) == 8 &&
                   U16(body[4..]) == remoteMedia && body[6..].SequenceEqual<byte>([0, 0, 2, 2, 0x60, 0]);
        }
        if (cid == 1) Signaling(body, direction);
        else Avdtp(body, direction);
        return false;
    }

    private void Signaling(ReadOnlySpan<byte> b, int d)
    {
        if (b.Length < 4 || b[1] == 0 || U16(b[2..]) != b.Length - 4)
        { step = Step.Done; return; }
        if (b[0] == 2 && b.Length == 8 && U16(b[4..]) == 25)
        {
            if (step == Step.Signal) initiator = d;
            else if (step != Step.Media || d != initiator) { step = Step.Done; return; }
            scid = U16(b[6..]);
            if (scid < 64) { step = Step.Done; return; }
            identifier = b[1];
            step = step == Step.Signal ? Step.SignalReply : Step.MediaReply;
        }
        else if (b[0] == 3 && step is Step.SignalReply or Step.MediaReply &&
                 b[1] == identifier && d != initiator)
        {
            if (b.Length != 12 || U16(b[6..]) != scid) { step = Step.Done; return; }
            if (U16(b[8..]) == 1) return; // Pending
            int dcid = U16(b[4..]);
            if (dcid < 64 || U16(b[8..]) != 0 || U16(b[10..]) != 0) { step = Step.Done; return; }
            int local = initiator == 1 ? dcid : scid;
            int remote = initiator == 1 ? scid : dcid;
            if (step == Step.SignalReply)
            {
                localSignal = local;
                remoteSignal = remote;
                step = Step.Set;
            }
            else
            {
                remoteMedia = remote;
                step = local != localSignal && remote != remoteSignal ? Step.Config : Step.Done;
            }
        }
        else if (b[0] is 6 or 7 && b.Length == 8 && step >= Step.Set)
        {
            // A Disconnect Response echoes the request's CID order.
            bool localRequest = (b[0] == 6) == (d == 0);
            if (U16(b[(localRequest ? 4 : 6)..]) == remoteSignal ||
                U16(b[(localRequest ? 6 : 4)..]) == localSignal || step >= Step.MediaReply)
                step = Step.Done;
        }
    }

    private void Avdtp(ReadOnlySpan<byte> b, int d)
    {
        if (b.Length < 2 || (b[0] & 12) != 0) { step = Step.Done; return; }
        if (b[1] is 8 or 10) { step = Step.Done; return; }
        if (b[1] is not (3 or 6)) return;
        byte acceptor = (byte)(initiator == 1 ? 0x90 : 4);
        if (d == initiator && (b[0] & 3) == 0)
        {
            transaction = b[0] >> 4;
            if (step == Step.Set && b[1] == 3 && b.Length == 16 && b[2] == acceptor &&
                b[3] == (0x94 - acceptor) && b[4..].SequenceEqual<byte>(
                    [1, 0, 7, 6, 0, 0, 0x11, 0x15, 15, 53, 8, 0]))
                step = Step.SetReply;
            else if (step == Step.Open && b[1] == 6 && b.Length == 3 && b[2] == acceptor)
                step = Step.OpenReply;
            else step = Step.Done;
        }
        else if (d != initiator && b.Length == 2 && b[0] == (transaction << 4 | 2))
        {
            if (step == Step.SetReply && b[1] == 3) step = Step.Open;
            else if (step == Step.OpenReply && b[1] == 6) step = Step.Media;
            else step = Step.Done;
        }
        else step = Step.Done;
    }
}
