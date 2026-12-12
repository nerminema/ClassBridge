using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public sealed class QuizConfiguration : IEntityTypeConfiguration<Quiz>
{
    public void Configure(EntityTypeBuilder<Quiz> entity)
    {
        entity.ToTable("Quizzes");

        entity.HasKey(quiz => quiz.Id);

        entity.Property(quiz => quiz.Title)
            .HasMaxLength(200)
            .IsRequired();

        entity.Property(quiz => quiz.Description)
            .HasMaxLength(4000);

        entity.Property(quiz => quiz.PassingPercent)
            .HasPrecision(5, 2);

        entity.HasIndex(quiz => new
        {
            quiz.WorkspaceId,
            quiz.AvailableFromUtc
        });

        entity.HasOne(quiz => quiz.Workspace)
            .WithMany()
            .HasForeignKey(quiz => quiz.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(quiz => quiz.Group)
            .WithMany()
            .HasForeignKey(quiz => quiz.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}