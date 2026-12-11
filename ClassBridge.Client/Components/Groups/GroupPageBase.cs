using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;

namespace ClassBridge.Client.Components.Groups;

// Shared start-up for the group screens: loads the group and the
// viewer's role in it. A person who is not an active member gets a
// "not found" message instead of the page.
public abstract class GroupPageBase : ComponentBase
{
    [Inject] protected IGroupGateway Groups { get; set; } = default!;

    [Inject] protected NavigationManager Navigation { get; set; } = default!;

    [Parameter] public int Id { get; set; }

    protected GroupDetails? Group { get; private set; }

    protected bool Loading { get; private set; } = true;

    protected string? LoadError { get; private set; }

    protected bool IsStaff => Group?.IsStaff == true;

    protected bool IsTeacher => Group?.MyRole == GroupRole.Teacher;

    // The owner is the teacher whose workspace holds the group: only
    // they can open the teacher pages for lessons, homework and quizzes.
    protected bool CanEdit => Group?.IsOwner == true;

    protected override async Task OnParametersSetAsync()
    {
        Loading = true;
        LoadError = null;

        try
        {
            Group = await Groups.GetGroupAsync(Id);

            if (Group is null)
            {
                LoadError =
                    "This group was not found, or you are not a member of it.";
            }
            else
            {
                await OnGroupLoadedAsync();
            }
        }
        catch (UnauthorizedAccessException)
        {
            LoadError = "You do not have access to this group.";
        }
        catch (Exception)
        {
            LoadError = "Unable to load the group. Please try again.";
        }
        finally
        {
            Loading = false;
        }
    }

    // After a locked student pays: load the group (and the page) again.
    protected Task ReloadAfterPaymentAsync() => OnParametersSetAsync();

    // Re-read the group's details (member counts, paid-up numbers in the
    // header) after a change on the page, without the loading state, so the
    // page doesn't flash. A failed refresh keeps the details already shown.
    protected async Task RefreshGroupAsync()
    {
        try
        {
            if (await Groups.GetGroupAsync(Id) is { } fresh)
            {
                Group = fresh;
            }
        }
        catch (Exception)
        {
        }
    }

    // Override to load the page's own data once the group is known.
    protected virtual Task OnGroupLoadedAsync() => Task.CompletedTask;

    protected static string RoleName(GroupRole role) => role switch
    {
        GroupRole.Teacher => "Teacher",
        GroupRole.Assistant => "Assistant",
        _ => "Student"
    };

    protected static string RoleBadge(GroupRole role) =>
        role == GroupRole.Student ? "bg-secondary" : "bg-primary";
}
