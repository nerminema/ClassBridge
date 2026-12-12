using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Shared group rules used by the lesson, session, announcement,
// homework, quiz, gradebook and student services.
public static class GroupAccess
{
    public static bool IsStaff(GroupRole? role) =>
        role is GroupRole.Teacher or GroupRole.Assistant;

    // The Teacher can act on anyone else. An Assistant can act on
    // Students only. Nobody acts on themselves.
    public static bool CanManage(
        GroupRole actor,
        string actorId,
        GroupRole target,
        string targetId) =>
        actorId != targetId &&
        target != GroupRole.Teacher &&
        (actor == GroupRole.Teacher ||
         (actor == GroupRole.Assistant && target == GroupRole.Student));

    // Throws when the group is not an active group of the workspace.
    // Use before saving anything that links to a group.
    public static async Task EnsureGroupAsync(
        ApplicationDbContext context,
        int workspaceId,
        int? groupId)
    {
        if (groupId is not { } id)
        {
            return;
        }

        var exists = await context.Groups
            .AnyAsync(group =>
                group.Id == id &&
                group.WorkspaceId == workspaceId &&
                !group.IsArchived);

        if (!exists)
        {
            throw new ValidationException(
                "The selected group was not found.");
        }
    }

    // Workspace student profiles whose login is an active Student
    // member of the group. Profiles without a login cannot be members.
    public static IQueryable<Student> StudentsInGroup(
        ApplicationDbContext context,
        int workspaceId,
        int groupId)
    {
        return context.Students
            .Where(student =>
                student.WorkspaceId == workspaceId &&
                !student.IsArchived &&
                student.UserId != null &&
                context.GroupMembers.Any(member =>
                    member.GroupId == groupId &&
                    member.UserId == student.UserId &&
                    member.Role == GroupRole.Student &&
                    member.Status == GroupMemberStatus.Active));
    }

    // The students expected to do a piece of work: everyone in the
    // workspace when it has no group, otherwise the group's students.
    public static IQueryable<Student> ExpectedStudents(
        ApplicationDbContext context,
        int workspaceId,
        int? groupId)
    {
        return groupId is { } id
            ? StudentsInGroup(context, workspaceId, id)
            : context.Students.Where(student =>
                student.WorkspaceId == workspaceId &&
                !student.IsArchived);
    }
}
