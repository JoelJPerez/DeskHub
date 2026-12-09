using DeskHub.Domain.Notifications;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using DeskHub.Domain.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DeskHub.Infrastructure.Persistence.Tenants.Configurations;

internal sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> b)
    {
        b.ToTable("Tickets");
        b.HasKey(t => t.Id);
        b.Ignore(t => t.DomainEvents);

        // Número legible: la secuencia vive en el schema del tenant, así que cada tenant numera desde #1.
        b.Property(t => t.Number)
            .HasDefaultValueSql($"NEXT VALUE FOR [{TenantDbContext.TicketNumberSequence}]")
            .ValueGeneratedOnAdd();
        b.HasIndex(t => t.Number).IsUnique();

        b.Property(t => t.Subject).HasMaxLength(Ticket.SubjectMaxLength).IsRequired();
        b.Property(t => t.Description).HasMaxLength(Ticket.DescriptionMaxLength).IsRequired();
        b.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(t => t.Tags);
        b.Property(t => t.RowVersion).IsRowVersion();

        b.ComplexProperty(t => t.Sla, sla =>
        {
            // Las pausas pueden durar más de un día: se guardan en ticks, no como time.
            sla.Property(s => s.PausedDuration).HasConversion<long>();
        });

        b.HasIndex(t => new { t.Status, t.Priority });
        b.HasIndex(t => t.AssigneeId);
        b.HasIndex(t => t.RequesterId);
        b.HasIndex(t => t.CreatedAt);

        b.HasOne<User>().WithMany().HasForeignKey(t => t.RequesterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Team>().WithMany().HasForeignKey(t => t.TeamId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(t => t.Comments).WithOne().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(t => t.Comments).HasField("_comments");
        b.HasMany(t => t.Attachments).WithOne().HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(t => t.Attachments).HasField("_attachments");
    }
}

internal sealed class TicketCommentConfiguration : IEntityTypeConfiguration<TicketComment>
{
    public void Configure(EntityTypeBuilder<TicketComment> b)
    {
        b.ToTable("TicketComments");
        b.HasKey(c => c.Id);
        b.Property(c => c.Body).HasMaxLength(TicketComment.BodyMaxLength).IsRequired();
        b.HasIndex(c => new { c.TicketId, c.CreatedAt });
        b.HasOne<User>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> b)
    {
        b.ToTable("Attachments");
        b.HasKey(a => a.Id);
        b.Property(a => a.FileName).HasMaxLength(Attachment.FileNameMaxLength).IsRequired();
        b.Property(a => a.ContentType).HasMaxLength(Attachment.ContentTypeMaxLength).IsRequired();
        b.Property(a => a.StorageKey).HasMaxLength(Attachment.StorageKeyMaxLength).IsRequired();
        b.HasIndex(a => a.TicketId);

        // NoAction: el ticket ya borra en cascada sus adjuntos; dos caminos de cascada no están permitidos.
        b.HasOne<TicketComment>().WithMany().HasForeignKey(a => a.CommentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<User>().WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TicketActivityConfiguration : IEntityTypeConfiguration<TicketActivity>
{
    public void Configure(EntityTypeBuilder<TicketActivity> b)
    {
        b.ToTable("TicketActivities");
        b.HasKey(a => a.Id);
        b.Property(a => a.Type).HasConversion<string>().HasMaxLength(30);
        b.HasIndex(a => new { a.TicketId, a.OccurredAt });
        b.HasOne<Ticket>().WithMany().HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<User>().WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SavedViewConfiguration : IEntityTypeConfiguration<SavedView>
{
    public void Configure(EntityTypeBuilder<SavedView> b)
    {
        b.ToTable("SavedViews");
        b.HasKey(v => v.Id);
        b.Property(v => v.Name).HasMaxLength(SavedView.NameMaxLength).IsRequired();
        b.Property(v => v.Filters).IsRequired();
        b.Property(v => v.Sort).HasMaxLength(100);
        b.HasIndex(v => v.OwnerId);
        b.HasOne<User>().WithMany().HasForeignKey(v => v.OwnerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("Notifications");
        b.HasKey(n => n.Id);
        b.Property(n => n.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(n => n.Title).HasMaxLength(Notification.TitleMaxLength).IsRequired();
        b.Property(n => n.Body).HasMaxLength(Notification.BodyMaxLength).IsRequired();
        b.HasIndex(n => new { n.RecipientId, n.ReadAt });
        b.HasOne<User>().WithMany().HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Ticket>().WithMany().HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Cascade);
    }
}
