using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> builder)
    {
        builder.Property(item => item.Title)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(item => item.Body)
            .HasMaxLength(4000)
            .IsRequired();

        builder.HasOne(item => item.Workspace)
            .WithMany()
            .HasForeignKey(item => item.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(item => item.Group)
            .WithMany()
            .HasForeignKey(item => item.GroupId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(item => new
        {
            item.WorkspaceId,
            item.GroupId,
            item.CreatedAtUtc
        });
    }
}