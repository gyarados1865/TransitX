using System.ComponentModel.DataAnnotations;

namespace TrackSure.AU.ViewModels;

public sealed class TripInput
{
    public int Id { get; init; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a bus.")] public int BusId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a driver.")] public int DriverId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a route.")] public int RouteId { get; set; }
    public int? ScheduleId { get; set; }
    [Required] public DateOnly? Date { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}
