using Bridge.Protocol;

// Synthetic HCI fixtures. No radio, registry, captures or test packages required.
static class Program
{
    static readonly byte[] Target = [1, 2, 3, 4, 5, 6];
    static readonly byte[] Connection = [3, 11, 0, 7, 0, .. Target, 1, 0];
    static readonly byte[] Encrypted = [8, 4, 0, 7, 0, 1];
    static readonly byte[] Flush = [2, 2, 0x60, 0];
    static readonly byte[] Mtu = [1, 2, 0xa0, 2];
    static int checks;

    static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(scenario);
        checks++;
    }

    static byte[] Acl(bool inbound, byte cid, params byte[] body) =>
        [7, inbound ? (byte)0x20 : (byte)0, (byte)(body.Length + 4), 0,
         (byte)body.Length, 0, cid, 0, .. body];

    static byte[] Config(byte cid, byte[] option) =>
        Acl(false, 1, [4, 3, 8, 0, cid, 0, 0, 0, .. option]);

    static Ns2MediaPolicy Negotiate(bool incoming = true, bool split = false,
        bool encrypted = true, bool wrongDevice = false, byte bitpool = 53)
    {
        var policy = new Ns2MediaPolicy(Target);
        byte[] connected = [.. Connection];
        if (wrongDevice) connected[5]++;
        policy.Event(connected);
        if (encrypted) policy.Event(Encrypted);

        void Send(bool inbound, byte cid, params byte[] data)
        {
            byte[] packet = Acl(inbound, cid, data);
            if (!inbound)
            {
                if (policy.Outbound(packet) != packet) throw new Exception("Unexpected signaling edit");
            }
            else if (split)
            {
                for (int i = 0; i < packet.Length; i++)
                    policy.Inbound(packet.AsSpan(i, 1));
            }
            else policy.Inbound(packet);
        }

        byte local = 0x40, remote = 0x50;
        byte src = incoming ? remote : local, dst = incoming ? local : remote;
        byte acceptor = incoming ? (byte)0x90 : (byte)4;
        Send(incoming, 1, 2, 1, 4, 0, 25, 0, src, 0);
        Send(!incoming, 1, 3, 1, 8, 0, dst, 0, src, 0, 0, 0, 0, 0);
        Send(incoming, dst, 0x10, 3, acceptor, (byte)(0x94 - acceptor),
            1, 0, 7, 6, 0, 0, 0x11, 0x15, 15, bitpool, 8, 0);
        Send(!incoming, src, 0x12, 3);
        Send(incoming, dst, 0x20, 6, acceptor);
        Send(!incoming, src, 0x22, 6);
        src++;
        dst++;
        Send(incoming, 1, 2, 2, 4, 0, 25, 0, src, 0);
        Send(!incoming, 1, 3, 2, 8, 0, dst, 0, src, 0, 0, 0, 0, 0);
        return policy;
    }

    static void Main()
    {
        byte[] request = Config(0x51, Flush), expected = Config(0x51, Mtu);
        foreach (bool incoming in new[] { true, false })
        foreach (bool split in new[] { true, false })
        {
            var policy = Negotiate(incoming, split);
            Check(policy.Outbound(request).SequenceEqual(expected), "MTU substitution");
            Check(request.SequenceEqual(Config(0x51, Flush)), "caller buffer unchanged");
            Check(policy.Outbound(request) == request, "only once per negotiation");
        }

        Check(Negotiate(wrongDevice: true).Outbound(request) == request, "other peer");
        Check(Negotiate(encrypted: false).Outbound(request) == request, "no encryption");
        Check(Negotiate(bitpool: 48).Outbound(request) == request, "different SBC parameters");
        byte[] signal = Config(0x50, Flush);
        Check(Negotiate().Outbound(signal) == signal, "signaling channel");
        byte[] different = Config(0x51, [2, 2, 1, 0]);
        Check(Negotiate().Outbound(different) == different, "different timeout");
        byte[] malformed = [.. request, 0];
        Check(Negotiate().Outbound(malformed) == malformed, "truncated trailing header");
        byte[] other = [.. request];
        other[0]++;
        byte[] combined = [.. other, .. request, .. other];
        Check(Negotiate().Outbound(combined).SequenceEqual((byte[])[.. other, .. expected, .. other]),
            "adjacent transfers unaffected");

        var reset = Negotiate();
        reset.Reset();
        Check(reset.Outbound(request) == request, "controller reset");
        foreach (byte[] evt in new byte[][] {
            [5, 4, 0, 7, 0, 0x13], [8, 4, 0, 7, 0, 0], [0x3e, 4, 1, 0, 7, 0],
            [3, 11, 0, 7, 0, 6, 5, 4, 3, 2, 1, 1, 1] })
        {
            var policy = Negotiate();
            policy.Event(evt);
            Check(policy.Outbound(request) == request, "disconnect, encryption loss or handle reuse");
        }
        Console.WriteLine($"PASS: {checks} protocol checks");
    }
}
