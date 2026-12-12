using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClassBridge.Models
{
    public class GradeRevision
    {
        public int Id { get; set; }
        public int WorkspaceId { get; set; }
        public int? QuizAttemptId { get; set; }
        public int? HomeworkSubmissionId { get; set; }
        public decimal OldScore { get; set; }
        public decimal NewScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string ChangedByUserId { get; set; } = string.Empty;
        public DateTime ChangedAtUtc { get; set; }
    }
}

namespace ClassBridge.Data
{
    public sealed class GradeRevisionConfiguration : IEntityTypeConfiguration<GradeRevision>
    {
        public void Configure(EntityTypeBuilder<GradeRevision> entity)
        {
            entity.ToTable("GradeRevisions");
            entity.Property(r => r.OldScore).HasPrecision(8, 2);
            entity.Property(r => r.NewScore).HasPrecision(8, 2);
            entity.Property(r => r.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(r => r.ChangedByUserId).HasMaxLength(450).IsRequired();

            entity.HasOne<Workspace>().WithMany()
                .HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<QuizAttempt>().WithMany()
                .HasForeignKey(r => r.QuizAttemptId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<HomeworkSubmission>().WithMany()
                .HasForeignKey(r => r.HomeworkSubmissionId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}