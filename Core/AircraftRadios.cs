using System.Buffers.Binary;
using System.Globalization;

namespace SkyControl;

public sealed record RadioPair(uint ActiveHz, uint StandbyHz);
public sealed record AircraftRadios(RadioPair Com1, RadioPair Com2, bool? LandingLights = null)
{
    public const int PacketSize = 72;
    public static AircraftRadios? Decode(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < PacketSize || BinaryPrimitives.ReadUInt32LittleEndian(packet) is not (72 or 80) ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[8..]) != 8 ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[12..]) != 2 ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[20..]) != 2 ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[24..]) != 0 ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[36..]) is not (4 or 5))
            return null;
        uint a1 = ReadHz(packet[40..]), s1 = ReadHz(packet[48..]), a2 = ReadHz(packet[56..]), s2 = ReadHz(packet[64..]);
        bool? lights = null;
        if (BinaryPrimitives.ReadInt32LittleEndian(packet[36..]) == 5)
        {
            if (packet.Length < 80 || BinaryPrimitives.ReadUInt32LittleEndian(packet) != 80) return null;
            double value = BinaryPrimitives.ReadDoubleLittleEndian(packet[72..]);
            if (double.IsFinite(value)) lights = value != 0;
        }
        return new AircraftRadios(new RadioPair(a1, s1), new RadioPair(a2, s2), lights);
    }

    private static uint ReadHz(ReadOnlySpan<byte> bytes)
    {
        double value = BinaryPrimitives.ReadDoubleLittleEndian(bytes);
        return double.IsFinite(value) && value is >= 118_000_000 and <= 136_995_000 ? (uint)Math.Round(value) : 0;
    }

    public static string Display(uint hz) => hz == 0 ? "—" : (hz / 1_000_000d).ToString("000.000", CultureInfo.InvariantCulture);

    public static bool TryParseChannel(string text, out uint hz)
    {
        hz = 0;
        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal mhz))
            return false;
        decimal channel = mhz * 1000;
        if (channel is < 118000 or > 136990 || decimal.Truncate(channel) != channel ||
            (int)channel % 25 is not (0 or 5 or 10 or 15)) return false;
        hz = (uint)channel * 1000;
        return true;
    }
}

