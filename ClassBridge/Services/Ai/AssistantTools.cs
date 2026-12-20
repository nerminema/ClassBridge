using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;

namespace ClassBridge.Services.Ai;

// A file the teacher attached in the chat, kept on the server until the conversation ends.
public sealed record AttachedFile(int Id, string Name, string Path, long Size);

public sealed record ToolContext(
    string UserId,
    string TimeZoneId,
    JsonSerializerOptions Json,
    IReadOnlyList<AttachedFile>? Files = null);

public sealed record ToolCallResult(string Content, string Step, AiLink? Link = null, IReadOnlyList<AiLink>? Items = null);

public sealed record PreparedAction(string Title, string Details);

// What a confirmed action teaches the shortcut ranking.
public sealed record ActionHabit(string Key, string Label, string? Detail, string Icon, string Prompt);

public sealed record ActionOutcome(string Content, string Summary, ActionHabit? Habit);

// The teacher's tools, called with the teacher's own permissions: every
// call goes through the same gateways the portal pages use.
public sealed partial class AssistantTools(
    ITeacherOverviewGateway overview,
    IGroupGateway groups,
    IStudentGateway students,
    IAssignmentGateway assignments,
    ISubmissionGateway submissions,
    IQuizGateway quizzes,
    ISessionGateway sessions,
    IAttendanceGateway attendance,
    IGradebookGateway gradebook,
    IAnnouncementGateway announcements,
    IConversationGateway conversations,
    ILessonGateway lessons,
    IParentGateway parents,
    IMaterialGateway materials,
    IEbookGateway ebooks,
    IQuizQuestionGateway quizQuestions,
    TeacherProfileService profiles)
{
    private const int MaxResultLength = 9000;

    // How many links one list shows under the answer.
    private const int MaxItems = 15;

    private static AiLink Item(string kind, string label, string route) =>
        new() { Kind = kind, Label = label.Length > 80 ? label[..80] : label, Route = route };

    private static string WithGroup(string title, string? group) =>
        string.IsNullOrWhiteSpace(group) ? title : $"{title} · {group}";

    private static readonly HashSet<string> ActionNames =
        ["create_announcement", "schedule_session", "cancel_session", "send_message", "reply_to_conversation",
            "create_quiz", "add_lesson_material"];

    public static bool IsAction(string name) => ActionNames.Contains(name);

    public static JsonSerializerOptions JsonFor(string timeZoneId) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new LocalTimeConverter(timeZoneId), new NoBytesConverter() }
    };

    public static readonly JsonArray Definitions = (JsonArray)JsonNode.Parse("""
    [
      {"type":"function","function":{"name":"get_dashboard_overview","description":"Workspace overview: student count, recent assignments and quizzes, next session, most missed questions, attendance and grade averages.","parameters":{"type":"object","properties":{}}}},
      {"type":"function","function":{"name":"list_groups","description":"The teacher's active teaching groups with member counts, fees and status. Archived groups are never listed.","parameters":{"type":"object","properties":{}}}},
      {"type":"function","function":{"name":"list_group_members","description":"Members of one group.","parameters":{"type":"object","properties":{"group_id":{"type":"integer"},"search":{"type":"string"}},"required":["group_id"]}}},
      {"type":"function","function":{"name":"search_students","description":"Find students by name, optionally in one group.","parameters":{"type":"object","properties":{"search":{"type":"string"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"get_student","description":"One student's details and history (grades, attendance, changes).","parameters":{"type":"object","properties":{"student_id":{"type":"integer"}},"required":["student_id"]}}},
      {"type":"function","function":{"name":"list_assignments","description":"Homework assignments with due dates and submission counts.","parameters":{"type":"object","properties":{"search":{"type":"string"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"get_assignment_submissions","description":"Who submitted an assignment, who is missing, and grading state.","parameters":{"type":"object","properties":{"assignment_id":{"type":"integer"}},"required":["assignment_id"]}}},
      {"type":"function","function":{"name":"list_quizzes","description":"Quizzes with status and availability window.","parameters":{"type":"object","properties":{"search":{"type":"string"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"list_lessons","description":"Lessons with their group and session.","parameters":{"type":"object","properties":{"search":{"type":"string"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"list_parents","description":"Parents in the workspace with their children.","parameters":{"type":"object","properties":{"search":{"type":"string"}}}}},
      {"type":"function","function":{"name":"list_sessions","description":"Scheduled class sessions in a date range.","parameters":{"type":"object","properties":{"from_date":{"type":"string","description":"yyyy-MM-dd, local. Default today."},"days":{"type":"integer","description":"1-31, default 7"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"get_attendance_summary","description":"Attendance rates per student and group in a date range.","parameters":{"type":"object","properties":{"group_id":{"type":"integer"},"from_date":{"type":"string","description":"yyyy-MM-dd"},"to_date":{"type":"string","description":"yyyy-MM-dd"}}}}},
      {"type":"function","function":{"name":"get_attendance_register","description":"The attendance register (who was present/absent/late) for one session.","parameters":{"type":"object","properties":{"session_id":{"type":"integer"}},"required":["session_id"]}}},
      {"type":"function","function":{"name":"get_gradebook","description":"Gradebook: each student's quiz and homework results.","parameters":{"type":"object","properties":{"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"list_announcements","description":"Announcements, drafts and published.","parameters":{"type":"object","properties":{"search":{"type":"string"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"list_conversations","description":"The teacher's message conversations with unread state.","parameters":{"type":"object","properties":{}}}},
      {"type":"function","function":{"name":"read_conversation","description":"All messages in one conversation.","parameters":{"type":"object","properties":{"conversation_id":{"type":"integer"}},"required":["conversation_id"]}}},
      {"type":"function","function":{"name":"list_message_recipients","description":"People the teacher can message (students, parents, assistants) with their user ids.","parameters":{"type":"object","properties":{"search":{"type":"string"}}}}},
      {"type":"function","function":{"name":"open_page","description":"Offer the teacher a button that opens a ClassBridge page, e.g. /attendance, /students/12, /assignments/5/submissions.","parameters":{"type":"object","properties":{"route":{"type":"string"},"label":{"type":"string"}},"required":["route","label"]}}},
      {"type":"function","function":{"name":"remember","description":"Save a lasting preference or fact the teacher wants you to remember (e.g. 'Sign announcements as Mr. Sherif').","parameters":{"type":"object","properties":{"note":{"type":"string"}},"required":["note"]}}},
      {"type":"function","function":{"name":"create_announcement","description":"Create an announcement (the teacher confirms first). Omit group_id for all groups.","parameters":{"type":"object","properties":{"title":{"type":"string"},"body":{"type":"string"},"group_id":{"type":"integer"},"publish":{"type":"boolean","description":"true publishes now; false saves a draft"}},"required":["title","body","publish"]}}},
      {"type":"function","function":{"name":"schedule_session","description":"Schedule a class session (the teacher confirms first).","parameters":{"type":"object","properties":{"group_id":{"type":"integer"},"title":{"type":"string"},"starts_at":{"type":"string","description":"yyyy-MM-dd HH:mm, local"},"duration_minutes":{"type":"integer"},"location":{"type":"string"},"notes":{"type":"string"}},"required":["group_id","title","starts_at","duration_minutes"]}}},
      {"type":"function","function":{"name":"cancel_session","description":"Cancel a scheduled session (the teacher confirms first). Students are notified.","parameters":{"type":"object","properties":{"session_id":{"type":"integer"},"reason":{"type":"string"}},"required":["session_id","reason"]}}},
      {"type":"function","function":{"name":"send_message","description":"Send a new message to a person (the teacher confirms first). Get the user id from list_message_recipients.","parameters":{"type":"object","properties":{"recipient_user_id":{"type":"string"},"message":{"type":"string"}},"required":["recipient_user_id","message"]}}},
      {"type":"function","function":{"name":"reply_to_conversation","description":"Reply in an existing conversation (the teacher confirms first).","parameters":{"type":"object","properties":{"conversation_id":{"type":"integer"},"message":{"type":"string"}},"required":["conversation_id","message"]}}},
      {"type":"function","function":{"name":"list_question_banks","description":"Lessons with how many question-bank questions each has (0 = no question bank). Use it before creating a quiz: to check the bank of a lesson by name, or, with no search, to read every bank of a group.","parameters":{"type":"object","properties":{"search":{"type":"string","description":"Part of a lesson title"},"group_id":{"type":"integer"}}}}},
      {"type":"function","function":{"name":"create_quiz","description":"Create a draft quiz from lesson question banks (the teacher confirms first). Only call it after the teacher gave the group, the lessons and the percentage of the quiz each lesson gets (adding up to 100), and each lesson's bank was checked with list_question_banks.","parameters":{"type":"object","properties":{"group_id":{"type":"integer"},"title":{"type":"string"},"total_questions":{"type":"integer"},"lessons":{"type":"array","items":{"type":"object","properties":{"lesson_id":{"type":"integer"},"percent":{"type":"number"}},"required":["lesson_id","percent"]}},"duration_minutes":{"type":"integer","description":"Default 30"},"passing_percent":{"type":"number","description":"Default 50"},"opens_at":{"type":"string","description":"yyyy-MM-dd HH:mm, local. Default tomorrow 00:00."},"closes_at":{"type":"string","description":"yyyy-MM-dd HH:mm, local. Default a week after it opens."}},"required":["group_id","title","total_questions","lessons"]}}},
      {"type":"function","function":{"name":"add_lesson_material","description":"Add a file the teacher attached in this chat to a lesson's materials (the teacher confirms first). For a PDF you must know whether it must be interactive (students fill it in and it is marked) or a normal file: ask the teacher, then set interactive.","parameters":{"type":"object","properties":{"lesson_id":{"type":"integer"},"attachment_id":{"type":"integer"},"title":{"type":"string"},"interactive":{"type":"boolean","description":"PDF only: true makes it an interactive exercise"}},"required":["lesson_id","attachment_id"]}}}
    ]
    """)!;

    public async Task<ToolCallResult> RunAsync(ToolContext ctx, string name, JsonObject args)
    {
        switch (name)
        {
            case "get_dashboard_overview":
                return Result(ctx, await overview.GetAsync([], 5), "Checked the dashboard");
            case "list_groups":
            {
                var found = (await groups.GetMyGroupsAsync()).Where(g => !g.IsArchived).ToList();
                return Result(ctx, found, "Checked your groups", null,
                    found.Take(MaxItems).Select(g => Item("Groups", g.Name, $"/groups/{g.Id}")));
            }
            case "list_group_members":
            {
                var groupId = RequireInt(args, "group_id");
                var search = Str(args, "search");
                var members = await groups.GetMembersAsync(groupId, null, search);

                if (members.Count == 0 && search is not null)
                {
                    members = (await groups.GetMembersAsync(groupId, null, null))
                        .Where(m => NameMatch.Matches(m.Name, search)).ToList();
                }

                return Result(ctx, members,
                    "Checked group members",
                    new AiLink { Label = "Open group members", Route = $"/groups/{groupId}/members" });
            }
            case "search_students":
            {
                var search = Str(args, "search");
                var groupId = Int(args, "group_id");
                var found = await students.GetStudentsAsync(search, 1, false, groupId);

                // Typed in Arabic but saved in English (or the reverse):
                // compare the names by their consonants instead.
                if (found.Items.Count == 0 && search is not null)
                {
                    var matches = new List<StudentListItem>();
                    for (var page = 1; page <= 10; page++)
                    {
                        var batch = page == 1 ? await students.GetStudentsAsync(null, 1, false, groupId)
                                              : await students.GetStudentsAsync(null, page, false, groupId);
                        matches.AddRange(batch.Items.Where(s => NameMatch.Matches(s.FullName, search)));
                        if (batch.Items.Count == 0 || page * Math.Max(batch.PageSize, 1) >= batch.TotalCount) break;
                    }
                    found = new StudentListResponse { Items = matches, TotalCount = matches.Count, Page = 1, PageSize = Math.Max(matches.Count, 1) };
                }

                return Result(ctx, found, "Looked up students", null,
                    found.Items.Take(MaxItems).Select(s => Item("Students", s.FullName, $"/students/{s.Id}")));
            }
            case "list_lessons":
            {
                var found = await lessons.GetLessonsAsync(Str(args, "search"), Int(args, "group_id"));
                var active = await ActiveGroupIdsAsync();
                found.Items.RemoveAll(l => l.GroupId is { } g && !active.Contains(g));
                return Result(ctx, found, "Checked lessons", null,
                    found.Items.Take(MaxItems).Select(l => Item("Lessons", WithGroup(l.Title, l.GroupName), $"/lessons/{l.Id}")));
            }
            case "list_parents":
            {
                var search = Str(args, "search");
                var found = await parents.GetParentsAsync(search);

                if (found.Items.Count == 0 && search is not null)
                {
                    var matches = new List<ParentListItem>();
                    for (var page = 1; page <= 10; page++)
                    {
                        var batch = await parents.GetParentsAsync(null, page);
                        matches.AddRange(batch.Items.Where(p => NameMatch.Matches(p.FullName, search)));
                        if (batch.Items.Count == 0 || page * Math.Max(batch.PageSize, 1) >= batch.TotalCount) break;
                    }
                    found = new ParentListResponse { Items = matches, TotalCount = matches.Count, Page = 1, PageSize = Math.Max(matches.Count, 1) };
                }

                return Result(ctx, found, "Checked parents", null,
                    found.Items.Take(MaxItems).Select(p => Item("Parents", p.FullName, $"/parents/{p.UserId}/edit")));
            }
            case "get_student":
            {
                var id = RequireInt(args, "student_id");
                var details = await students.GetStudentAsync(id);
                var history = await students.GetHistoryAsync(id);
                return Result(ctx, new { details, history }, "Opened a student's record",
                    new AiLink { Label = "Open student", Route = $"/students/{id}" });
            }
            case "list_assignments":
            {
                var found = await assignments.GetAssignmentsAsync(Str(args, "search"), 1, Int(args, "group_id"));
                var active = await ActiveGroupIdsAsync();
                found.Items.RemoveAll(a => a.GroupId is { } g && !active.Contains(g));
                return Result(ctx, found, "Checked assignments", null,
                    found.Items.Take(MaxItems).Select(a => Item("Assignments", WithGroup(a.Title, a.GroupName), $"/assignments/{a.Id}")));
            }
            case "get_assignment_submissions":
            {
                var id = RequireInt(args, "assignment_id");
                var found = await submissions.GetSubmissionsAsync(id);
                return found is null
                    ? new ToolCallResult("Assignment not found.", "Checked submissions")
                    : Result(ctx, found, "Checked submissions",
                        new AiLink { Label = "Open submissions", Route = $"/assignments/{id}/submissions" });
            }
            case "list_quizzes":
            {
                var found = await quizzes.GetQuizzesAsync(Str(args, "search"), null, 1, Int(args, "group_id"));
                var active = await ActiveGroupIdsAsync();
                found.Items.RemoveAll(q => q.GroupId is { } g && !active.Contains(g));
                return Result(ctx, found, "Checked quizzes", null,
                    found.Items.Take(MaxItems).Select(q => Item("Quizzes", WithGroup(q.Title, q.GroupName), $"/quizzes/{q.Id}/edit")));
            }
            case "list_sessions":
            {
                var from = Date(args, "from_date") ?? WorkspaceTime.ToLocal(DateTime.UtcNow, ctx.TimeZoneId).Date;
                var days = Math.Clamp(Int(args, "days") ?? 7, 1, 31);
                var fromUtc = WorkspaceTime.ToUtc(from, ctx.TimeZoneId);
                var toUtc = WorkspaceTime.ToUtc(from.AddDays(days), ctx.TimeZoneId);
                var found = await sessions.GetSessionsAsync(fromUtc, toUtc, Int(args, "group_id"));
                var active = await ActiveGroupIdsAsync();
                found.RemoveAll(s => s.GroupId is { } g && !active.Contains(g));
                return Result(ctx, found, "Checked the schedule", null,
                    found.Where(s => !s.IsCancelled).Take(MaxItems).Select(s => Item("Sessions",
                        $"{WithGroup(s.Title, s.GroupName)} · {WorkspaceTime.Format(s.StartsAtUtc, ctx.TimeZoneId)}",
                        $"/sessions/{s.Id}/edit")));
            }
            case "get_attendance_summary":
            {
                var from = Date(args, "from_date");
                var to = Date(args, "to_date");
                return Result(ctx, await attendance.GetSummaryAsync(Int(args, "group_id"),
                        from is null ? null : WorkspaceTime.ToUtc(from.Value, ctx.TimeZoneId),
                        to is null ? null : WorkspaceTime.ToUtc(to.Value.AddDays(1), ctx.TimeZoneId)),
                    "Checked attendance", new AiLink { Label = "Attendance summary", Route = "/attendance/summary" });
            }
            case "get_attendance_register":
                return Result(ctx, await attendance.GetRegisterAsync(RequireInt(args, "session_id")),
                    "Opened an attendance register");
            case "get_gradebook":
                return Result(ctx, await gradebook.GetAsync(Int(args, "group_id")), "Checked the gradebook",
                    new AiLink { Label = "Open gradebook", Route = "/teacher/gradebook" });
            case "list_announcements":
            {
                var found = await announcements.GetAnnouncementsAsync(Str(args, "search"), Int(args, "group_id"),
                    AnnouncementStatusFilter.All);
                var active = await ActiveGroupIdsAsync();
                found.Items.RemoveAll(a => a.GroupId is { } g && !active.Contains(g));
                return Result(ctx, found, "Checked announcements", null,
                    found.Items.Take(MaxItems).Select(a => Item("Announcements", WithGroup(a.Title, a.GroupName), $"/announcements/{a.Id}/edit")));
            }
            case "list_conversations":
            {
                var found = await conversations.GetConversationsAsync();
                return Result(ctx, found, "Checked your messages", null,
                    found.Items.Take(MaxItems).Select(c => Item("Conversations", c.OtherName, $"/conversations/{c.Id}")));
            }
            case "read_conversation":
            {
                var id = RequireInt(args, "conversation_id");
                return Result(ctx, await conversations.GetConversationAsync(id), "Read a conversation",
                    new AiLink { Label = "Open conversation", Route = $"/conversations/{id}" });
            }
            case "list_message_recipients":
            {
                var search = Str(args, "search");
                var people = await conversations.GetRecipientsAsync();
                if (search is not null)
                {
                    people = people.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                               (p.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                               NameMatch.Matches(p.Name, search) ||
                                               NameMatch.Matches(p.Detail, search))
                        .ToList();
                }
                return Result(ctx, people.Take(60), "Looked up people you can message");
            }
            case "list_question_banks":
            {
                var search = Str(args, "search");
                var groupId = Int(args, "group_id");
                var active = await ActiveGroupIdsAsync();
                var banks = (await quizQuestions.GetBankLessonsAsync(null))
                    .ToDictionary(b => b.LessonId, b => b.Available);

                // Every lesson, so one without a bank shows as 0 instead of missing.
                var found = (await lessons.GetLessonsAsync(search, groupId)).Items
                    .Where(l => l.GroupId is { } g && active.Contains(g))
                    .ToList();

                if (found.Count == 0 && search is not null)
                {
                    found = (await lessons.GetLessonsAsync(null, groupId)).Items
                        .Where(l => l.GroupId is { } g && active.Contains(g) && NameMatch.Matches(l.Title, search))
                        .ToList();
                }

                var rows = found.Select(l => new
                {
                    lessonId = l.Id,
                    lesson = l.Title,
                    groupId = l.GroupId,
                    group = l.GroupName,
                    bankQuestions = banks.GetValueOrDefault(l.Id)
                }).ToList();

                return Result(ctx, rows, "Checked the question banks");
            }
            case "open_page":
            {
                var route = RequireStr(args, "route");
                if (!SafeRoute().IsMatch(route)) return new ToolCallResult("That is not a ClassBridge page.", "Prepared a link");
                var label = Str(args, "label") ?? route;
                return new ToolCallResult("A button for the page is shown to the teacher.", "Prepared a link",
                    new AiLink { Label = label.Length > 60 ? label[..60] : label, Route = route });
            }
            case "remember":
                return new ToolCallResult(await profiles.RememberAsync(ctx.UserId, RequireStr(args, "note")),
                    "Saved a note to memory");
            default:
                return new ToolCallResult($"Unknown tool '{name}'.", "Tried an unknown tool");
        }
    }

    // What the teacher is asked to confirm; throws when the arguments are not usable.
    public async Task<PreparedAction> DescribeAsync(ToolContext ctx, string name, JsonObject args)
    {
        switch (name)
        {
            case "create_announcement":
            {
                var group = await GroupNameAsync(Int(args, "group_id"));
                var publish = Bool(args, "publish") ?? false;
                return new PreparedAction(
                    publish ? "Publish an announcement" : "Save an announcement draft",
                    $"{group}\n\n{RequireStr(args, "title")}\n\n{RequireStr(args, "body")}");
            }
            case "schedule_session":
            {
                var (start, end) = SessionTimes(args);
                var group = await GroupNameAsync(RequireInt(args, "group_id"));
                return new PreparedAction("Schedule a session",
                    $"{group}\n{RequireStr(args, "title")}\n{Format(start)} – {end:HH:mm}" +
                    (Str(args, "location") is { } location ? $"\n{location}" : ""));
            }
            case "cancel_session":
            {
                var session = await sessions.GetSessionAsync(RequireInt(args, "session_id"))
                              ?? throw new KeyNotFoundException("Session not found.");
                return new PreparedAction("Cancel a session",
                    $"{session.GroupName}\n{session.Title}\n{Format(WorkspaceTime.ToLocal(session.StartsAtUtc, ctx.TimeZoneId))}\n\n{RequireStr(args, "reason")}");
            }
            case "send_message":
            {
                var recipient = await RecipientAsync(RequireStr(args, "recipient_user_id"));
                return new PreparedAction("Send a message", $"{recipient.Name}\n\n{RequireStr(args, "message")}");
            }
            case "reply_to_conversation":
            {
                var conversation = await conversations.GetConversationAsync(RequireInt(args, "conversation_id"));
                return new PreparedAction("Send a reply", $"{conversation.OtherName}\n\n{RequireStr(args, "message")}");
            }
            case "create_quiz":
            {
                var plan = await PlanQuizAsync(ctx, args);
                var lines = plan.Slices.Select(s =>
                    $"{s.Title}: {s.Percent:0.##}% = {s.Questions} question(s) (bank has {s.Bank})");
                return new PreparedAction("Create a quiz (saved as a draft)",
                    $"{plan.GroupName}\n{plan.Title}\n{plan.Total} questions · {plan.Duration} min · pass at {plan.Passing:0.##}%\n" +
                    $"Opens {Format(plan.Opens)} · closes {Format(plan.Closes)}\n\n{string.Join("\n", lines)}\n\n" +
                    "Questions are picked at random from each lesson's bank. You can review and publish it afterwards.");
            }
            case "add_lesson_material":
            {
                var (lesson, file, title, interactive) = await PlanMaterialAsync(ctx, args);
                return new PreparedAction(interactive ? "Add an interactive exercise to a lesson" : "Add a file to a lesson",
                    $"{WithGroup(lesson.Title, lesson.GroupName)}\n{title}\n{file.Name} ({file.Size / 1024} KB)" +
                    (interactive ? "\nStudents fill it in on the page and it is marked. It stays unpublished until you publish it." : ""));
            }
            default:
                throw new InvalidOperationException($"Unknown action '{name}'.");
        }
    }

    private sealed record QuizSlice(int LessonId, string Title, decimal Percent, int Questions, int Bank);

    private sealed record QuizDraft(int GroupId, string GroupName, string Title, int Total, List<QuizSlice> Slices,
        int Duration, decimal Passing, DateTime Opens, DateTime Closes);

    // Checks everything a quiz needs, so the teacher is only asked to confirm a quiz that can be built.
    private async Task<QuizDraft> PlanQuizAsync(ToolContext ctx, JsonObject args)
    {
        var groupId = RequireInt(args, "group_id");
        var groupName = await GroupNameAsync(groupId);

        var shares = new List<QuizPlan.Share>();
        foreach (var item in (args["lessons"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var percent = item["percent"] is JsonValue p && p.TryGetValue(out decimal d) ? d : 0m;
            shares.Add(new QuizPlan.Share(RequireInt(item, "lesson_id"), percent));
        }

        var total = RequireInt(args, "total_questions");
        var slices = QuizPlan.Allocate(total, shares);

        var banks = (await quizQuestions.GetBankLessonsAsync(null)).ToDictionary(b => b.LessonId);
        var result = new List<QuizSlice>();

        foreach (var slice in slices)
        {
            var lesson = await lessons.GetLessonAsync(slice.LessonId)
                         ?? throw new KeyNotFoundException($"Lesson {slice.LessonId} was not found.");

            if (lesson.GroupId != groupId)
            {
                throw new ValidationException($"The lesson \"{lesson.Title}\" belongs to {lesson.GroupName}, not {groupName}.");
            }

            var bank = banks.TryGetValue(slice.LessonId, out var found) ? found.Available : 0;

            if (bank == 0)
            {
                throw new ValidationException(
                    $"The lesson \"{lesson.Title}\" has no question bank, so a quiz cannot be made from it. " +
                    "Tell the teacher and ask what to do instead.");
            }

            if (bank < slice.Questions)
            {
                throw new ValidationException(
                    $"The lesson \"{lesson.Title}\" needs {slice.Questions} questions but its bank has only {bank}. " +
                    "Tell the teacher and ask them to lower the total or the share.");
            }

            result.Add(new QuizSlice(slice.LessonId, lesson.Title, slice.Percent, slice.Questions, bank));
        }

        var opens = Date(args, "opens_at") ?? WorkspaceTime.ToLocal(DateTime.UtcNow, ctx.TimeZoneId).Date.AddDays(1);
        var closes = Date(args, "closes_at") ?? opens.AddDays(7);

        if (closes <= opens)
        {
            throw new ValidationException("The quiz must close after it opens.");
        }

        return new QuizDraft(groupId, groupName, RequireStr(args, "title"), total, result,
            Math.Clamp(Int(args, "duration_minutes") ?? 30, 1, 600),
            args["passing_percent"] is JsonValue pp && pp.TryGetValue(out decimal passing) ? Math.Clamp(passing, 0, 100) : 50m,
            opens, closes);
    }

    private async Task<(LessonListItem Lesson, AttachedFile File, string Title, bool Interactive)> PlanMaterialAsync(
        ToolContext ctx, JsonObject args)
    {
        var lesson = await lessons.GetLessonAsync(RequireInt(args, "lesson_id"))
                     ?? throw new KeyNotFoundException("That lesson was not found.");

        var active = await ActiveGroupIdsAsync();
        if (lesson.GroupId is { } g && !active.Contains(g))
        {
            throw new ValidationException("That lesson belongs to an archived group.");
        }

        var attachmentId = RequireInt(args, "attachment_id");
        var file = ctx.Files?.FirstOrDefault(f => f.Id == attachmentId)
                   ?? throw new KeyNotFoundException("There is no attachment with that number. The teacher must attach the file in the chat first.");

        var isPdf = file.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        var interactive = Bool(args, "interactive");

        if (isPdf && interactive is null)
        {
            throw new ArgumentException(
                "This is a PDF. Ask the teacher whether it must be an interactive exercise (students fill it in on the page and it is marked) " +
                "or a normal file students download, then call this tool again with interactive set.");
        }

        if (interactive == true && !isPdf)
        {
            throw new ValidationException("Only a PDF can become an interactive exercise.");
        }

        var title = Str(args, "title") ?? Path.GetFileNameWithoutExtension(file.Name);
        return (lesson, file, title, interactive == true);
    }

    private async Task<HashSet<int>> ActiveGroupIdsAsync() =>
        (await groups.GetOptionsAsync()).Select(g => g.Id).ToHashSet();

    public async Task<ActionOutcome> ExecuteAsync(ToolContext ctx, string name, JsonObject args)
    {
        switch (name)
        {
            case "create_announcement":
            {
                var groupId = Int(args, "group_id");
                var item = await announcements.CreateAnnouncementAsync(new SaveAnnouncementRequest
                {
                    GroupId = groupId,
                    Title = RequireStr(args, "title"),
                    Body = RequireStr(args, "body")
                });
                var publish = Bool(args, "publish") ?? false;
                if (publish) item = await announcements.SetPublishedAsync(item.Id, true);
                var group = await GroupNameAsync(groupId);
                return new ActionOutcome(
                    $"Announcement {item.Id} {(publish ? "published" : "saved as a draft")}.",
                    publish ? "Announcement published" : "Draft saved",
                    new ActionHabit($"action:announcement:{groupId}", "New announcement", group, "announcement",
                        $"Help me write an announcement for {group}."));
            }
            case "schedule_session":
            {
                var (start, end) = SessionTimes(args);
                var groupId = RequireInt(args, "group_id");
                var created = await sessions.CreateSessionAsync(new SaveSessionRequest
                {
                    GroupId = groupId,
                    Title = RequireStr(args, "title"),
                    StartsAtUtc = WorkspaceTime.ToUtc(start, ctx.TimeZoneId),
                    EndsAtUtc = WorkspaceTime.ToUtc(end, ctx.TimeZoneId),
                    Location = Str(args, "location"),
                    Notes = Str(args, "notes")
                });
                var group = await GroupNameAsync(groupId);
                return new ActionOutcome($"Session {created.Id} scheduled.", "Session scheduled",
                    new ActionHabit($"action:session:{groupId}", "Schedule a session", group, "calendar",
                        $"Schedule the next session for {group}, like the last one."));
            }
            case "cancel_session":
                await sessions.CancelSessionAsync(RequireInt(args, "session_id"),
                    new CancelSessionRequest { Reason = RequireStr(args, "reason") });
                return new ActionOutcome("Session cancelled.", "Session cancelled", null);
            case "send_message":
            {
                var recipient = await RecipientAsync(RequireStr(args, "recipient_user_id"));
                var conversation = await conversations.StartConversationAsync(new StartConversationRequest
                {
                    RecipientUserId = recipient.UserId,
                    Message = RequireStr(args, "message")
                });
                return new ActionOutcome($"Message sent (conversation {conversation.Id}).", "Message sent",
                    new ActionHabit($"action:message:{recipient.UserId}", "Write a message", recipient.Name, "message",
                        $"Help me write a message to {recipient.Name}."));
            }
            case "reply_to_conversation":
                await conversations.SendMessageAsync(RequireInt(args, "conversation_id"),
                    new SendMessageRequest { Body = RequireStr(args, "message") });
                return new ActionOutcome("Reply sent.", "Reply sent", null);
            case "create_quiz":
            {
                var plan = await PlanQuizAsync(ctx, args);
                var quiz = await quizzes.CreateQuizAsync(new SaveQuizRequest
                {
                    GroupId = plan.GroupId,
                    Title = plan.Title,
                    Description = string.Empty,
                    AvailableFromUtc = WorkspaceTime.ToUtc(plan.Opens, ctx.TimeZoneId),
                    AvailableUntilUtc = WorkspaceTime.ToUtc(plan.Closes, ctx.TimeZoneId),
                    DurationMinutes = plan.Duration,
                    PassingPercent = plan.Passing,
                    IsPublished = false
                });

                var added = 0;
                foreach (var slice in plan.Slices.Where(s => s.Questions > 0))
                {
                    await quizQuestions.AddFromBankAsync(quiz.Id,
                        new AddBankQuestionsRequest { LessonId = slice.LessonId, Count = slice.Questions });
                    added += slice.Questions;
                }

                return new ActionOutcome(
                    $"Quiz {quiz.Id} \"{plan.Title}\" saved as a draft with {added} questions. Link: /quizzes/{quiz.Id}/edit",
                    "Quiz created as a draft",
                    new ActionHabit($"action:quiz:{plan.GroupId}", "Create a quiz", plan.GroupName, "quiz",
                        $"Create a quiz for {plan.GroupName} from the question banks."));
            }
            case "add_lesson_material":
            {
                var (lesson, file, title, interactive) = await PlanMaterialAsync(ctx, args);
                await using var stream = File.OpenRead(file.Path);
                var material = await materials.UploadMaterialAsync(lesson.Id, title, file.Name, stream);

                if (!interactive)
                {
                    return new ActionOutcome($"Added \"{material.Title}\" to {lesson.Title}.", "File added to the lesson", null);
                }

                var ebookId = await ebooks.CreateAsync(material.Id);
                return new ActionOutcome(
                    $"Added \"{material.Title}\" to {lesson.Title} and started converting it into an interactive exercise (ebook {ebookId}). " +
                    $"It takes a moment; the teacher then checks the answer spaces and publishes it. Link: /ebooks/{ebookId}/edit",
                    "Interactive exercise started", null);
            }
            default:
                throw new InvalidOperationException($"Unknown action '{name}'.");
        }
    }

    // Messages that are safe to show the model and the teacher.
    public static string Describe(Exception exception) => exception switch
    {
        ValidationException or KeyNotFoundException or InvalidOperationException or ArgumentException
            or FormatException => exception.Message,
        UnauthorizedAccessException => "You do not have permission for that.",
        _ => "That could not be done because of an unexpected error."
    };

    private ToolCallResult Result(ToolContext ctx, object? value, string step, AiLink? link = null,
        IEnumerable<AiLink>? items = null)
    {
        var json = JsonSerializer.Serialize(value, ctx.Json);
        if (json.Length > MaxResultLength)
            json = json[..MaxResultLength] + "…(cut off; ask with a narrower filter, e.g. one group)";
        return new ToolCallResult(json, step, link, items?.ToList());
    }

    private async Task<string> GroupNameAsync(int? groupId)
    {
        if (groupId is null) return "All groups";
        var options = await groups.GetOptionsAsync();
        return options.FirstOrDefault(g => g.Id == groupId)?.Name
               ?? throw new KeyNotFoundException($"Group {groupId} is not one of your groups.");
    }

    private async Task<ConversationRecipient> RecipientAsync(string userId) =>
        (await conversations.GetRecipientsAsync()).FirstOrDefault(r => r.UserId == userId)
        ?? throw new KeyNotFoundException("That person is not someone you can message. Use list_message_recipients.");

    private static (DateTime Start, DateTime End) SessionTimes(JsonObject args)
    {
        var start = Date(args, "starts_at") ?? throw new FormatException("starts_at must be yyyy-MM-dd HH:mm.");
        var minutes = Math.Clamp(RequireInt(args, "duration_minutes"), 10, 600);
        return (start, start.AddMinutes(minutes));
    }

    private static string Format(DateTime local) => local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static int? Int(JsonObject args, string key) => args[key] switch
    {
        JsonValue v when v.TryGetValue(out int i) => i,
        JsonValue v when v.TryGetValue(out double d) => (int)d,
        JsonValue v when v.TryGetValue(out string? s) && int.TryParse(s, out var parsed) => parsed,
        _ => null
    };

    private static int RequireInt(JsonObject args, string key) =>
        Int(args, key) ?? throw new ArgumentException($"{key} is required.");

    private static string? Str(JsonObject args, string key) =>
        args[key] is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private static string RequireStr(JsonObject args, string key) =>
        Str(args, key) ?? throw new ArgumentException($"{key} is required.");

    private static bool? Bool(JsonObject args, string key) => args[key] switch
    {
        JsonValue v when v.TryGetValue(out bool b) => b,
        JsonValue v when v.TryGetValue(out string? s) && bool.TryParse(s, out var parsed) => parsed,
        _ => null
    };

    private static DateTime? Date(JsonObject args, string key)
    {
        var text = Str(args, key);
        if (text is null) return null;
        string[] formats = ["yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd"];
        return DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : throw new FormatException($"{key} must look like 2026-12-20 or 2026-12-20 16:00.");
    }

    // Relative paths inside the portal only.
    [GeneratedRegex(@"^/[a-z0-9\-/]*$")]
    private static partial Regex SafeRoute();

    // Tool results show the teacher's local time, whatever the field is called.
    private sealed class LocalTimeConverter(string timeZoneId) : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDateTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(WorkspaceTime.Format(value, timeZoneId));
    }

    // Photos and files are useless to the model and would crowd out the data.
    private sealed class NoBytesConverter : JsonConverter<byte[]>
    {
        public override byte[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => [];

        public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options) =>
            writer.WriteNullValue();
    }
}
