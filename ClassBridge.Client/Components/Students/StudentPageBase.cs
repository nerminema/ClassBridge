using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace ClassBridge.Client.Components.Students;

public abstract class StudentPageBase : ComponentBase
{
    [Inject] protected IStudentGateway Gateway { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<StudentPageBase> Logger { get; set; } = default!;
    protected bool Busy { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected int? ErrorStatus { get; private set; }

    protected async Task RunAsync(Func<Task> action)
    {
        if (Busy) return;
        Busy = true;
        ErrorMessage = null;
        ErrorStatus = null;
        try { await action(); }
        catch (StudentOperationException exception)
        {
            ErrorMessage = exception.Message;
            ErrorStatus = exception.StatusCode;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Student request failed");
            ErrorMessage = "The request could not be completed. Please try again.";
        }
        finally { Busy = false; }
    }
}
