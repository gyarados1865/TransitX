using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace TransitX.Components.Shared;

public abstract class ManagementPage : ComponentBase
{
    [Inject] private ILogger<ManagementPage> Logger { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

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

    /// <summary>Asks the page script to fetch the menu counts again after a review decision.</summary>
    protected async Task RefreshCountsAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("transitxRefreshCounts");
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or InvalidOperationException)
        {
            // The counts catch up at the next poll or page load.
        }
    }
}
