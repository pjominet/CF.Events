using System.Text.Json.Serialization;

namespace CF.Events.Web.Models;

public record EventInviteeStatistics(
    InviteeStatusCounts Groups,
    InviteeStatusCounts People,
    InviteeStatusPercentages Percentages,
    InviteeEmailStatusCounts EmailStatuses,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InviteeCostBreakdown? CostBreakdown)
{
    public static EventInviteeStatistics Create(
        int eventId,
        IEnumerable<EventUser> invitees,
        decimal pricePerHead,
        IEnumerable<EventAdditionalCost> additionalCosts,
        bool includeCostBreakdown)
    {
        var pendingGroups = 0;
        var attendingGroups = 0;
        var declinedGroups = 0;
        var pendingPeople = 0;
        var attendingPeople = 0;
        var declinedPeople = 0;
        var saveDateSent = 0;
        var invitesSent = 0;
        var noEmailsSent = 0;

        foreach (var invitee in invitees.Where(invitee => invitee.EventId == eventId))
        {
            if (invitee.InviteEmailSent.HasValue)
                invitesSent++;
            else if (invitee.SaveTheDateEmailSent.HasValue)
                saveDateSent++;
            else
                noEmailsSent++;

            var capacity = Math.Max(0, invitee.User.GuestGroup?.MaxPeople ?? 1);
            var rsvp = invitee.Rsvp;
            var hasSubmitted = rsvp is not null && rsvp.SubmittedAt > DateTime.MinValue.AddDays(1);

            if (!hasSubmitted)
            {
                pendingGroups++;
                pendingPeople += capacity;
                continue;
            }

            if (!rsvp!.Attending)
            {
                declinedGroups++;
                declinedPeople += capacity;
                continue;
            }

            attendingGroups++;
            var attendanceRecords = rsvp.ParticipantsAttendance;
            var attendingCount = attendanceRecords.Count > 0
                ? attendanceRecords.Count(attendance => attendance.AttendingDays.Count > 0)
                : Math.Min(1, capacity);
            attendingCount = Math.Min(attendingCount, capacity);
            attendingPeople += attendingCount;
            declinedPeople += capacity - attendingCount;
        }

        var totalPeople = pendingPeople + attendingPeople + declinedPeople;
        var percentages = totalPeople == 0
            ? new InviteeStatusPercentages(0, 0, 0)
            : new InviteeStatusPercentages(
                Math.Round(pendingPeople * 100d / totalPeople, 1),
                Math.Round(attendingPeople * 100d / totalPeople, 1),
                Math.Round(declinedPeople * 100d / totalPeople, 1));

        return new EventInviteeStatistics(
            new InviteeStatusCounts(pendingGroups, attendingGroups, declinedGroups),
            new InviteeStatusCounts(pendingPeople, attendingPeople, declinedPeople),
            percentages,
            new InviteeEmailStatusCounts(saveDateSent, invitesSent, noEmailsSent),
            includeCostBreakdown
                ? new InviteeCostBreakdown(
                    pricePerHead,
                    attendingPeople,
                    attendingPeople * pricePerHead,
                    [.. additionalCosts
                        .OrderBy(cost => cost.SortOrder)
                        .ThenBy(cost => cost.Id)
                        .Select(cost => new InviteeAdditionalCost(cost.Label, cost.Amount))])
                : null);
    }
}

public record InviteeStatusCounts(int Pending, int Attending, int Declined);

public record InviteeStatusPercentages(double Pending, double Attending, double Declined);

public record InviteeEmailStatusCounts(int SaveDateSent, int InvitesSent, int NoEmailsSent);

public record InviteeCostBreakdown(
    decimal PricePerHead,
    int AttendingPeople,
    decimal AttendeeHeadCost,
    IReadOnlyList<InviteeAdditionalCost> AdditionalCosts)
{
    public decimal Total => AttendeeHeadCost + AdditionalCosts.Sum(cost => cost.Amount);
}

public record InviteeAdditionalCost(string Label, decimal Amount);