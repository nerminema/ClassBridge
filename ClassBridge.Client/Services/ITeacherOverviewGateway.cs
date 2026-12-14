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
}

public interface ITeacherOverviewGateway
{
    // An empty list means every group. limit: how many rows each list holds.
    Task<TeacherOverview> GetAsync(List<int> groupIds, int limit);
}
