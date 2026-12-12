using System.Globalization;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace ClassBridge.Client.Components.Admin;

public abstract class AdminPageBase : ComponentBase
{
    [Inject] protected IAdminGateway Gateway { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<AdminPageBase> Logger { get; set; } = default!;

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
        catch (AdminOperationException exception)
        {
            ErrorMessage = exception.Message;
            ErrorStatus = exception.StatusCode;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Admin request failed");
            ErrorMessage = "The request could not be completed. Please try again.";
        }
        finally { Busy = false; }
        return false;
    }

    // Runs an action that returns a message, shows it, then reloads the page data.
    protected async Task ActAsync(Func<Task<AdminActionResult>> action, Func<Task> reload)
    {
        string? message = null;
        if (await RunAsync(async () => message = (await action()).Message))
        {
            await reload();
            Notice = message;
        }
    }

    protected static string Egp(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture) + " EGP";

    protected static string Date(DateTime utc) =>
        utc.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    protected static string DateTimeText(DateTime utc) =>
        utc.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    protected static int Pages(int total, int pageSize) => Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
}
