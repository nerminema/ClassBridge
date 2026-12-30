using System.Text.Json.Serialization;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

/// <summary>The numbers and lists on the teacher's dashboard, for chosen groups.</summary>
public sealed class TeacherOverview
{
    public int Students { get; set; }
    public int AssignmentCount { get; set; }
    public List<AssignmentListItem> Assignments { get; set; } = [];
    public int QuizCount { get; set; }
    public List<QuizListItem> Quizzes { get; set; } = [];
    public SessionItem? NextSession { get; set; }
    public List<MissedQuestion> Missed { get; set; } = [];
    public decimal? AttendancePercent { get; set; }
    public decimal? GradePercent { get; set; }

    // Work waiting on the teacher, for the dashboard only: left out of what the AI assistant is sent.
    [JsonIgnore] public List<TeacherTodo> Unmarked { get; set; } = [];     // past sessions with no register
    [JsonIgnore] public List<TeacherTodo> ToGrade { get; set; } = [];      // homework with ungraded submissions
    [JsonIgnore] public List<TeacherTodo> Ending { get; set; } = [];       // groups with subscriptions ending soon
    [JsonIgnore] public List<TeacherTodo> Exams { get; set; } = [];        // quizzes with answers waiting for marks
    [JsonIgnore] public int Unpublished { get; set; }                      // homework grades students cannot see
}

// Count: students on the register, submissions waiting, or subscriptions ending.
// First is the first item still to mark (a quiz attempt, or a homework student),
// so "Mark now" opens it instead of a list.
public sealed record TeacherTodo(int Id, string Title, string? Group, DateTime WhenUtc, int Count, int First = 0);

public interface ITeacherOverviewGateway
{
    // An empty list means every group. limit: how many rows each list holds.
    Task<TeacherOverview> GetAsync(List<int> groupIds, int limit);
}
