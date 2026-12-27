using System.Text.Json.Serialization;

namespace CF.Events.Web.Models;

public record EventInviteeStatistics(
    InviteeStatusCounts Groups,
    InviteeStatusCounts People,
    InviteeStatusPercentages Percentages,
    InviteeEmailStatusCounts EmailStatuses,
    IReadOnlyList<InviteeDayAttendance> AttendanceByDay,
    int AttendeesWithoutValidDay,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InviteeCostBreakdown? CostBreakdown);

public record InviteeStatusCounts(int Pending, int Attending, int Declined);

public record InviteeStatusPercentages(double Pending, double Attending, double Declined);

public record InviteeEmailStatusCounts(int SaveDateSent, int InvitesSent, int NoEmailsSent);

public record InviteeDayAttendance(int Day, int Attendees, double PercentageOfAttendingPeople);

public record InviteeCostBreakdown(
    decimal PricePerHead,
    int AttendingPeople,
    decimal AttendeeHeadCost,
    IReadOnlyList<InviteeAdditionalCost> AdditionalCosts)
{
    public decimal Total => AttendeeHeadCost + AdditionalCosts.Sum(cost => cost.Amount);
}

public record InviteeAdditionalCost(string Label, decimal Amount);