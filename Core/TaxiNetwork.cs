namespace SkyControl;

public readonly record struct GroundPoint(double Latitude, double Longitude)
{
    public double DistanceTo(GroundPoint other) =>
        AirportDirectory.DistanceNm(Latitude, Longitude, other.Latitude, other.Longitude);
}

public sealed class TaxiNetwork
{
    private readonly Dictionary<GroundPoint, List<(GroundPoint End, double Cost)>> edges = new();

    public TaxiNetwork(IEnumerable<IEnumerable<GroundPoint>> ways)
    {
        foreach (var way in ways)
        {
            GroundPoint? previous = null;
            foreach (var point in way)
            {
                if (previous is { } start && start != point)
                {
                    double cost = start.DistanceTo(point);
                    if (cost > 0 && double.IsFinite(cost))
                    {
                        Add(start, point, cost);
                        Add(point, start, cost);
                    }
                }
                previous = point;
            }
        }
    }

    public IReadOnlyList<GroundPoint> FindPath(GroundPoint from, GroundPoint to)
    {
        if (edges.Count == 0) return [];
        GroundPoint start = edges.Keys.MinBy(from.DistanceTo), end = edges.Keys.MinBy(to.DistanceTo);
        // A distant node usually means the local map does not cover this position.
        if (from.DistanceTo(start) > 0.12 || to.DistanceTo(end) > 0.12) return [];

        var queue = new PriorityQueue<GroundPoint, double>();
        var distances = new Dictionary<GroundPoint, double> { [start] = 0 };
        var parents = new Dictionary<GroundPoint, GroundPoint>();
        queue.Enqueue(start, 0);
        while (queue.TryDequeue(out var point, out double distance))
        {
            if (distance > distances[point]) continue;
            if (point == end)
            {
                var path = new List<GroundPoint> { end };
                while (parents.TryGetValue(path[^1], out var parent)) path.Add(parent);
                path.Reverse();
                return path;
            }
            foreach (var (next, cost) in edges[point])
            {
                double candidate = distance + cost;
                if (distances.TryGetValue(next, out double known) && known <= candidate) continue;
                distances[next] = candidate;
                parents[next] = point;
                queue.Enqueue(next, candidate);
            }
        }
        return [];
    }

    private void Add(GroundPoint from, GroundPoint to, double cost)
    {
        if (!edges.TryGetValue(from, out var list)) edges[from] = list = [];
        list.Add((to, cost));
    }
}
