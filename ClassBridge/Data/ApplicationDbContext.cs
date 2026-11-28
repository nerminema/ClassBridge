using ClassBridge.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<WorkspaceMember> WorkspaceMembers =>
        Set<WorkspaceMember>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity user.
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(user => user.FullName)
                .HasMaxLength(150);
        });

        // Workspaces.
        builder.Entity<Workspace>(entity =>
        {
            entity.ToTable("Workspaces");

            entity.HasKey(workspace => workspace.Id);

            entity.Property(workspace => workspace.Name)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(workspace => workspace.OwnerUserId)
                .IsRequired();

            entity.HasOne(workspace => workspace.OwnerUser)
                .WithMany()
                .HasForeignKey(workspace => workspace.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Workspace memberships.
        builder.Entity<WorkspaceMember>(entity =>
        {
            entity.ToTable("WorkspaceMembers");

            entity.HasKey(member => new
            {
                member.WorkspaceId,
                member.UserId
            });

            entity.HasOne(member => member.Workspace)
                .WithMany(workspace => workspace.Members)
                .HasForeignKey(member => member.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(member => member.User)
                .WithMany()
                .HasForeignKey(member => member.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Student profiles.
        builder.Entity<Student>(entity =>
        {
            entity.ToTable("Students");

            entity.HasKey(student => student.Id);

            entity.Property(student => student.StudentCode)
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(student => student.FullName)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(student => student.Email)
                .HasMaxLength(256);

            entity.Property(student => student.PhoneNumber)
                .HasMaxLength(30);

            // Student codes must be unique within a workspace.
            entity.HasIndex(student => new
            {
                student.WorkspaceId,
                student.StudentCode
            })
            .IsUnique();

            // One student profile per linked account in each workspace.
            // Profiles without accounts are allowed.
            entity.HasIndex(student => new
            {
                student.WorkspaceId,
                student.UserId
            })
            .IsUnique()
            .HasFilter("[UserId] IS NOT NULL");

            entity.HasOne(student => student.Workspace)
                .WithMany(workspace => workspace.Students)
                .HasForeignKey(student => student.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            // A linked account must belong to the same workspace.
            entity.HasOne(student => student.AccountMembership)
                .WithMany()
                .HasForeignKey(student => new
                {
                    student.WorkspaceId,
                    student.UserId
                })
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Class sessions.
        builder.Entity<ClassSession>(entity =>
        {
            entity.ToTable("ClassSessions");

            entity.HasKey(session => session.Id);

            entity.Property(session => session.Title)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(session => session.Location)
                .HasMaxLength(200);

            entity.Property(session => session.Notes)
                .HasMaxLength(1000);

            entity.Property(session => session.CancellationReason)
                .HasMaxLength(500);

            entity.HasOne(session => session.Workspace)
                .WithMany()
                .HasForeignKey(session => session.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            // Calendar queries filter by workspace, group and date.
            entity.HasIndex(session => new
            {
                session.WorkspaceId,
                session.GroupId,
                session.StartsAtUtc
            });
        });
    }
}