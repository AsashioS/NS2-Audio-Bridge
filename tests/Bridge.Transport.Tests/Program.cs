using System.Buffers.Binary;
using Bridge.Transport;

static void Put(byte[] bytes, int offset, uint n) =>
    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), n);

static void Check(bool ok)
{
    if (!ok) throw new InvalidDataException("Unexpected transport behavior");
}

static LoopbackRelay Open(byte[] target, bool vendor = false)
{
    var relay = new LoopbackRelay(target, vendor);
    byte[] request = new byte[40], response = new byte[312];
    Put(request, 0, 0x01118003);
    "7-9"u8.CopyTo(request.AsSpan(8));
    Put(response, 288, 7);
    Put(response, 292, 9);
    Put(response, 296, 3);
    Put(response, 300, 123);
    try { relay.VerifyImport("7-9", 124, request, response); throw new Exception("Wrong product"); }
    catch (InvalidDataException) { }
    relay.VerifyImport("7-9", 123, request, response);
    return relay;
}

static async Task<byte[]> Pump(LoopbackRelay relay, bool up, byte[] data)
{
    using var input = new MemoryStream(data);
    using var output = new MemoryStream();
    try
    {
        if (up) await relay.SubmitAsync(input, output, default);
        else await relay.CompleteAsync(input, output, default);
    }
    catch (EndOfStreamException) { }
    return output.ToArray();
}

static byte[] Header(uint command, uint sequence, uint direction, uint endpoint, uint size)
{
    var data = new byte[48];
    Put(data, 0, command);
    Put(data, 4, sequence);
    Put(data, 8, 7 << 16 | 9);
    Put(data, 12, direction);
    Put(data, 16, endpoint);
    Put(data, 24, size);
    Put(data, 32, uint.MaxValue);
    return data;
}

using var test = Open([1,2,3,4,5,6], true);
var read = Header(1, 1, 1, 0, 4);
Convert.FromHexString("C201007010250400").CopyTo(read, 40);
using var standard = Open([1,2,3,4,5,6]);
Check((await Pump(standard, true, read)).SequenceEqual(read));
byte[] normalized = [.. read];
normalized[40] = 0xde;
Check((await Pump(test, true, read)).SequenceEqual(normalized));
byte[] reply = [.. Header(3, 1, 0, 0, 4), 1, 2, 3, 4];
Check((await Pump(test, false, reply)).SequenceEqual(reply));
read[44]++;
Put(read, 4, 2);
Check((await Pump(test, true, read)).SequenceEqual(read));
var unlink = Header(2, 3, 0, 0, 0);
Put(unlink, 20, 2);
Check((await Pump(test, true, unlink)).SequenceEqual(unlink));
var cancelled = Header(4, 3, 0, 0, 0);
Put(cancelled, 20, unchecked((uint)-104));
Check((await Pump(test, false, cancelled)).SequenceEqual(cancelled));
try { await Pump(test, false, Header(3, 2, 0, 0, 0)); throw new Exception("Late completion"); }
catch (InvalidDataException) { }
Put(read, 8, 0);
try { await Pump(test, true, read); throw new Exception("Wrong device"); }
catch (InvalidDataException) { }
Console.WriteLine("PASS: import, setup, completion, unlink and device isolation");

// Optional local regression stream. Never log input bytes or device addresses.
if (args is not ["--replay"]) return;
using var reader = new BinaryReader(Console.OpenStandardInput());
LoopbackRelay? active = null;
uint count = 0;
int outgoing = 0, edits = 0;
while (true)
{
    int op = reader.ReadByte();
    if (op == 255) break;
    byte[] body = reader.ReadBytes(reader.ReadUInt16());
    if (op == 0) { active?.Dispose(); active = Open(body); continue; }
    if (op == 5) continue;
    bool inbound = op is 1 or 2;
    byte[] header = Header(1, ++count, inbound ? 1u : 0, op == 1 ? 1u : 2, inbound ? 4096 : (uint)body.Length);
    var up = await Pump(active!, true, inbound ? header : [..header, ..body]);
    if (!inbound) outgoing++;
    if (op == 4)
    {
        edits++;
        Convert.FromHexString("0102A002").CopyTo(body, 16);
    }
    Check(up.SequenceEqual(inbound ? header : (byte[])[..header, ..body]));
    var response = Header(3, count, 0, 0, (uint)body.Length);
    byte[] down = inbound ? [..response, ..body] : response;
    Check((await Pump(active!, false, down)).SequenceEqual(down));
}
active?.Dispose();
Console.WriteLine($"PASS: {count} transfers, {outgoing} outbound packets, {edits} edits");
