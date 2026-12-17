namespace TrackSure.AU.Models;

public sealed class TripStudent
{
    public int TripId { get; set; }
    public Trip Trip { get; set; } = null!;
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
}
