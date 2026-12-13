using System.Globalization;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace ClassBridge.Client.Components.Workspace;

// Shared plumbing for the teacher's workspace screens (subjects, terms,
// staff, audit log, archived records).
public abstract class WorkspacePageBase : ComponentBase
{
    [Inject] protected IWorkspaceGateway Gateway { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<WorkspacePageBase> Logger { get; set; } = default!;

    protected bool Busy { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected int? ErrorStatus { get; private set; }
    protected string? Notice { get; set; }

    protected async Task<bool> RunAsync(Func<Task> action)
    {
        if (Busy) return false;
        Busy = true;
        ErrorMessage = null;
        ErrorStatus = null;
        try
        {
            await action();
            return true;
        }
        catch (WorkspaceOperationException exception)
        {
            ErrorMessage = exception.Message;
            ErrorStatus = exception.StatusCode;
            // Don't leave an old success notice next to the new error.
            Notice = null;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Workspace request failed");
            ErrorMessage = "The request could not be completed. Please try again.";
            Notice = null;
        }
        finally { Busy = false; }
        return false;
    }

    protected static string Date(DateOnly value) =>
        value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    protected static string DateTimeText(DateTime utc) =>
        WorkspaceTime.ToLocal(utc).ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    protected static int Pages(int total, int pageSize) =>
        Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
}
