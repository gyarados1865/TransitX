using System.ComponentModel.DataAnnotations;
using TrackSure.AU.Models;

namespace TrackSure.AU.ViewModels;

public sealed class RouteInput
{
    public int Id { get; init; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [Required, StringLength(120)] public string Start { get; set; } = "";
    [Required, StringLength(120)] public string End { get; set; } = "";
    [StringLength(400)] public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class StopInput
{
    public int Id { get; init; }
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [StringLength(250)] public string? Location { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Use a positive stop position.")] public int Order { get; set; }
}

public sealed class ScheduleInput
{
    public int Id { get; init; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a route.")] public int RouteId { get; set; }
    public TimeOnly Departure { get; set; }
    public TimeOnly Arrival { get; set; }
    public OperatingDays Days { get; set; }
    public bool IsActive { get; set; } = true;
}
