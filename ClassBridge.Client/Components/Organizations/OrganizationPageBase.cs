using System.ComponentModel.DataAnnotations;
using System.Globalization;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace ClassBridge.Client.Components.Organizations;

// Shared plumbing for the organization's screens. Every service checks the
// caller's permission again; Mine only decides what a page shows.
public abstract class OrganizationPageBase : ComponentBase
{
    [Inject] private IOrganizationContextGateway Contexts { get; set; } = default!;
    [Inject] private ILogger<OrganizationPageBase> Logger { get; set; } = default!;

    protected OrganizationContext Mine { get; private set; } = OrganizationContext.None;

    protected bool Busy { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected int? ErrorStatus { get; private set; }
    protected string? Notice { get; set; }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            Mine = await Contexts.GetMineAsync();
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Organization context could not be loaded");
        }

        await LoadAsync();
    }

    protected virtual Task LoadAsync() => Task.CompletedTask;

    // Bumped after each change, so switches are redrawn from the saved state
    // even when the change was refused.
    protected int Version { get; private set; }

    // Loads again after a change, keeping what went wrong with it on screen.
    protected async Task ReloadAsync()
    {
        var error = ErrorMessage;
        var status = ErrorStatus;
        await LoadAsync();
        Version++;
        if (error is not null)
        {
            ErrorMessage = error;
            ErrorStatus = status;
        }
    }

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
        catch (OrganizationOperationException exception)
        {
            Fail(exception.Message, exception.StatusCode);
        }
        catch (ValidationException exception)
        {
            // The group rules shared with teachers report this way.
            Fail(exception.Message, 400);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Organization request failed");
            Fail("The request could not be completed. Please try again.", null);
        }
        finally { Busy = false; }
        return false;
    }

    private void Fail(string message, int? status)
    {
        ErrorMessage = message;
        ErrorStatus = status;
        // Don't leave an old success notice next to the new error.
        Notice = null;
    }

    protected static string Money(decimal value) =>
        value.ToString("#,##0.00", CultureInfo.InvariantCulture) + " EGP";

    protected static string Date(DateOnly value) =>
        value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    protected static string DateTimeText(DateTime utc) =>
        WorkspaceTime.ToLocal(utc).ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
