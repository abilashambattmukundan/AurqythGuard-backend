using AurqythGuard.Domain.Support;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class SupportWorkflowTests
{
    [Fact]
    public void Ticket_validates_required_fields_and_priority()
    {
        Assert.Throws<ArgumentException>(() => new SupportTicket(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "", "Description", "IT", "Normal"));
        Assert.Throws<ArgumentException>(() => new SupportTicket(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "Help", "Description", "IT", "Critical"));
    }

    [Fact]
    public void Ticket_enforces_valid_state_transitions()
    {
        var ticket = CreateTicket();
        ticket.Transition("start");
        Assert.Equal("InProgress", ticket.Status);
        ticket.Transition("resolve");
        Assert.Equal("Resolved", ticket.Status);
        Assert.NotNull(ticket.ResolvedAt);
        ticket.Transition("close");
        Assert.Equal("Closed", ticket.Status);
        Assert.NotNull(ticket.ClosedAt);
        ticket.Transition("reopen");
        Assert.Equal("Reopened", ticket.Status);
        Assert.Null(ticket.ResolvedAt);
    }

    [Fact]
    public void Ticket_rejects_invalid_state_transition()
    {
        Assert.Throws<InvalidOperationException>(() => CreateTicket().Transition("close"));
    }

    [Fact]
    public void Ticket_message_rejects_empty_body()
    {
        Assert.Throws<ArgumentException>(() => new SupportTicketMessage(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), " ", false));
    }

    [Fact]
    public void Investigation_requires_rationale_for_close_and_reopen()
    {
        var investigation = new SupportInvestigation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Root cause", "Investigate service failure.");
        investigation.Transition("start");
        Assert.Equal("InProgress", investigation.Status);
        var manager = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => investigation.Close(manager, "Resolved", " "));
        investigation.Close(manager, "Resolved", "Evidence reviewed and action completed.");
        Assert.Equal("Closed", investigation.Status);
        Assert.Throws<InvalidOperationException>(() => investigation.Transition("close"));
        Assert.Throws<ArgumentException>(() => investigation.Reopen(manager, " "));
        investigation.Reopen(manager, "New evidence requires review.");
        Assert.Equal("Open", investigation.Status);
    }

    [Fact]
    public void Evidence_requires_a_storage_reference()
    {
        Assert.Throws<ArgumentException>(() => new SupportInvestigationEntry(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Evidence", "Log capture", null));
        var entry = new SupportInvestigationEntry(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Evidence", "Log capture", "storage://tenant-a/case-1/log.txt");
        Assert.Equal("Evidence", entry.EntryType);
    }

    private static SupportTicket CreateTicket() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "Cannot sign in", "Login fails", "Access", "High");
}
