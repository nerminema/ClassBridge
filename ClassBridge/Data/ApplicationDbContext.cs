using ClassBridge.Client.Contracts;
using ClassBridge.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<WorkspaceMember> WorkspaceMembers =>
        Set<WorkspaceMember>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();

    public DbSet<GroupPayment> GroupPayments => Set<GroupPayment>();

    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();


    public DbSet<Lesson> Lessons => Set<Lesson>();

    public DbSet<LessonMaterial> LessonMaterials =>
        Set<LessonMaterial>();

    public DbSet<MaterialVariant> MaterialVariants =>
        Set<MaterialVariant>();

    // File bytes are read and written by DbFileStore, never through EF.
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    public DbSet<MonthlyPublication> MonthlyPublications => Set<MonthlyPublication>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationMarker> NotificationMarkers =>
        Set<NotificationMarker>();

    public DbSet<NotificationPreference> NotificationPreferences =>
        Set<NotificationPreference>();

    public DbSet<NotificationDelivery> NotificationDeliveries =>
        Set<NotificationDelivery>();

    public DbSet<TeacherGoogleConnection> TeacherGoogleConnections => Set<TeacherGoogleConnection>();
    public DbSet<Assignment> Assignments => Set<Assignment>();

    public DbSet<AssignmentMaterial> AssignmentMaterials => Set<AssignmentMaterial>();

    public DbSet<HomeworkSubmission> HomeworkSubmissions =>
        Set<HomeworkSubmission>();

    public DbSet<HomeworkSubmissionFile> HomeworkSubmissionFiles =>
        Set<HomeworkSubmissionFile>();

    public DbSet<Quiz> Quizzes => Set<Quiz>();

    public DbSet<QuizQuestion> QuizQuestions => Set<QuizQuestion>();

    public DbSet<QuizQuestionOption> QuizQuestionOptions => Set<QuizQuestionOption>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<ConversationMessage> ConversationMessages =>
        Set<ConversationMessage>();

    public DbSet<Complaint> Complaints => Set<Complaint>();

    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();

    public DbSet<QuizAttemptAnswer> QuizAttemptAnswers => Set<QuizAttemptAnswer>();

    public DbSet<QuizRecording> QuizRecordings => Set<QuizRecording>();

    public DbSet<QuestionBankItem> QuestionBankItems => Set<QuestionBankItem>();

    public DbSet<QuestionBankOption> QuestionBankOptions => Set<QuestionBankOption>();

    public DbSet<GradeRevision> GradeRevisions => Set<GradeRevision>();

    public DbSet<GroupPayout> GroupPayouts => Set<GroupPayout>();

    public DbSet<PaymentProviderSetting> PaymentProviderSettings => Set<PaymentProviderSetting>();

    public DbSet<ReferrerProfile> Referrers => Set<ReferrerProfile>();
    public DbSet<TeacherWithdrawal> TeacherWithdrawals => Set<TeacherWithdrawal>();
    public DbSet<StaffChat> StaffChats => Set<StaffChat>();
    public DbSet<StaffChatMessage> StaffChatMessages => Set<StaffChatMessage>();
    public DbSet<StaffChatRead> StaffChatReads => Set<StaffChatRead>();

    public DbSet<ReferredTeacher> ReferredTeachers => Set<ReferredTeacher>();

    public DbSet<ReferralPayout> ReferralPayouts => Set<ReferralPayout>();

    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();

    public DbSet<AdminAuditEntry> AdminAuditEntries => Set<AdminAuditEntry>();

    public DbSet<Subject> Subjects => Set<Subject>();

    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();

    public DbSet<WorkspaceAuditEntry> WorkspaceAuditEntries => Set<WorkspaceAuditEntry>();

    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();

    public DbSet<LessonWatch> LessonWatches => Set<LessonWatch>();

    public DbSet<AttendanceChange> AttendanceChanges => Set<AttendanceChange>();

    public DbSet<MessagingLimit> MessagingLimits => Set<MessagingLimit>();

    public DbSet<TeacherActivity> TeacherActivities => Set<TeacherActivity>();

    public DbSet<TeacherAiProfile> TeacherAiProfiles => Set<TeacherAiProfile>();

    public DbSet<Ebook> Ebooks => Set<Ebook>();

    public DbSet<EbookPage> EbookPages => Set<EbookPage>();

    public DbSet<EbookField> EbookFields => Set<EbookField>();

    public DbSet<EbookAttempt> EbookAttempts => Set<EbookAttempt>();

    public DbSet<EbookAnswer> EbookAnswers => Set<EbookAnswer>();

    // Organizations: centres that manage several teachers.
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<OrganizationAnnouncement> OrganizationAnnouncements => Set<OrganizationAnnouncement>();
    public DbSet<GroupPriceRequest> GroupPriceRequests => Set<GroupPriceRequest>();
    public DbSet<OrganizationAuditEntry> OrganizationAuditEntries => Set<OrganizationAuditEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity user.
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(user => user.FullName)
                .HasMaxLength(150);
        });

        // Platform admin.
        builder.Entity<GroupPayout>(entity =>
        {
            entity.ToTable("GroupPayouts");
            entity.Property(payout => payout.AmountEgp).HasPrecision(18, 2);
            entity.Property(payout => payout.Reference).HasMaxLength(100);
            entity.Property(payout => payout.Note).HasMaxLength(300);
            entity.Property(payout => payout.PaidByUserId).HasMaxLength(450).IsRequired();
            entity.HasOne(payout => payout.Group)
                .WithMany()
                .HasForeignKey(payout => payout.GroupId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(payout => payout.GroupId);
        });

        builder.Entity<ReferrerProfile>(entity =>
        {
            entity.ToTable("Referrers");
            entity.HasKey(item => item.UserId);
            entity.Property(item => item.SharePercent).HasPrecision(5, 2);
            entity.Property(item => item.SetupKeyHash).HasMaxLength(64);
            entity.Property(item => item.WithdrawalRequestedEgp).HasPrecision(18, 2);
            entity.Property(item => item.WithdrawalMethod).HasMaxLength(20);
            entity.Property(item => item.WithdrawalDetailsProtected).HasMaxLength(2000);
            entity.HasOne(item => item.User)
                .WithOne()
                .HasForeignKey<ReferrerProfile>(item => item.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<StaffChat>(entity =>
        {
            entity.ToTable("StaffChats");
            entity.Property(item => item.Name).HasMaxLength(60);
            entity.HasIndex(item => item.WorkspaceId).IsUnique();
            entity.HasOne(item => item.Workspace)
                .WithMany()
                .HasForeignKey(item => item.WorkspaceId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<StaffChatMessage>(entity =>
        {
            entity.ToTable("StaffChatMessages");
            entity.Property(item => item.Body).HasMaxLength(2000);
            entity.HasIndex(item => new { item.StaffChatId, item.SentAtUtc });
            entity.HasOne(item => item.Chat)
                .WithMany(chat => chat.Messages)
                .HasForeignKey(item => item.StaffChatId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Sender)
                .WithMany()
                .HasForeignKey(item => item.SenderUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<StaffChatRead>(entity =>
        {
            entity.ToTable("StaffChatReads");
            entity.HasKey(item => new { item.StaffChatId, item.UserId });
            entity.Property(item => item.UserId).HasMaxLength(128);
            entity.HasOne<StaffChat>()
                .WithMany()
                .HasForeignKey(item => item.StaffChatId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TeacherWithdrawal>(entity =>
        {
            entity.ToTable("TeacherWithdrawals");
            entity.HasKey(item => item.UserId);
            entity.Property(item => item.Method).HasMaxLength(20);
            entity.Property(item => item.DetailsProtected).HasMaxLength(2000);
            entity.Property(item => item.RequestedEgp).HasPrecision(18, 2);
            entity.HasOne(item => item.User)
                .WithOne()
                .HasForeignKey<TeacherWithdrawal>(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReferredTeacher>(entity =>
        {
            entity.ToTable("ReferredTeachers");
            entity.HasKey(item => item.TeacherUserId);
            entity.HasOne(item => item.TeacherUser)
                .WithMany()
                .HasForeignKey(item => item.TeacherUserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Referrer)
                .WithMany()
                .HasForeignKey(item => item.ReferrerUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ReferralPayout>(entity =>
        {
            entity.ToTable("ReferralPayouts");
            entity.Property(item => item.AmountEgp).HasPrecision(18, 2);
            entity.Property(item => item.Method).HasMaxLength(20).IsRequired();
            entity.Property(item => item.Reference).HasMaxLength(100);
            entity.Property(item => item.Note).HasMaxLength(300);
            entity.Property(item => item.PaidByUserId).HasMaxLength(450).IsRequired();
            entity.HasOne(item => item.Referrer)
                .WithMany()
                .HasForeignKey(item => item.ReferrerUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PaymentProviderSetting>(entity =>
        {
            entity.ToTable("PaymentProviderSettings");
            entity.Property(item => item.MethodId).HasMaxLength(30).IsRequired();
            entity.HasIndex(item => item.MethodId).IsUnique();
            entity.Property(item => item.MerchantIdProtected).HasMaxLength(1000);
            entity.Property(item => item.ApiKeyProtected).HasMaxLength(1000);
            entity.Property(item => item.SecretKeyProtected).HasMaxLength(1000);
        });

        builder.Entity<PlatformSettings>(entity =>
        {
            entity.ToTable("PlatformSettings");
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.PlatformFeePercent).HasPrecision(5, 2);
            entity.Property(item => item.AiApiKeyProtected).HasMaxLength(1000);
        });

        builder.Entity<AdminAuditEntry>(entity =>
        {
            entity.ToTable("AdminAuditEntries");
            entity.Property(item => item.ActorUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.ActorEmail).HasMaxLength(256);
            entity.Property(item => item.Action).HasMaxLength(60).IsRequired();
            entity.Property(item => item.TargetType).HasMaxLength(30).IsRequired();
            entity.Property(item => item.TargetId).HasMaxLength(450);
            entity.Property(item => item.Details).HasMaxLength(500);
            entity.HasIndex(item => item.CreatedAtUtc);
        });

        // Subjects, terms and the workspace audit log.
        builder.Entity<Subject>(entity =>
        {
            entity.ToTable("Subjects");
            entity.Property(item => item.Name).HasMaxLength(100).IsRequired();
            entity.Property(item => item.Code).HasMaxLength(20);
            entity.HasIndex(item => new { item.WorkspaceId, item.Name }).IsUnique();
            entity.HasOne(item => item.Workspace)
                .WithMany()
                .HasForeignKey(item => item.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AcademicTerm>(entity =>
        {
            entity.ToTable("AcademicTerms");
            entity.Property(item => item.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(item => new { item.WorkspaceId, item.Name }).IsUnique();
            entity.HasOne(item => item.Workspace)
                .WithMany()
                .HasForeignKey(item => item.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<WorkspaceAuditEntry>(entity =>
        {
            entity.ToTable("WorkspaceAuditEntries");
            entity.Property(item => item.ActorUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.Action).HasMaxLength(60).IsRequired();
            entity.Property(item => item.TargetType).HasMaxLength(30).IsRequired();
            entity.Property(item => item.TargetId).HasMaxLength(450);
            entity.Property(item => item.TargetName).HasMaxLength(200);
            entity.Property(item => item.Details).HasMaxLength(500);
            entity.HasIndex(item => new { item.WorkspaceId, item.Id });
            entity.HasOne<Workspace>()
                .WithMany()
                .HasForeignKey(item => item.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Workspaces.
        builder.Entity<Workspace>(entity =>
        {
            entity.ToTable("Workspaces");
            entity.Property(w => w.AttendanceThreshold).HasDefaultValue(85);
            entity.Property(w => w.TimeZoneId).HasDefaultValue("Africa/Cairo");

            entity.HasKey(workspace => workspace.Id);

            entity.Property(workspace => workspace.Name)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(workspace => workspace.OwnerUserId)
                .IsRequired();

            entity.Property(workspace => workspace.PlatformFeeDiscountPercent)
                .HasPrecision(5, 2);

            entity.HasOne(workspace => workspace.OwnerUser)
                .WithMany()
                .HasForeignKey(workspace => workspace.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(workspace => workspace.Organization)
                .WithMany()
                .HasForeignKey(workspace => workspace.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Workspace memberships.
        builder.Entity<WorkspaceMember>(entity =>
        {
            entity.ToTable("WorkspaceMembers");

            entity.HasKey(member => new
            {
                member.WorkspaceId,
                member.UserId
            });

            entity.HasOne(member => member.Workspace)
                .WithMany(workspace => workspace.Members)
                .HasForeignKey(member => member.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(member => member.User)
                .WithMany()
                .HasForeignKey(member => member.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Student profiles.
        builder.Entity<Student>(entity =>
        {
            entity.ToTable("Students");

            entity.HasKey(student => student.Id);

            entity.Property(student => student.StudentCode)
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(student => student.FullName)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(student => student.Email)
                .HasMaxLength(256);

            entity.Property(student => student.PhoneNumber)
                .HasMaxLength(30);

            // Student codes must be unique within a workspace.
            entity.HasIndex(student => new
            {
                student.WorkspaceId,
                student.StudentCode
            })
            .IsUnique();

            // One student profile per linked account in each workspace.
            // Profiles without accounts are allowed.
            entity.HasIndex(student => new
            {
                student.WorkspaceId,
                student.UserId
            })
            .IsUnique()
            .HasFilter("[UserId] IS NOT NULL");

            entity.HasOne(student => student.Workspace)
                .WithMany(workspace => workspace.Students)
                .HasForeignKey(student => student.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            // A linked account must belong to the same workspace.
            entity.HasOne(student => student.AccountMembership)
                .WithMany()
                .HasForeignKey(student => new
                {
                    student.WorkspaceId,
                    student.UserId
                })
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Teaching groups.
        builder.Entity<Group>(entity =>
        {
            entity.ToTable("Groups");

            entity.HasKey(group => group.Id);

            entity.Property(group => group.Name)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(group => group.Description)
                .HasMaxLength(500);

            entity.Property(group => group.SuspensionReason)
                .HasMaxLength(300);

            entity.Property(group => group.StudentCodePrefix)
                .HasMaxLength(StudentCodeSequence.MaxPrefix);

            entity.Property(group => group.StudentCodeStart)
                .HasMaxLength(StudentCodeSequence.MaxDigits);

            entity.Property(group => group.OwnerUserId)
                .IsRequired();

            entity.Property(group => group.JoinFeeEgp)
                .HasPrecision(18, 2);

            entity.Property(group => group.JoinToken)
                .HasMaxLength(64)
                .IsRequired();

            // The group link is looked up by this value.
            entity.HasIndex(group => group.JoinToken)
                .IsUnique();

            entity.HasOne(group => group.Workspace)
                .WithMany()
                .HasForeignKey(group => group.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(group => group.OwnerUser)
                .WithMany()
                .HasForeignKey(group => group.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(group => group.Subject)
                .WithMany()
                .HasForeignKey(group => group.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(group => group.Term)
                .WithMany()
                .HasForeignKey(group => group.TermId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(group => new
            {
                group.WorkspaceId,
                group.Name
            });
        });

        // Payments for joining and renewing a group.
        builder.Entity<GroupPayment>(entity =>
        {
            entity.ToTable("GroupPayments");

            entity.HasKey(payment => payment.Id);

            entity.Property(payment => payment.AmountEgp)
                .HasPrecision(18, 2);

            entity.Property(payment => payment.PlatformFeeEgp)
                .HasPrecision(18, 2);

            entity.HasIndex(payment => payment.CreatedAtUtc);

            entity.Property(payment => payment.ReferrerUserId)
                .HasMaxLength(450);

            entity.Property(payment => payment.TeacherUserId)
                .HasMaxLength(450);

            entity.Property(payment => payment.CashRecordedByUserId)
                .HasMaxLength(450);

            entity.Property(payment => payment.ReferralShareEgp)
                .HasPrecision(18, 2);

            entity.HasIndex(payment => payment.ReferrerUserId);

            entity.Property(payment => payment.ProviderReference)
                .HasMaxLength(100);

            entity.Property(payment => payment.FailureReason)
                .HasMaxLength(300);

            entity.HasOne(payment => payment.Group)
                .WithMany()
                .HasForeignKey(payment => payment.GroupId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(payment => payment.StudentUser)
                .WithMany()
                .HasForeignKey(payment => payment.StudentUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(payment => payment.PaidByUser)
                .WithMany()
                .HasForeignKey(payment => payment.PaidByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(payment => payment.Lesson)
                .WithMany(lesson => lesson.Payments)
                .HasForeignKey(payment => payment.LessonId)
                .OnDelete(DeleteBehavior.Restrict);

            // "Has this student bought this lesson?"
            entity.HasIndex(payment => new
            {
                payment.LessonId,
                payment.StudentUserId,
                payment.Status
            });

            entity.HasIndex(payment => new
            {
                payment.GroupId,
                payment.Status
            });

            entity.HasIndex(payment => new
            {
                payment.GroupId,
                payment.StudentUserId
            });
        });

        // Group memberships: one row per person and group.
        builder.Entity<GroupMember>(entity =>
        {
            entity.Property(m => m.AttendanceLevel).HasDefaultValue(Client.Contracts.AttendanceAccess.Correct).HasSentinel(Client.Contracts.AttendanceAccess.Correct).IsConcurrencyToken();
            entity.Property(m => m.ManageStudents).HasDefaultValue(true).IsConcurrencyToken();
            entity.ToTable("GroupMembers");

            entity.HasKey(member => member.Id);

            entity.HasIndex(member => new
            {
                member.GroupId,
                member.UserId
            })
            .IsUnique();

            entity.HasIndex(member => new
            {
                member.UserId,
                member.Status
            });

            entity.HasOne(member => member.Group)
                .WithMany(group => group.Members)
                .HasForeignKey(member => member.GroupId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(member => member.User)
                .WithMany()
                .HasForeignKey(member => member.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Class sessions.
        builder.Entity<ClassSession>(entity =>
        {
            entity.ToTable("ClassSessions");

            entity.HasKey(session => session.Id);

            entity.Property(session => session.Title)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(session => session.Location)
                .HasMaxLength(200);

            entity.Property(session => session.Notes)
                .HasMaxLength(1000);

            entity.Property(session => session.CancellationReason)
                .HasMaxLength(500);

            entity.HasOne(session => session.Workspace)
                .WithMany()
                .HasForeignKey(session => session.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(session => session.Group)
                .WithMany()
                .HasForeignKey(session => session.GroupId)
                .OnDelete(DeleteBehavior.Restrict);

            // Calendar queries filter by workspace, group and date.
            entity.HasIndex(session => new
            {
                session.WorkspaceId,
                session.GroupId,
                session.StartsAtUtc
            });

            // One attendance session per lesson and group, however many
            // students scan at once.
            entity.HasOne<Lesson>()
                .WithMany()
                .HasForeignKey(session => session.AttendanceForLessonId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(session => new { session.AttendanceForLessonId, session.GroupId })
                .IsUnique()
                .HasFilter("[AttendanceForLessonId] IS NOT NULL");
        });

        builder.Entity<LessonWatch>(entity =>
        {
            entity.ToTable("LessonWatches");

            entity.HasOne(watch => watch.Workspace)
                .WithMany()
                .HasForeignKey(watch => watch.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Lesson>()
                .WithMany()
                .HasForeignKey(watch => watch.LessonId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Student>()
                .WithMany()
                .HasForeignKey(watch => watch.StudentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(watch => new { watch.LessonId, watch.StudentId }).IsUnique();
        });

        // Lessons.
        builder.Entity<Lesson>(entity =>
        {
            entity.ToTable("Lessons");

            entity.HasKey(lesson => lesson.Id);

            entity.Property(lesson => lesson.Title)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(lesson => lesson.Summary)
                .HasMaxLength(4000);

            entity.Property(lesson => lesson.PriceEgp)
                .HasPrecision(18, 2);

            entity.HasOne(lesson => lesson.Workspace)
                .WithMany()
                .HasForeignKey(lesson => lesson.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(lesson => lesson.Session)
                .WithMany()
                .HasForeignKey(lesson => lesson.SessionId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(lesson => lesson.Group)
                .WithMany()
                .HasForeignKey(lesson => lesson.GroupId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(lesson => new
            {
                lesson.WorkspaceId,
                lesson.GroupId,
                lesson.CreatedAtUtc
            });
        });

        // Uploaded file bytes (see DbFileStore).
        builder.Entity<StoredFile>(entity =>
        {
            entity.ToTable("StoredFiles");
            entity.HasKey(file => file.Id);

            entity.Property(file => file.Key)
                .HasMaxLength(300)
                .IsRequired();

            entity.HasIndex(file => file.Key).IsUnique();

            // Shadow property: EF never loads it, so listing files stays cheap.
            entity.Property<byte[]>("Content")
                .HasColumnType("varbinary(max)")
                .IsRequired();
        });

        // Lesson materials.
        builder.Entity<LessonMaterial>(entity =>
        {
            entity.ToTable("LessonMaterials");

            entity.HasKey(material => material.Id);

            entity.Property(material => material.Title)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(material => material.FileName)
                .HasMaxLength(260)
                .IsRequired();

            entity.Property(material => material.ContentType)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(material => material.StoredFileName)
                .HasMaxLength(100)
                .IsRequired();

            entity.HasOne(material => material.Workspace)
                .WithMany()
                .HasForeignKey(material => material.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(material => material.Lesson)
                .WithMany(lesson => lesson.Materials)
                .HasForeignKey(material => material.LessonId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(material => material.UploadedByUser)
                .WithMany()
                .HasForeignKey(material => material.UploadedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(material => new
            {
                material.WorkspaceId,
                material.LessonId
            });
        });

        // Lesson video variants (lower-resolution encodes for the quality menu).
        builder.Entity<MaterialVariant>(entity =>
        {
            entity.ToTable("MaterialVariants");

            entity.HasKey(variant => variant.Id);

            entity.Property(variant => variant.Label)
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(variant => variant.StoredFileName)
                .HasMaxLength(100)
                .IsRequired();

            entity.HasOne(variant => variant.Material)
                .WithMany(material => material.Variants)
                .HasForeignKey(variant => variant.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(variant => variant.MaterialId);
        });

        // Announcements.
        builder.ApplyConfiguration(new AnnouncementConfiguration());

        // Notifications.
        builder.ApplyConfiguration(new NotificationConfiguration());

        // Notification preferences.
        builder.ApplyConfiguration(new NotificationPreferenceConfiguration());

        // Notification deliveries.
        builder.ApplyConfiguration(new NotificationDeliveryConfiguration());

        // Quizzes.
        builder.ApplyConfiguration(new QuizConfiguration());
        builder.ApplyConfiguration(new QuizQuestionConfiguration());
        builder.ApplyConfiguration(new QuizQuestionOptionConfiguration());
        builder.ApplyConfiguration(new QuizAttemptConfiguration());
        builder.ApplyConfiguration(new QuizAttemptAnswerConfiguration());
        builder.ApplyConfiguration(new QuizRecordingConfiguration());
        builder.ApplyConfiguration(new QuestionBankItemConfiguration());
        builder.ApplyConfiguration(new QuestionBankOptionConfiguration());
        builder.ApplyConfiguration(new GradeRevisionConfiguration());

        // Assignments.
        builder.Entity<Assignment>(entity =>
        {
            entity.ToTable("Assignments");

            entity.HasKey(assignment => assignment.Id);

            entity.Property(assignment => assignment.Title)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(assignment => assignment.Instructions)
                .HasMaxLength(4000);

            entity.Property(assignment => assignment.MaxScore)
                .HasPrecision(6, 2);

            entity.HasIndex(assignment => new
            {
                assignment.WorkspaceId,
                assignment.DueAtUtc
            });

            entity.HasOne(assignment => assignment.Workspace)
                .WithMany()
                .HasForeignKey(assignment => assignment.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(assignment => assignment.Group)
                .WithMany()
                .HasForeignKey(assignment => assignment.GroupId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Files a teacher attaches to an assignment.
        builder.Entity<AssignmentMaterial>(entity =>
        {
            entity.ToTable("AssignmentMaterials");

            entity.HasKey(material => material.Id);

            entity.Property(material => material.Title)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(material => material.FileName)
                .HasMaxLength(260)
                .IsRequired();

            entity.Property(material => material.ContentType)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(material => material.StoredFileName)
                .HasMaxLength(100)
                .IsRequired();

            entity.HasOne(material => material.Workspace)
                .WithMany()
                .HasForeignKey(material => material.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(material => material.Assignment)
                .WithMany(assignment => assignment.Materials)
                .HasForeignKey(material => material.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(material => material.UploadedByUser)
                .WithMany()
                .HasForeignKey(material => material.UploadedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(material => material.AssignmentId);
        });

        // Homework submissions.
        builder.Entity<HomeworkSubmission>(entity =>
        {
            entity.ToTable("HomeworkSubmissions");

            entity.HasKey(submission => submission.Id);

            entity.Property(submission => submission.ResponseText)
                .HasMaxLength(8000);

            entity.Property(submission => submission.TeacherFeedback)
                .HasMaxLength(4000);

            entity.Property(submission => submission.Score)
                .HasPrecision(6, 2);

            // One submission row per student per assignment.
            entity.HasIndex(submission => new
            {
                submission.AssignmentId,
                submission.StudentId
            })
            .IsUnique();

            entity.HasOne(submission => submission.Workspace)
                .WithMany()
                .HasForeignKey(submission => submission.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(submission => submission.Assignment)
                .WithMany()
                .HasForeignKey(submission => submission.AssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(submission => submission.Student)
                .WithMany()
                .HasForeignKey(submission => submission.StudentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<HomeworkSubmissionFile>(entity =>
        {
            entity.ToTable("HomeworkSubmissionFiles");

            entity.HasKey(file => file.Id);

            entity.Property(file => file.FileName)
                .HasMaxLength(260)
                .IsRequired();

            entity.Property(file => file.ContentType)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(file => file.StoredFileName)
                .HasMaxLength(100)
                .IsRequired();

            entity.HasIndex(file => file.SubmissionId);

            // Files go with their submission.
            entity.HasOne(file => file.Submission)
                .WithMany(submission => submission.Files)
                .HasForeignKey(file => file.SubmissionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(file => file.Workspace)
                .WithMany()
                .HasForeignKey(file => file.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.ApplyConfiguration(new ConversationConfiguration());

        builder.ApplyConfiguration(new ComplaintConfiguration());

        builder.ApplyConfiguration(new AttendanceRecordConfiguration());

        builder.ApplyConfiguration(new AttendanceChangeConfiguration());

        builder.ApplyConfiguration(new MessagingLimitConfiguration());

        builder.ApplyConfiguration(new TeacherActivityConfiguration());
        builder.ApplyConfiguration(new TeacherAiProfileConfiguration());

        builder.ApplyConfiguration(new EbookConfiguration());
        builder.ApplyConfiguration(new EbookPageConfiguration());
        builder.ApplyConfiguration(new EbookFieldConfiguration());
        builder.ApplyConfiguration(new EbookAttemptConfiguration());
        builder.ApplyConfiguration(new EbookAnswerConfiguration());

        ConfigureOrganizations(builder);
    }

    private static void ConfigureOrganizations(ModelBuilder builder)
    {
        builder.Entity<Organization>(entity =>
        {
            entity.ToTable("Organizations");
            entity.Property(item => item.Name).HasMaxLength(150).IsRequired();
            entity.Property(item => item.Address).HasMaxLength(300).IsRequired();
            entity.Property(item => item.Phone).HasMaxLength(30).IsRequired();
            entity.Property(item => item.SecondPhone).HasMaxLength(30);
            entity.Property(item => item.ThirdPhone).HasMaxLength(30);
            entity.Property(item => item.OwnerUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.TimeZoneId).HasMaxLength(64).HasDefaultValue("Africa/Cairo");
            entity.HasIndex(item => item.OwnerUserId).IsUnique();
            entity.HasOne(item => item.OwnerUser).WithMany()
                .HasForeignKey(item => item.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OrganizationMember>(entity =>
        {
            entity.ToTable("OrganizationMembers");
            entity.Property(item => item.UserId).HasMaxLength(450).IsRequired();
            entity.HasIndex(item => item.UserId).IsUnique();
            entity.HasIndex(item => new { item.OrganizationId, item.Kind });
            entity.HasOne(item => item.Organization).WithMany(organization => organization.Members)
                .HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.User).WithMany()
                .HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Payslip>(entity =>
        {
            entity.ToTable("Payslips");
            entity.Property(item => item.TeacherUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.Percent).HasPrecision(5, 2);
            entity.Property(item => item.BaseNetEgp).HasPrecision(18, 2);
            entity.Property(item => item.AmountEgp).HasPrecision(18, 2);
            entity.Property(item => item.Note).HasMaxLength(500);
            entity.Property(item => item.CreatedByUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.PaidByUserId).HasMaxLength(450);
            entity.HasIndex(item => new { item.OrganizationId, item.SentAtUtc });
            entity.HasIndex(item => new { item.TeacherUserId, item.SentAtUtc });
            entity.HasOne(item => item.Organization).WithMany()
                .HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.TeacherUser).WithMany()
                .HasForeignKey(item => item.TeacherUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PayslipLine>(entity =>
        {
            entity.ToTable("PayslipLines");
            entity.Property(item => item.GroupName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.NetEgp).HasPrecision(18, 2);
            entity.HasOne(item => item.Payslip).WithMany(payslip => payslip.Lines)
                .HasForeignKey(item => item.PayslipId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OrganizationAnnouncement>(entity =>
        {
            entity.ToTable("OrganizationAnnouncements");
            entity.Property(item => item.TargetTeacherUserId).HasMaxLength(450);
            entity.Property(item => item.Title).HasMaxLength(150).IsRequired();
            entity.Property(item => item.Body).HasMaxLength(4000).IsRequired();
            entity.Property(item => item.CreatedByUserId).HasMaxLength(450).IsRequired();
            entity.HasIndex(item => new { item.OrganizationId, item.PublishedAtUtc });
            entity.HasOne(item => item.Organization).WithMany()
                .HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.TargetGroup).WithMany()
                .HasForeignKey(item => item.TargetGroupId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GroupPriceRequest>(entity =>
        {
            entity.ToTable("GroupPriceRequests");
            entity.Property(item => item.TeacherUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.OldFeeEgp).HasPrecision(18, 2);
            entity.Property(item => item.RequestedFeeEgp).HasPrecision(18, 2);
            entity.Property(item => item.Note).HasMaxLength(500);
            entity.Property(item => item.AnswerNote).HasMaxLength(500);
            entity.Property(item => item.RequestedByUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.RowVersion).IsRowVersion();
            // One open request per group.
            entity.HasIndex(item => item.GroupId).IsUnique().HasFilter("[Status] = 1");
            entity.HasIndex(item => new { item.OrganizationId, item.CreatedAtUtc });
            entity.HasIndex(item => new { item.TeacherUserId, item.Status });
            entity.HasOne(item => item.Organization).WithMany()
                .HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Group).WithMany()
                .HasForeignKey(item => item.GroupId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OrganizationAuditEntry>(entity =>
        {
            entity.ToTable("OrganizationAuditEntries");
            entity.Property(item => item.ActorUserId).HasMaxLength(450).IsRequired();
            entity.Property(item => item.Action).HasMaxLength(60).IsRequired();
            entity.Property(item => item.TargetType).HasMaxLength(30).IsRequired();
            entity.Property(item => item.TargetId).HasMaxLength(450);
            entity.Property(item => item.TargetName).HasMaxLength(200);
            entity.Property(item => item.Details).HasMaxLength(500);
            entity.HasIndex(item => new { item.OrganizationId, item.Id });
            entity.HasOne<Organization>().WithMany()
                .HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}