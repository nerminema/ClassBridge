using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Any signed-in user: what they may do inside a group depends on their
// group role, which GroupService checks on every call.
[ApiController]
[Route("api/groups")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GroupsController : ControllerBase
{
    private readonly GroupService _groupService;

    public GroupsController(GroupService groupService)
    {
        _groupService = groupService;
    }

    [HttpGet]
    public Task<IActionResult> GetMyGroups()
    {
        return RunAsync(async () =>
            Ok(await _groupService.GetMyGroupsAsync(User)));
    }

    [HttpGet("options")]
    [Authorize(Roles = AppRoles.Teacher)]
    public Task<IActionResult> GetOptions()
    {
        return RunAsync(async () =>
            Ok(await _groupService.GetOptionsAsync(User)));
    }

    [HttpPost]
    [Authorize(Roles = AppRoles.Teacher)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CreateGroup([FromBody] SaveGroupRequest request)
    {
        return RunAsync(async () =>
        {
            var group = await _groupService.CreateGroupAsync(User, request);

            return StatusCode(StatusCodes.Status201Created, group);
        });
    }

    [HttpGet("{id:int}")]
    public Task<IActionResult> GetGroup(int id)
    {
        return RunAsync(async () =>
        {
            var group = await _groupService.GetGroupAsync(User, id);

            return group is null ? NotFound() : Ok(group);
        });
    }

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateGroup(
        int id,
        [FromBody] SaveGroupRequest request)
    {
        return RunAsync(async () =>
        {
            var group = await _groupService.UpdateGroupAsync(User, id, request);

            return group is null ? NotFound() : Ok(group);
        });
    }

    [HttpPost("{id:int}/archive")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Archive(int id)
    {
        return SetArchivedAsync(id, true);
    }

    [HttpPost("{id:int}/restore")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Restore(int id)
    {
        return SetArchivedAsync(id, false);
    }

    [HttpGet("{id:int}/members")]
    public Task<IActionResult> GetMembers(
        int id,
        [FromQuery] string? filter,
        [FromQuery] string? search)
    {
        return RunAsync(async () =>
        {
            var members = await _groupService.GetMembersAsync(
                User,
                id,
                filter,
                search);

            return members is null ? NotFound() : Ok(members);
        });
    }

    [HttpGet("{id:int}/candidates")]
    public Task<IActionResult> GetCandidates(int id)
    {
        return RunAsync(async () =>
        {
            var candidates = await _groupService.GetCandidatesAsync(User, id);

            return candidates is null ? NotFound() : Ok(candidates);
        });
    }

    [HttpPost("{id:int}/members")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> AddMember(
        int id,
        [FromBody] AddGroupMemberRequest request)
    {
        return RunAsync(async () =>
            await _groupService.AddMemberAsync(User, id, request)
                ? NoContent()
                : NotFound());
    }

    [HttpPost("{id:int}/members/{userId}/{memberAction}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ApplyAction(
        int id,
        string userId,
        GroupMemberAction memberAction)
    {
        // "action" is a reserved route value name, hence memberAction.
        return RunAsync(async () =>
            await _groupService.ApplyActionAsync(User, id, userId, memberAction)
                ? NoContent()
                : Problem(
                    detail: "That action is not allowed for this member.",
                    statusCode: StatusCodes.Status400BadRequest));
    }

    [HttpGet("{id:int}/classroom")]
    public Task<IActionResult> GetClassroom(int id)
    {
        return RunAsync(async () =>
        {
            var classroom = await _groupService.GetClassroomAsync(User, id);

            return classroom is null ? NotFound() : Ok(classroom);
        });
    }

    private Task<IActionResult> SetArchivedAsync(int id, bool archived)
    {
        return RunAsync(async () =>
        {
            var group = await _groupService.SetArchivedAsync(User, id, archived);

            return group is null ? NotFound() : Ok(group);
        });
    }

    private async Task<IActionResult> RunAsync(
        Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
