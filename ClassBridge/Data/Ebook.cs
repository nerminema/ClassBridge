using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Models;

public enum EbookStatus
{
    // Waiting for EbookProcessingService to render and scan the pages.
    Processing = 0,
    Ready = 1,
    Failed = 2
}

public enum EbookFieldKind
{
    // A short space inside a sentence (dots, underscores, brackets).
    Blank = 0,
    // A larger box for a written answer. Marked by the teacher.
    Written = 1,
    // One option of a multiple choice question (Fields with the same
    // GroupKey on a page form one question).
    Choice = 2
}

public enum EbookAttemptStatus
{
    InProgress = 0,
    // Submitted, with written answers the teacher still has to mark.
    AwaitingMarking = 1,
    Graded = 2
}

// An interactive version of one PDF lesson material. Pages are rendered to
// images so students never receive the PDF itself.
public class Ebook
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int MaterialId { get; set; }

    public LessonMaterial Material { get; set; } = null!;

    public int PageCount { get; set; }

    public EbookStatus Status { get; set; } = EbookStatus.Processing;

    public string? ErrorMessage { get; set; }

    public bool IsPublished { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<EbookPage> Pages { get; set; } = new List<EbookPage>();
}

public class EbookPage
{
    public int Id { get; set; }

    public int EbookId { get; set; }

    public Ebook Ebook { get; set; } = null!;

    // 1-based.
    public int PageNumber { get; set; }

    // The file name in the "ebooks" area of DbFileStore.
    public string ImageName { get; set; } = string.Empty;

    public int WidthPx { get; set; }

    public int HeightPx { get; set; }

    // False for a scan: the teacher places answer spaces by hand.
    public bool HasText { get; set; }

    public ICollection<EbookField> Fields { get; set; } = new List<EbookField>();
}

public class EbookField
{
    public int Id { get; set; }

    public int EbookPageId { get; set; }

    public EbookPage Page { get; set; } = null!;

    public EbookFieldKind Kind { get; set; }

    // Position and size as fractions (0 to 1) of the page image, measured
    // from the top left, so they hold at any display size.
    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    // Choices: the option letter. Others: an optional caption for the teacher.
    public string? Label { get; set; }

    // Choices only: fields that share a key are the options of one question.
    public string? GroupKey { get; set; }

    // Blank/Written: the correct answer ("a|b" accepts either; empty means
    // not graded). Choice: "1" on the correct option.
    public string? AnswerKey { get; set; }

    public decimal Points { get; set; } = 1;

    public int Order { get; set; }

    // Written only: the student may also upload a photo or PDF of their
    // working (long physics, maths and chemistry problems). Chosen by the AI
    // when the ebook is converted; the teacher can change it.
    public bool AllowUpload { get; set; }

    // The question printed next to this space, read from the PDF when it is
    // converted (the teacher can correct it). Shown when marking.
    public string? QuestionText { get; set; }
}

public class EbookAttempt
{
    public int Id { get; set; }

    public int EbookId { get; set; }

    public Ebook Ebook { get; set; } = null!;

    public int WorkspaceId { get; set; }

    public int StudentId { get; set; }

    public Student Student { get; set; } = null!;

    public int AttemptNumber { get; set; } = 1;

    // Set when the student did this as homework (a set of pages the teacher
    // chose); null for free practice.
    public int? AssignmentId { get; set; }

    public EbookAttemptStatus Status { get; set; }

    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? SubmittedAtUtc { get; set; }

    public DateTime? GradedAtUtc { get; set; }

    // Zero maximum means the ebook has no answer key: practice only.
    public decimal Score { get; set; }

    public decimal MaxScore { get; set; }

    public ICollection<EbookAnswer> Answers { get; set; } = new List<EbookAnswer>();
}

public class EbookAnswer
{
    public int Id { get; set; }

    public int EbookAttemptId { get; set; }

    public EbookAttempt Attempt { get; set; } = null!;

    public int EbookFieldId { get; set; }

    public EbookField Field { get; set; } = null!;

    // Text typed in, or "1" for a selected choice.
    public string? Text { get; set; }

    // Null until marked.
    public decimal? PointsAwarded { get; set; }

    public string? TeacherFeedback { get; set; }

    // A photo or PDF of the student's working, kept in the file store.
    public string? AttachmentKey { get; set; }

    public string? AttachmentName { get; set; }

    public string? AttachmentContentType { get; set; }
}

public class EbookConfiguration : IEntityTypeConfiguration<Ebook>
{
    public void Configure(EntityTypeBuilder<Ebook> builder)
    {
        builder.ToTable("Ebooks");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.ErrorMessage).HasMaxLength(500);

        builder.HasIndex(e => e.MaterialId).IsUnique();
        builder.HasIndex(e => e.WorkspaceId);

        builder.HasOne(e => e.Workspace)
            .WithMany()
            .HasForeignKey(e => e.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Material)
            .WithMany()
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class EbookPageConfiguration : IEntityTypeConfiguration<EbookPage>
{
    public void Configure(EntityTypeBuilder<EbookPage> builder)
    {
        builder.ToTable("EbookPages");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.ImageName).HasMaxLength(200);

        builder.HasIndex(p => new { p.EbookId, p.PageNumber }).IsUnique();

        builder.HasOne(p => p.Ebook)
            .WithMany(e => e.Pages)
            .HasForeignKey(p => p.EbookId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EbookFieldConfiguration : IEntityTypeConfiguration<EbookField>
{
    public void Configure(EntityTypeBuilder<EbookField> builder)
    {
        builder.ToTable("EbookFields");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Label).HasMaxLength(100);
        builder.Property(f => f.GroupKey).HasMaxLength(50);
        builder.Property(f => f.AnswerKey).HasMaxLength(500);
        builder.Property(f => f.QuestionText).HasMaxLength(500);
        builder.Property(f => f.Points).HasPrecision(6, 2);

        builder.HasIndex(f => f.EbookPageId);

        builder.HasOne(f => f.Page)
            .WithMany(p => p.Fields)
            .HasForeignKey(f => f.EbookPageId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EbookAttemptConfiguration : IEntityTypeConfiguration<EbookAttempt>
{
    public void Configure(EntityTypeBuilder<EbookAttempt> builder)
    {
        builder.ToTable("EbookAttempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Score).HasPrecision(8, 2);
        builder.Property(a => a.MaxScore).HasPrecision(8, 2);

        builder.HasIndex(a => new { a.EbookId, a.StudentId, a.AttemptNumber })
            .IsUnique();
        builder.HasIndex(a => a.WorkspaceId);
        builder.HasIndex(a => a.AssignmentId);

        builder.HasOne(a => a.Ebook)
            .WithMany()
            .HasForeignKey(a => a.EbookId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(a => a.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.Student)
            .WithMany()
            .HasForeignKey(a => a.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class EbookAnswerConfiguration : IEntityTypeConfiguration<EbookAnswer>
{
    public void Configure(EntityTypeBuilder<EbookAnswer> builder)
    {
        builder.ToTable("EbookAnswers");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Text).HasMaxLength(4000);
        builder.Property(a => a.TeacherFeedback).HasMaxLength(1000);
        builder.Property(a => a.PointsAwarded).HasPrecision(6, 2);
        builder.Property(a => a.AttachmentKey).HasMaxLength(300);
        builder.Property(a => a.AttachmentName).HasMaxLength(200);
        builder.Property(a => a.AttachmentContentType).HasMaxLength(100);

        builder.HasIndex(a => new { a.EbookAttemptId, a.EbookFieldId })
            .IsUnique();

        builder.HasOne(a => a.Attempt)
            .WithMany(x => x.Answers)
            .HasForeignKey(a => a.EbookAttemptId)
            .OnDelete(DeleteBehavior.Cascade);

        // The ebook delete reaches answers through attempts; deleting a
        // single field removes its answers in code.
        builder.HasOne(a => a.Field)
            .WithMany()
            .HasForeignKey(a => a.EbookFieldId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
