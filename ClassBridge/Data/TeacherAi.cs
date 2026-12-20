using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Models;

// One thing a teacher did: opened a portal section, asked the assistant
// something, or confirmed an action it prepared. The assistant ranks these
// by day of week and time of day to offer one-click shortcuts.
public class TeacherActivity
{
    public long Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    // "page", "ask", "action" or "shortcut".
    public string Kind { get; set; } = string.Empty;

    // What repeats: the same key means the same shortcut.
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    // Teacher's group or recipient name, shown under the label.
    public string? Detail { get; set; }

    public string Icon { get; set; } = "dashboard";

    public string Prompt { get; set; } = string.Empty;

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}

// What the assistant has learned about one teacher.
public class TeacherAiProfile
{
    public string UserId { get; set; } = string.Empty;

    // How the teacher writes, summarised from their own messages and announcements.
    public string? StyleSummary { get; set; }

    public DateTime? StyleUpdatedAtUtc { get; set; }

    // Preferences the teacher asked the assistant to remember, one per line.
    public string? Memory { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class TeacherActivityConfiguration : IEntityTypeConfiguration<TeacherActivity>
{
    public void Configure(EntityTypeBuilder<TeacherActivity> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.UserId).HasMaxLength(450);
        builder.Property(a => a.Kind).HasMaxLength(10);
        builder.Property(a => a.Key).HasMaxLength(200);
        builder.Property(a => a.Label).HasMaxLength(120);
        builder.Property(a => a.Detail).HasMaxLength(120);
        builder.Property(a => a.Icon).HasMaxLength(30);
        builder.Property(a => a.Prompt).HasMaxLength(1000);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => new { a.UserId, a.OccurredAtUtc });
    }
}

public class TeacherAiProfileConfiguration : IEntityTypeConfiguration<TeacherAiProfile>
{
    public void Configure(EntityTypeBuilder<TeacherAiProfile> builder)
    {
        builder.HasKey(p => p.UserId);
        builder.Property(p => p.UserId).HasMaxLength(450);
        builder.Property(p => p.StyleSummary).HasMaxLength(2000);
        builder.Property(p => p.Memory).HasMaxLength(4000);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
