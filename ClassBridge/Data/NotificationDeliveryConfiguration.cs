using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Data;

public class NotificationDeliveryConfiguration
    : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> builder)
    {
        builder.Property(item => item.RecipientUserId)
            .HasMaxLength(450)
            .IsRequired();

        builder.Property(item => item.RecipientEmail)
            .HasMaxLength(256);

        builder.Property(item => item.Title)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(item => item.Message)
            .HasMaxLength(1000)
            .IsRequired();

        builder.Property(item => item.LastError)
            .HasMaxLength(500);

        builder.HasOne(item => item.Workspace)
            .WithMany()
            .HasForeignKey(item => item.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Notification>()
            .WithMany()
            .HasForeignKey(item => item.NotificationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(item => item.RecipientUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // The history is filtered by workspace and status, newest first.
        builder.HasIndex(item => new
        {
            item.WorkspaceId,
            item.Status,
            item.CreatedAtUtc
        });
    }
}