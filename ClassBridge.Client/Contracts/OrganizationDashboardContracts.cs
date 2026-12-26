namespace ClassBridge.Client.Contracts;

// The organization's progress screens: each teacher and their open groups,
// together or one by one. The figures are the ones a teacher sees on their
// own group pages.

public sealed record OrganizationGroupProgress(
    int Id,
    string Name,
    string? SubjectName,
    string? TermName,
    int Students,
    List<string> Assistants,
    PerformanceSummary Performance);

public sealed record OrganizationTeacherProgress(
    string UserId,
    string Name,
    string? Email,
    bool IsActive,
    int Students,
    PerformanceSummary Performance,
    List<OrganizationGroupProgress> Groups);

public sealed record OrganizationProgressView(
    // What the figures can be narrowed to, as the teachers named them.
    List<string> Subjects,
    List<string> Terms,
    int Students,
    PerformanceSummary Performance,
    List<OrganizationTeacherProgress> Teachers);
