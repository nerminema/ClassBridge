using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public sealed class QuizAttemptConfiguration
    : IEntityTypeConfiguration<QuizAttempt>
{
    public void Configure(EntityTypeBuilder<QuizAttempt> entity)
    {
        entity.ToTable("QuizAttempts");

        entity.HasKey(attempt => attempt.Id);

        entity.Property(attempt => attempt.MaxScore)
            .HasPrecision(8, 2);

        entity.Property(attempt => attempt.Score)
            .HasPrecision(8, 2);

        entity.Property(attempt => attempt.PassingPercent)
            .HasPrecision(5, 2);

        // One row per attempt number of each student in each quiz.
        entity.HasIndex(attempt => new
        {
            attempt.QuizId,
            attempt.StudentId,
            attempt.AttemptNumber
        })
        .IsUnique();

        entity.HasIndex(attempt => attempt.WorkspaceId);

        entity.HasOne(attempt => attempt.Workspace)
            .WithMany()
            .HasForeignKey(attempt => attempt.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(attempt => attempt.Quiz)
            .WithMany()
            .HasForeignKey(attempt => attempt.QuizId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(attempt => attempt.Student)
            .WithMany()
            .HasForeignKey(attempt => attempt.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class QuizAttemptAnswerConfiguration
    : IEntityTypeConfiguration<QuizAttemptAnswer>
{
    public void Configure(EntityTypeBuilder<QuizAttemptAnswer> entity)
    {
        entity.ToTable("QuizAttemptAnswers");

        entity.HasKey(answer => answer.Id);

        entity.Property(answer => answer.AnswerJson)
            .HasMaxLength(8000)
            .IsRequired();

        entity.Property(answer => answer.PointsAwarded)
            .HasPrecision(6, 2);

        entity.Property(answer => answer.TeacherFeedback)
            .HasMaxLength(4000);

        // One answer per question in each attempt.
        entity.HasIndex(answer => new
        {
            answer.AttemptId,
            answer.QuestionId
        })
        .IsUnique();

        entity.HasIndex(answer => answer.QuestionId);

        entity.HasOne(answer => answer.Attempt)
            .WithMany(attempt => attempt.Answers)
            .HasForeignKey(answer => answer.AttemptId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(answer => answer.Question)
            .WithMany()
            .HasForeignKey(answer => answer.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}