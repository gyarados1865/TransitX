using System.ComponentModel.DataAnnotations;
using TransitX.Models;

namespace TransitX.ViewModels;

public sealed class ScheduleInput
{
    public int Id { get; init; }
    public TimeOnly Departure { get; set; }
    public OperatingDays Days { get; set; }
    [EnumDataType(typeof(TripDirection))] public TripDirection Direction { get; set; } = TripDirection.ToCampus;
}
