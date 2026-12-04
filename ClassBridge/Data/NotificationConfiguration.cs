using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.Property(item => item.RecipientUserId)
            .HasMaxLength(450)
            .IsRequired();

        builder.Property(item => item.Title)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(item => item.Message)
            .HasMaxLength(1000)
            .IsRequired();

        builder.Property(item => item.LinkUrl)
            .HasMaxLength(300);

        builder.HasOne(item => item.Workspace)
            .WithMany()
            .HasForeignKey(item => item.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(item => item.RecipientUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // The center always filters by user and read state, newest first.
        builder.HasIndex(item => new
        {
            item.RecipientUserId,
            item.IsRead,
            item.CreatedAtUtc
        });
    }
}