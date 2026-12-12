using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Models;

public class MessagingLimitConfiguration : IEntityTypeConfiguration<MessagingLimit>
{
    public void Configure(EntityTypeBuilder<MessagingLimit> builder)
    {
        builder.HasKey(l => l.Id);

        builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(l => l.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => new { l.WorkspaceId, l.UserId }).IsUnique();
    }
}