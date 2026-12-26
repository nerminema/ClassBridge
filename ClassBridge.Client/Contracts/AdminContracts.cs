using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// ------------------------------------------------------------------ overview

public sealed class AdminOverview
{
    public int Teachers { get; set; }
    public int Assistants { get; set; }
    public int Students { get; set; }
    public int Parents { get; set; }
    public int Admins { get; set; }
    public int DisabledUsers { get; set; }
    public int NewUsersLast30Days { get; set; }

    public int Groups { get; set; }
    public int SuspendedGroups { get; set; }
    public int ArchivedGroups { get; set; }

    public decimal VolumeThisMonthEgp { get; set; }
    public decimal FeesThisMonthEgp { get; set; }
    public int PaymentsThisMonth { get; set; }
    public int FailedPaymentsThisMonth { get; set; }

    // Pending for more than 10 minutes: the charge was interrupted.
    public int StuckPendingPayments { get; set; }

    public decimal PayoutsDueEgp { get; set; }
    public decimal PlatformFeePercent { get; set; }

    public List<AdminUserListItem> RecentUsers { get; set; } = [];
    public List<AdminAuditItem> RecentActions { get; set; } = [];
}

// --------------------------------------------------------------------- users

public class AdminUserListItem
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public List<string> Roles { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; }
    public bool IsDisabled { get; set; }
    public bool IsLockedOut { get; set; }
    public bool EmailConfirmed { get; set; }
}

public sealed class AdminUserDetails : AdminUserListItem
{
    public DateTime? DisabledAtUtc { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public int AccessFailedCount { get; set; }
    public bool HasPassword { get; set; }
    public bool IsSelf { get; set; }

    public int WorkspacesOwned { get; set; }
    public int GroupsOwned { get; set; }
    public int GroupMemberships { get; set; }
    public int PaidPayments { get; set; }
    public decimal PaidTotalEgp { get; set; }

    // Set only when this user owns a workspace (a teacher).
    public decimal? PlatformFeeDiscountPercent { get; set; }
    public decimal StandardPlatformFeePercent { get; set; }

    public string? ParentUserId { get; set; }
    public string? ParentName { get; set; }
    public int LinkedChildren { get; set; }
}

public sealed class AdminUserListResponse
{
    public List<AdminUserListItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public sealed class SetUserRoleRequest
{
    [Required]
    public string Role { get; set; } = string.Empty;
}

public sealed class SetAdminRequest
{
    public bool IsAdmin { get; set; }
}

public sealed class SetPlatformFeeDiscountRequest
{
    [Range(0, 50, ErrorMessage = "Enter a discount between 0 and 50 percentage points.")]
    public decimal? DiscountPercent { get; set; }
}

// -------------------------------------------------------------------- groups

public sealed class AdminGroupItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? WorkspaceName { get; set; }
    public string? OwnerUserId { get; set; }
    public string? OwnerName { get; set; }
    public string? OwnerEmail { get; set; }
    public int ActiveMembers { get; set; }
    public int ActiveStudents { get; set; }
    public decimal JoinFeeEgp { get; set; }
    public decimal CollectedEgp { get; set; }
    public bool IsArchived { get; set; }
    public bool IsSuspended { get; set; }
    public DateTime? SuspendedAtUtc { get; set; }
    public string? SuspensionReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class AdminGroupListResponse
{
    public List<AdminGroupItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public sealed class SuspendGroupRequest
{
    [StringLength(300)]
    public string? Reason { get; set; }
}

public sealed class SetPayoutMinimumRequest
{
    [Range(1, GroupPricing.MaxMinStudents, ErrorMessage = "Enter a number of students between 1 and 1000.")]
    public int MinStudents { get; set; } = GroupPricing.DefaultMinStudents;
}

// ------------------------------------------- organizations

public sealed class AdminOrganizationItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public int PlacesCount { get; set; }
    public List<string> Phones { get; set; } = [];
    public string OwnerUserId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string? OwnerEmail { get; set; }

    // The owner's account is disabled: it has to be enabled first.
    public bool OwnerIsDisabled { get; set; }

    public int Teachers { get; set; }
    public int Assistants { get; set; }
    public int Managers { get; set; }
    public int Groups { get; set; }
    public int ActiveStudents { get; set; }
    public decimal CollectedEgp { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

// ------------------------------------------- group inspection (read only)

// Everything inside one group, for quality control. Includes drafts and
// archived items so admins see what the teacher sees.
public sealed class AdminGroupInspection
{
    public AdminGroupItem Group { get; set; } = new();
    public string? Description { get; set; }
    public int RenewalDay { get; set; }

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;
    public int MinStudentsForPayout { get; set; }
    public bool PayoutUnlocked { get; set; }

    public List<AdminGroupMemberItem> Members { get; set; } = [];
    public List<AdminLessonItem> Lessons { get; set; } = [];
    public List<AdminAssignmentItem> Assignments { get; set; } = [];
    public List<AdminQuizItem> Quizzes { get; set; } = [];
    public List<AdminSessionItem> Sessions { get; set; } = [];
    public List<AdminAnnouncementItem> Announcements { get; set; } = [];
}

public sealed class AdminGroupMemberItem
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime JoinedAtUtc { get; set; }
    public DateTime? PaidUntilUtc { get; set; }
}

public sealed class AdminLessonItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Summary { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<AdminMaterialItem> Materials { get; set; } = [];
}

public sealed class AdminMaterialItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsPublished { get; set; }
    public DateTime UploadedAtUtc { get; set; }
}

public sealed class AdminAssignmentItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Instructions { get; set; } = string.Empty;
    public DateTime DueAtUtc { get; set; }
    public decimal MaxScore { get; set; }
    public bool AllowLateSubmissions { get; set; }
    public int LatePenaltyPercent { get; set; }
    public bool IsPublished { get; set; }
    public bool IsArchived { get; set; }
    public int Submissions { get; set; }
    public int Graded { get; set; }
}

public sealed class AdminQuizItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime AvailableFromUtc { get; set; }
    public DateTime AvailableUntilUtc { get; set; }
    public int DurationMinutes { get; set; }
    public int? MaxAttempts { get; set; }
    public decimal PassingPercent { get; set; }
    public bool IsPublished { get; set; }
    public bool IsArchived { get; set; }
    public int SubmittedAttempts { get; set; }
    public List<AdminQuizQuestionItem> Questions { get; set; } = [];
}

public sealed class AdminQuizQuestionItem
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public decimal Points { get; set; }
    public string? ModelAnswer { get; set; }
    public List<AdminQuizOptionItem> Options { get; set; } = [];
}

public sealed class AdminQuizOptionItem
{
    public string Text { get; set; } = string.Empty;
    public string? MatchText { get; set; }
    public bool IsCorrect { get; set; }
    public int SortOrder { get; set; }
}

public sealed class AdminSessionItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public string? Location { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class AdminAnnouncementItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public bool IsArchived { get; set; }
    public bool IsForThisGroup { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

// ------------------------------------------------------------------ payments

public sealed class AdminPaymentQuery
{
    // "Pending", "Paid", "Failed" or empty for all.
    public string? Status { get; set; }

    // "Join", "Renewal" or empty for all.
    public string? Kind { get; set; }

    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    // Group name, student name or email, or reference.
    public string? Search { get; set; }

    public int Page { get; set; } = 1;

    public string ToQueryString() =>
        $"status={Uri.EscapeDataString(Status ?? "")}&kind={Uri.EscapeDataString(Kind ?? "")}" +
        $"&from={From:yyyy-MM-dd}&to={To:yyyy-MM-dd}&search={Uri.EscapeDataString(Search ?? "")}&page={Page}";
}

public sealed class AdminPaymentItem
{
    public int Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string? StudentUserId { get; set; }
    public string? StudentName { get; set; }
    public string? StudentEmail { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public decimal AmountEgp { get; set; }
    public decimal PlatformFeeEgp { get; set; }
    public string? Reference { get; set; }
    public string? FailureReason { get; set; }
}

public sealed class AdminPaymentListResponse
{
    public List<AdminPaymentItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }

    // Totals of the paid payments that match the filter.
    public decimal PaidGrossEgp { get; set; }
    public decimal PaidFeesEgp { get; set; }
}

// ------------------------------------------------------------------- payouts

public sealed class AdminPayoutGroupItem
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string? OwnerName { get; set; }
    public string? OwnerEmail { get; set; }
    public bool PayoutUnlocked { get; set; }
    public decimal CollectedEgp { get; set; }
    public decimal FeesEgp { get; set; }
    public decimal PaidOutEgp { get; set; }
    public decimal DueEgp { get; set; }
}

public sealed class AdminPayoutHistoryItem
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public decimal AmountEgp { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime PaidAtUtc { get; set; }
    public string? PaidByEmail { get; set; }
}

public sealed class AdminPayoutsResponse
{
    public List<AdminPayoutGroupItem> Groups { get; set; } = [];
    public List<AdminPayoutHistoryItem> History { get; set; } = [];

    // Teachers who asked to withdraw what is waiting for them.
    public List<AdminWithdrawalRequest> Withdrawals { get; set; } = [];
}

// A teacher's withdrawal request, with the full account to send the money to.
public sealed class AdminWithdrawalRequest
{
    public string TeacherName { get; set; } = string.Empty;
    public string? TeacherEmail { get; set; }
    public decimal RequestedEgp { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public WithdrawalInfo? Withdrawal { get; set; }
}

public sealed class RecordPayoutRequest
{
    [Range(1, int.MaxValue)]
    public int GroupId { get; set; }

    [Range(typeof(decimal), "0.01", "10000000", ErrorMessage = "Enter an amount greater than zero.")]
    public decimal AmountEgp { get; set; }

    [StringLength(100)]
    public string? Reference { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}

// ------------------------------------------------------- providers and fees

public sealed class AdminProviderItem
{
    public string MethodId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public bool HasMerchantId { get; set; }
    public bool HasApiKey { get; set; }
    public bool HasSecretKey { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public sealed class AdminProvidersResponse
{
    public List<AdminProviderItem> Providers { get; set; } = [];
    public decimal PlatformFeePercent { get; set; }
}

public sealed class SaveProviderRequest
{
    [Required]
    public string MethodId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }

    // Empty keeps the saved value.
    [StringLength(500)] public string? MerchantId { get; set; }
    [StringLength(500)] public string? ApiKey { get; set; }
    [StringLength(500)] public string? SecretKey { get; set; }
}

public sealed class SaveProvidersRequest
{
    public List<SaveProviderRequest> Providers { get; set; } = [];

    [Range(typeof(decimal), "0", "50", ErrorMessage = "The platform fee must be between 0 and 50%.")]
    public decimal PlatformFeePercent { get; set; }
}

// ------------------------------------------------------------------- AI key

// Which key the AI features are using.
public enum AiKeySource
{
    None,
    Configuration,
    Saved
}

// The key itself is never sent to the browser, only its last characters.
public sealed class AdminAiSettings
{
    public bool AssistantEnabled { get; set; }
    public AiKeySource KeyInUse { get; set; }
    // True with KeyInUse not Saved means the saved key cannot be decrypted.
    public bool HasSavedKey { get; set; }
    public string? KeyEnding { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public sealed class SaveAiKeyRequest
{
    [Required(ErrorMessage = "Enter the API key.")]
    [StringLength(500, ErrorMessage = "The API key is too long.")]
    [RegularExpression(@"^\s*[!-~]+\s*$", ErrorMessage = "The API key cannot contain spaces or non-English characters.")]
    public string ApiKey { get; set; } = string.Empty;
}

// --------------------------------------------------------------------- audit

public sealed class AdminAuditItem
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string? TargetId { get; set; }
    public string? Details { get; set; }
}

public sealed class AdminAuditListResponse
{
    public List<AdminAuditItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public sealed class AdminActionResult
{
    public string Message { get; set; } = string.Empty;
}

public sealed class AdminOperationException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
