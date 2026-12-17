using Microsoft.AspNetCore.Components;

namespace TrackSure.AU.Components.Shared;

public abstract class ManagementPage : ComponentBase
{
    [Inject] private ILogger<ManagementPage> Logger { get; set; } = null!;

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
            Errors = ["Your session no longer has access to this operation."];
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Transport operation failed in {Page}.", GetType().Name);
            Errors = ["The operation could not be completed. Try again."];
        }
        finally
        {
            Busy = false;
        }
    }
}
