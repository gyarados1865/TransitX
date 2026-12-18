namespace TransitX.Services;

/// <summary>
/// Finds the shortest order to visit a route's stops before a fixed end (campus), by straight-line distance. The run may start
/// at a fixed point, or at no point, when it begins at whichever stop makes it shortest. Exact for up to 12 stops; above
/// that, nearest-neighbour improved by 2-opt.
/// </summary>
public static class StopOrdering
{
    private const int ExactLimit = 12;

    /// <summary>The indexes of <paramref name="stops"/> in the order to visit them; a null start lets the run begin at any stop.</summary>
    public static int[] Shortest(GeoPoint? start, IReadOnlyList<GeoPoint> stops, GeoPoint end)
    {
        var count = stops.Count;
        if (count <= 1) return [.. Enumerable.Range(0, count)];
        // Point 0 is the start, 1..count the stops, count + 1 the end. Without a start, leaving point 0 costs nothing.
        GeoPoint[] points = [start ?? end, .. stops, end];
        var distance = new double[count + 2, count + 2];
        for (var from = 0; from < points.Length; from++)
        {
            for (var to = 0; to < points.Length; to++)
            {
                distance[from, to] = from == 0 && start is null ? 0 : Geo.DistanceMeters(points[from], points[to]);
            }
        }

        if (count <= ExactLimit) return Exact(distance, count);
        // Without a start, the greedy pass begins at the stop farthest from the end.
        var first = start is null ? Enumerable.Range(0, count).MaxBy(stop => distance[stop + 1, count + 1]) : (int?)null;
        return Improve(distance, NearestNeighbour(distance, count, first));
    }

    /// <summary>The total length of visiting the stops in this order, from the start, or from the first stop when there is none, to the end.</summary>
    public static double Length(GeoPoint? start, IReadOnlyList<GeoPoint> stops, GeoPoint end, IReadOnlyList<int> order)
    {
        var total = 0d;
        var previous = start;
        foreach (var index in order)
        {
            if (previous is { } from) total += Geo.DistanceMeters(from, stops[index]);
            previous = stops[index];
        }

        return previous is { } last ? total + Geo.DistanceMeters(last, end) : total;
    }

    // Held-Karp: best[set, last] is the shortest path from the start through the stops in set, ending at last.
    private static int[] Exact(double[,] distance, int count)
    {
        var sets = 1 << count;
        var best = new double[sets, count];
        var previous = new int[sets, count];
        for (var set = 0; set < sets; set++)
        {
            for (var last = 0; last < count; last++) best[set, last] = double.PositiveInfinity;
        }

        for (var stop = 0; stop < count; stop++) best[1 << stop, stop] = distance[0, stop + 1];
        for (var set = 1; set < sets; set++)
        {
            for (var last = 0; last < count; last++)
            {
                if ((set & (1 << last)) == 0 || double.IsPositiveInfinity(best[set, last])) continue;
                for (var next = 0; next < count; next++)
                {
                    if ((set & (1 << next)) != 0) continue;
                    var extended = set | (1 << next);
                    var length = best[set, last] + distance[last + 1, next + 1];
                    if (length < best[extended, next])
                    {
                        best[extended, next] = length;
                        previous[extended, next] = last;
                    }
                }
            }
        }

        var all = sets - 1;
        var end = count + 1;
        var tail = Enumerable.Range(0, count).MinBy(last => best[all, last] + distance[last + 1, end]);
        var order = new int[count];
        for (int position = count - 1, current = tail, remaining = all; position >= 0; position--)
        {
            order[position] = current;
            var before = previous[remaining, current];
            remaining &= ~(1 << current);
            current = before;
        }

        return order;
    }

    private static int[] NearestNeighbour(double[,] distance, int count, int? first)
    {
        var visited = new bool[count];
        var order = new int[count];
        var at = 0;
        for (var position = 0; position < count; position++)
        {
            var next = position == 0 && first is int chosen ? chosen
                : Enumerable.Range(0, count).Where(stop => !visited[stop]).MinBy(stop => distance[at, stop + 1]);
            visited[next] = true;
            order[position] = next;
            at = next + 1;
        }

        return order;
    }

    // Reverses any section of the path that makes it shorter, until no reversal helps.
    private static int[] Improve(double[,] distance, int[] order)
    {
        var end = order.Length + 1;
        int Point(int position) => position < 0 ? 0 : position >= order.Length ? end : order[position] + 1;
        for (var improved = true; improved;)
        {
            improved = false;
            for (var first = 0; first < order.Length - 1; first++)
            {
                for (var last = first + 1; last < order.Length; last++)
                {
                    var before = distance[Point(first - 1), Point(first)] + distance[Point(last), Point(last + 1)];
                    var after = distance[Point(first - 1), Point(last)] + distance[Point(first), Point(last + 1)];
                    if (after + 0.01 >= before) continue;
                    Array.Reverse(order, first, last - first + 1);
                    improved = true;
                }
            }
        }

        return order;
    }
}
