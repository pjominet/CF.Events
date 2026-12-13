using System.ComponentModel.DataAnnotations;

namespace CF.Events.Web.Models;

public class EventAdditionalCost
{
    public int Id { get; set; }
    public int EventId { get; set; }

    [Required, StringLength(100)]
    public required string Label { get; set; }

    public decimal Amount { get; set; }
    public int SortOrder { get; set; }

    public Event Event { get; set; } = null!;
}