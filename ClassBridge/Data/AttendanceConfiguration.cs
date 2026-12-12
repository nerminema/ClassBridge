using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Models;

public class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.HasOne<ClassSession>()
            .WithMany()
            .HasForeignKey(r => r.SessionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Student>()
            .WithMany()
            .HasForeignKey(r => r.StudentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(r => r.MarkedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // A student has one record per session.
        builder.HasIndex(r => new { r.SessionId, r.StudentId })
            .IsUnique();

        builder.HasIndex(r => new { r.WorkspaceId, r.StudentId });

        builder.HasMany(r => r.Changes)
            .WithOne(c => c.Record)
            .HasForeignKey(c => c.RecordId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AttendanceChangeConfiguration : IEntityTypeConfiguration<AttendanceChange>
{
    public void Configure(EntityTypeBuilder<AttendanceChange> builder)
    {
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(c => c.ChangedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}