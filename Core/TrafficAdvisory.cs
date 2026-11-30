using System.Buffers.Binary;

namespace SkyControl;

public sealed record TrafficAircraft(uint Id, double Latitude, double Longitude, double AltitudeFeet, bool OnGround = false)
{
    public static TrafficAircraft? Decode(ReadOnlySpan<byte> packet)
    {
        const int packetSize = 72;
        if (packet.Length < packetSize ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet) != packetSize ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet[8..]) != 9 ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet[12..]) != 4 ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet[20..]) != 4 ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet[36..]) != 4) return null;
        double lat = BinaryPrimitives.ReadDoubleLittleEndian(packet[40..]);
        double lon = BinaryPrimitives.ReadDoubleLittleEndian(packet[48..]);
        double altitude = BinaryPrimitives.ReadDoubleLittleEndian(packet[56..]);
        double onGround = BinaryPrimitives.ReadDoubleLittleEndian(packet[64..]);
        return double.IsFinite(onGround) && double.IsFinite(lat) && double.IsFinite(lon) && double.IsFinite(altitude)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180
            ? new(BinaryPrimitives.ReadUInt32LittleEndian(packet[16..]), lat, lon, altitude, onGround != 0) : null;
    }
}

public sealed record TrafficAdvisory(TrafficAircraft Target, int Clock, double DistanceNm, int RelativeAltitude)
{
    public static TrafficAdvisory? Find(AircraftPosition? own, IEnumerable<TrafficAircraft> traffic)
    {
        if (own?.Motion is not { OnGround: false } motion) return null;
        TrafficAdvisory? closest = null;
        foreach (var target in traffic)
        {
            if (target.OnGround) continue;
            double distance = AirportDirectory.DistanceNm(own.Latitude, own.Longitude, target.Latitude, target.Longitude);
            double altitude = target.AltitudeFeet - own.AltitudeFeet;
            if (distance is < 0.08 or > 5 || Math.Abs(altitude) > 1500 ||
                closest is { } previous && distance >= previous.DistanceNm) continue;
            double firstLat = own.Latitude * Math.PI / 180, secondLat = target.Latitude * Math.PI / 180;
            double delta = (target.Longitude - own.Longitude) * Math.PI / 180;
            double bearing = Math.Atan2(Math.Sin(delta) * Math.Cos(secondLat),
                Math.Cos(firstLat) * Math.Sin(secondLat) - Math.Sin(firstLat) * Math.Cos(secondLat) * Math.Cos(delta)) * 180 / Math.PI;
            int hour = (int)Math.Round((bearing - motion.HeadingTrue) / 30);
            int clock = ((hour % 12) + 11) % 12 + 1;
            closest = new(target, clock, distance, (int)Math.Round(altitude / 100) * 100);
        }
        return closest;
    }

    public string Phrase => $"Traffic, {Clock} o'clock, {Math.Max(1, Math.Round(DistanceNm)):0} miles, " +
        (RelativeAltitude == 0 ? "same altitude." : $"{Math.Abs(RelativeAltitude)} feet {(RelativeAltitude > 0 ? "above" : "below")}.");
}
