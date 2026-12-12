using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public sealed class QuizQuestionConfiguration
    : IEntityTypeConfiguration<QuizQuestion>
{
    public void Configure(EntityTypeBuilder<QuizQuestion> entity)
    {
        entity.ToTable("QuizQuestions");

        entity.HasKey(question => question.Id);

        entity.Property(question => question.Text)
            .HasMaxLength(4000)
            .IsRequired();

        entity.Property(question => question.Points)
            .HasPrecision(6, 2);

        entity.Property(question => question.ModelAnswer)
            .HasMaxLength(4000);

        entity.HasIndex(question => new
        {
            question.QuizId,
            question.SortOrder
        });

        entity.HasOne(question => question.Workspace)
            .WithMany()
            .HasForeignKey(question => question.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(question => question.Quiz)
            .WithMany()
            .HasForeignKey(question => question.QuizId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class QuizQuestionOptionConfiguration
    : IEntityTypeConfiguration<QuizQuestionOption>
{
    public void Configure(EntityTypeBuilder<QuizQuestionOption> entity)
    {
        entity.ToTable("QuizQuestionOptions");

        entity.HasKey(option => option.Id);

        entity.Property(option => option.Text)
            .HasMaxLength(1000)
            .IsRequired();

        entity.Property(option => option.MatchText)
            .HasMaxLength(1000);

        entity.HasIndex(option => new
        {
            option.QuestionId,
            option.SortOrder
        });

        entity.HasOne(option => option.Question)
            .WithMany(question => question.Options)
            .HasForeignKey(option => option.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}