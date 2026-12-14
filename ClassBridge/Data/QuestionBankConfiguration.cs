using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public sealed class QuestionBankItemConfiguration
    : IEntityTypeConfiguration<QuestionBankItem>
{
    public void Configure(EntityTypeBuilder<QuestionBankItem> entity)
    {
        entity.ToTable("QuestionBankItems");

        entity.HasKey(item => item.Id);

        entity.Property(item => item.Text)
            .HasMaxLength(4000)
            .IsRequired();

        entity.Property(item => item.DefaultPoints)
            .HasPrecision(6, 2);

        entity.Property(item => item.ModelAnswer)
            .HasMaxLength(4000);

        entity.HasIndex(item => new
        {
            item.WorkspaceId,
            item.LessonId,
            item.Type
        });

        entity.HasIndex(item => new { item.LessonId, item.Number })
            .IsUnique();

        entity.HasOne(item => item.Workspace)
            .WithMany()
            .HasForeignKey(item => item.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(item => item.Lesson)
            .WithMany()
            .HasForeignKey(item => item.LessonId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class QuestionBankOptionConfiguration
    : IEntityTypeConfiguration<QuestionBankOption>
{
    public void Configure(EntityTypeBuilder<QuestionBankOption> entity)
    {
        entity.ToTable("QuestionBankOptions");

        entity.HasKey(option => option.Id);

        entity.Property(option => option.Text)
            .HasMaxLength(1000)
            .IsRequired();

        entity.Property(option => option.MatchText)
            .HasMaxLength(1000);

        entity.HasIndex(option => new
        {
            option.ItemId,
            option.SortOrder
        });

        entity.HasOne(option => option.Item)
            .WithMany(item => item.Options)
            .HasForeignKey(option => option.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}