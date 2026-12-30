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
    private readonly GroupJoinService _joinService;
    private readonly QuizResultsService _resultsService;

    public GroupsController(
        GroupService groupService,
        GroupJoinService joinService,
        QuizResultsService resultsService)
    {
        _groupService = groupService;
        _joinService = joinService;
        _resultsService = resultsService;
    }

    [HttpGet]
    public Task<IActionResult> GetMyGroups()
    {
        return RunAsync(async () =>
            Ok(await _groupService.GetMyGroupsAsync(User)));
    }

    [HttpGet("options")]
    [Authorize(Roles = AppRoles.Staff)]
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

    [HttpPost("{id:int}/copy")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Copy(int id, [FromBody] CopyGroupRequest request)
    {
        return RunAsync(async () =>
        {
            var group = await _groupService.CopyGroupAsync(User, id, request);

            return group is null ? NotFound() : Ok(group);
        });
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

    [HttpPost("{id:int}/members/{userId}/cash")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RecordCash(
        int id,
        string userId,
        [FromBody] CashPaymentRequest request)
    {
        return RunAsync(async () =>
            await _groupService.RecordCashAsync(User, id, userId, request.AmountEgp)
                ? NoContent()
                : NotFound());
    }

    [HttpDelete("{id:int}/members/{userId}/cash")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RemoveCash(int id, string userId)
    {
        return RunAsync(async () =>
            await _groupService.RemoveCashAsync(User, id, userId)
                ? NoContent()
                : NotFound());
    }

    [HttpGet("{id:int}/transfer-targets")]
    public Task<IActionResult> GetTransferTargets(int id)
    {
        return RunAsync(async () =>
        {
            var groups = await _groupService.GetTransferTargetsAsync(User, id);

            return groups is null ? NotFound() : Ok(groups);
        });
    }

    [HttpPost("{id:int}/members/{userId}/transfer")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> TransferStudent(
        int id,
        string userId,
        [FromBody] TransferMemberRequest request)
    {
        return RunAsync(async () =>
            await _groupService.TransferStudentAsync(User, id, userId, request)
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

    // The group link. Anyone signed in may look; the service decides
    // whether this person can join.
    [HttpGet("join/{token}")]
    public Task<IActionResult> GetJoinInfo(string token)
    {
        return RunAsync(async () =>
        {
            var info = await _joinService.GetJoinInfoAsync(User, token);

            return info is null ? NotFound() : Ok(info);
        });
    }

    [HttpPost("join/{token}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Join(string token)
    {
        return RunAsync(async () =>
        {
            var result = await _joinService.JoinAsync(User, token);

            return result is null ? NotFound() : Ok(result);
        });
    }

    [HttpPost("{id:int}/renew")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Renew(int id)
    {
        return RunAsync(async () =>
        {
            var result = await _joinService.RenewAsync(User, id);

            return result is null ? NotFound() : Ok(result);
        });
    }

    [HttpPost("lessons/{lessonId:int}/buy")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> BuyLesson(int lessonId)
    {
        return RunAsync(async () =>
        {
            var result = await _joinService.BuyLessonAsync(User, lessonId);

            return result is null ? NotFound() : Ok(result);
        });
    }

    [HttpPost("{id:int}/quizzes/{quizId:int}/publish-results")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> PublishQuizResults(int id, int quizId)
    {
        return RunAsync(async () =>
        {
            var result = await _resultsService.PublishAsync(User, id, quizId);

            return result is null ? NotFound() : Ok(result);
        });
    }

    [HttpPost("{id:int}/join-link/regenerate")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RegenerateJoinLink(int id)
    {
        return RunAsync(async () =>
        {
            if (!await _joinService.RegenerateLinkAsync(User, id))
            {
                return NotFound();
            }

            var group = await _groupService.GetGroupAsync(User, id);

            return group is null ? NotFound() : Ok(group);
        });
    }

    [HttpGet("{id:int}/earnings")]
    public Task<IActionResult> GetEarnings(int id)
    {
        return RunAsync(async () =>
        {
            var earnings = await _joinService.GetEarningsAsync(User, id);

            return earnings is null ? NotFound() : Ok(earnings);
        });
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
