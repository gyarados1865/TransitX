namespace TrackSure.AU.Authorization;

public sealed record PortalEntry(string Slug, string Role, string Name, string Symbol, string Description)
{
    public string SignInPath => $"/login/{Slug}";
    public string? SignupPath => Role is PortalRoles.Student or PortalRoles.Driver ? $"/signup/{Slug}" : null;
    public string DashboardPath => $"/{Slug}";
}

public static class PortalDirectory
{
    public static IReadOnlyList<PortalEntry> Entries { get; } = Array.AsReadOnly(new[]
    {
        new PortalEntry("student", PortalRoles.Student, "Student", "◎", "Find your route, check upcoming trips, and review your attendance."),
        new PortalEntry("driver", PortalRoles.Driver, "Driver", "↗", "View assigned trips, open boarding lists, and record attendance."),
        new PortalEntry("admin", PortalRoles.Admin, "Administrator", "▦", "Manage accounts, routes, fleet, schedules, and trip assignments.")
    });

    public static PortalEntry? Find(string? slug) =>
        Entries.FirstOrDefault(entry => string.Equals(entry.Slug, slug, StringComparison.OrdinalIgnoreCase));
}
