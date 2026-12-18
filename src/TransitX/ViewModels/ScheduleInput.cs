using System.ComponentModel.DataAnnotations;
using TransitX.Models;

namespace TransitX.ViewModels;

public sealed class ScheduleInput
{
    public int Id { get; init; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a route.")] public int RouteId { get; set; }
    public TimeOnly Departure { get; set; }
    public TimeOnly Arrival { get; set; }
    public OperatingDays Days { get; set; }
    [EnumDataType(typeof(TripDirection))] public TripDirection Direction { get; set; } = TripDirection.ToCampus;
    public bool IsActive { get; set; } = true;
}
