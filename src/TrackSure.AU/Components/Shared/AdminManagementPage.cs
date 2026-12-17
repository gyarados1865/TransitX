using Microsoft.AspNetCore.Components;

namespace TrackSure.AU.Components.Shared;

public abstract class AdminManagementPage : ComponentBase
{
    [Inject] private ILogger<AdminManagementPage> Logger { get; set; } = null!;

    protected bool Busy { get; private set; }
    protected IReadOnlyList<string> Errors { get; set; } = [];
    protected string? Notice { get; set; }

    protected async Task RunAsync(Func<Task> operation)
    {
        if (Busy) return;
        Busy = true;
        Errors = [];
        try
        {
            await operation();
        }
        catch (UnauthorizedAccessException)
        {
            Errors = ["Your session no longer has administrator access."];
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Administrator operation failed in {Page}.", GetType().Name);
            Errors = ["The operation could not be completed. Try again."];
        }
        finally
        {
            Busy = false;
        }
    }
}
