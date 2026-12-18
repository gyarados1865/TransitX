using System.ComponentModel.DataAnnotations;
using TransitX.Models;

namespace TransitX.ViewModels;

/// <summary>A schedule the office adds: the route, the run and its days. Its times follow the university's hours.</summary>
public sealed class ScheduleInput
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose a route.")] public int RouteId { get; set; }
    public OperatingDays Days { get; set; } = OperatingDays.Monday | OperatingDays.Tuesday | OperatingDays.Wednesday | OperatingDays.Thursday | OperatingDays.Friday;
    [EnumDataType(typeof(TripDirection))] public TripDirection Direction { get; set; } = TripDirection.ToCampus;
}
