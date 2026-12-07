using System.Buffers.Binary;

namespace Bridge.Transport;

// The virtual hub can normalize vendor setup types to an endpoint request.
// Only restore the known four-byte initialization transfers on the selected adapter.
internal static class AdapterSetup
{
    internal static void Restore(Span<byte> header, uint direction)
    {
        var setup = header.Slice(40, 8);
        bool read = direction == 1;
        if (setup[0] != (read ? 0xc2 : 0x42) || setup[1] != (read ? 1 : 2) ||
            BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]) != 4 ||
            setup[4] is 0x81 or 0x82 or 2 or 0x83 or 3 or 0x8a or 10) return;
        uint register = (uint)BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]) << 16 |
                        BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]);
        if (read ? register is 0x70002510 or 0x74000A08
                 : register is 0x74011890 or 0x74013EC8 or 0x70002610 or 0x74000024 or 0x74000A0C)
            setup[0] = read ? (byte)0xde : (byte)0x5e;
    }
}
