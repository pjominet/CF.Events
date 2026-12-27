using System.Runtime.CompilerServices;
using CF.Events.Web.Data;
using CF.Events.Web.Models;
using Microsoft.EntityFrameworkCore;

[assembly: InternalsVisibleTo("CF.Events.Tests")]

namespace CF.Events.Web.Services;

public interface IEventInviteeStatisticsService
{
    Task<EventInviteeStatistics?> GetStatisticsAsync(int eventId);
}

public class EventInviteeStatisticsService(EventsDbContext db) : IEventInviteeStatisticsService
{
    public async Task<EventInviteeStatistics?> GetStatisticsAsync(int eventId)
    {
        var eventData = await GetEventQuery(eventId).FirstOrDefaultAsync();
        if (eventData is null)
            return null;

        var invitees = await GetInviteesQuery(eventId).ToListAsync();
        var attendance = await GetAttendanceQuery(eventId).ToListAsync();
        var attendanceByInvitee = attendance
            .GroupBy(record => record.UserId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ParticipantAttendanceStatisticsData>)group.ToList());
        var inviteesWithAttendance = invitees
            .Select(invitee => invitee with
            {
                ParticipantsAttendance = attendanceByInvitee.GetValueOrDefault(invitee.UserId, [])
            })
            .ToList();
        var additionalCosts = eventData.ShowPricingInStatistics
            ? await GetAdditionalCostsQuery(eventId).ToListAsync()
            : [];

        return CalculateStatistics(eventData, inviteesWithAttendance, additionalCosts);
    }

    public static EventInviteeStatistics CalculateStatistics(Event @event, IEnumerable<EventUser> invitees)
    {
        var eventData = new EventStatisticsData(
            @event.Id,
            @event.StartDate,
            @event.EndDate,
            @event.PricePerHead,
            @event.ShowPricingInStatistics);
        var inviteeData = invitees.Select(invitee => new InviteeStatisticsData(
            invitee.EventId,
            invitee.UserId,
            invitee.InviteEmailSent,
            invitee.SaveTheDateEmailSent,
            invitee.User.GuestGroup?.MaxPeople,
            invitee.Rsvp is null ? null : new RsvpStatisticsData(invitee.Rsvp.Attending, invitee.Rsvp.SubmittedAt))
        {
            ParticipantsAttendance = invitee.Rsvp?.ParticipantsAttendance
                .Select(attendance => new ParticipantAttendanceStatisticsData(attendance.UserId, attendance.AttendingDays))
                .ToList() ?? []
        });
        var additionalCosts = @event.ShowPricingInStatistics
            ? @event.AdditionalCosts
                .OrderBy(cost => cost.SortOrder)
                .ThenBy(cost => cost.Id)
                .Select(cost => new InviteeAdditionalCost(cost.Label, cost.Amount))
                .ToList()
            : [];

        return CalculateStatistics(eventData, inviteeData, additionalCosts);
    }

    #region Queries

    internal IQueryable<EventStatisticsData> GetEventQuery(int eventId) => db.Events
        .AsNoTracking()
        .Where(@event => @event.Id == eventId)
        .Select(@event => new EventStatisticsData(
            @event.Id,
            @event.StartDate,
            @event.EndDate,
            @event.PricePerHead,
            @event.ShowPricingInStatistics));

    internal IQueryable<InviteeStatisticsData> GetInviteesQuery(int eventId) => db.EventUsers
        .AsNoTracking()
        .Where(invitee => invitee.EventId == eventId)
        .Select(invitee => new InviteeStatisticsData(
            invitee.EventId,
            invitee.UserId,
            invitee.InviteEmailSent,
            invitee.SaveTheDateEmailSent,
            invitee.User.GuestGroup == null ? null : invitee.User.GuestGroup.MaxPeople,
            invitee.Rsvp == null
                ? null
                : new RsvpStatisticsData(invitee.Rsvp.Attending, invitee.Rsvp.SubmittedAt)));

    internal IQueryable<ParticipantAttendanceStatisticsData> GetAttendanceQuery(int eventId) => db.ParticipantsAttendance
        .AsNoTracking()
        .Where(attendance => attendance.EventId == eventId
                             && attendance.Rsvp.Attending
                             && attendance.Rsvp.SubmittedAt > DateTime.MinValue.AddDays(1))
        .OrderBy(attendance => attendance.UserId)
        .ThenBy(attendance => attendance.Id)
        .Select(attendance => new ParticipantAttendanceStatisticsData(attendance.UserId, attendance.AttendingDays));

    internal IQueryable<InviteeAdditionalCost> GetAdditionalCostsQuery(int eventId) => db.EventAdditionalCosts
        .AsNoTracking()
        .Where(cost => cost.EventId == eventId)
        .OrderBy(cost => cost.SortOrder)
        .ThenBy(cost => cost.Id)
        .Select(cost => new InviteeAdditionalCost(cost.Label, cost.Amount));

    #endregion

    #region Data Aggregation

    private static EventInviteeStatistics CalculateStatistics(
        EventStatisticsData @event,
        IEnumerable<InviteeStatisticsData> invitees,
        IReadOnlyList<InviteeAdditionalCost> additionalCosts)
    {
        var eventInvitees = invitees.Where(invitee => invitee.EventId == @event.Id).ToList();
        var counts = CalculateInviteeCounts(eventInvitees, @event.EventDuration);
        var percentages = CalculateStatusPercentages(counts);
        var attendanceByDay = CalculateAttendanceByDay(counts);

        return new EventInviteeStatistics(
            counts.Groups,
            counts.People,
            percentages,
            CalculateEmailStatuses(eventInvitees),
            attendanceByDay,
            counts.AttendeesWithoutValidDay,
            CreateCostBreakdown(@event, counts.AttendingPeople, additionalCosts));
    }

    private static InviteeCountAccumulator CalculateInviteeCounts(IEnumerable<InviteeStatisticsData> invitees, int eventDuration)
    {
        var counts = new InviteeCountAccumulator(eventDuration);
        foreach (var invitee in invitees)
            AddInviteeCounts(counts, invitee);

        return counts;
    }

    private static void AddInviteeCounts(InviteeCountAccumulator counts, InviteeStatisticsData invitee)
    {
        var capacity = invitee.Capacity;
        var rsvp = invitee.Rsvp;

        if (!HasSubmittedRsvp(rsvp))
        {
            counts.PendingGroups++;
            counts.PendingPeople += capacity;
            return;
        }

        if (!rsvp!.Attending)
        {
            counts.DeclinedGroups++;
            counts.DeclinedPeople += capacity;
            return;
        }

        counts.AttendingGroups++;
        var attendingPeople = GetAttendingPeopleCount(invitee, capacity);
        counts.AttendingPeople += attendingPeople;
        counts.DeclinedPeople += capacity - attendingPeople;
        AddAttendanceByDay(counts, invitee, attendingPeople);
    }

    private static bool HasSubmittedRsvp(RsvpStatisticsData? rsvp) => rsvp is not null && rsvp.SubmittedAt > DateTime.MinValue.AddDays(1);

    private static int GetAttendingPeopleCount(InviteeStatisticsData invitee, int capacity)
    {
        var attendanceRecords = invitee.ParticipantsAttendance;
        var attendingPeople = attendanceRecords.Count > 0
            ? attendanceRecords.Count(attendance => attendance.AttendingDays.Count > 0)
            : Math.Min(1, capacity);

        return Math.Min(attendingPeople, capacity);
    }

    private static void AddAttendanceByDay(InviteeCountAccumulator counts, InviteeStatisticsData invitee, int attendingPeople)
    {
        var attendanceRecords = invitee.ParticipantsAttendance;
        if (attendanceRecords.Count == 0)
        {
            counts.AttendeesWithoutValidDay += attendingPeople;
            return;
        }

        foreach (var attendance in attendanceRecords
                     .Where(attendance => attendance.AttendingDays.Count > 0)
                     .Take(attendingPeople))
        {
            var validDays = attendance.AttendingDays
                .Where(day => day >= 1 && day <= counts.DayAttendeeCounts.Length)
                .Distinct()
                .ToList();

            if (validDays.Count == 0)
            {
                counts.AttendeesWithoutValidDay++;
                continue;
            }

            foreach (var day in validDays)
                counts.DayAttendeeCounts[day - 1]++;
        }
    }

    private static InviteeStatusPercentages CalculateStatusPercentages(InviteeCountAccumulator counts)
    {
        var totalPeople = counts.PendingPeople + counts.AttendingPeople + counts.DeclinedPeople;
        if (totalPeople == 0)
            return new InviteeStatusPercentages(0, 0, 0);

        return new InviteeStatusPercentages(
            Math.Round(counts.PendingPeople * 100d / totalPeople, 1),
            Math.Round(counts.AttendingPeople * 100d / totalPeople, 1),
            Math.Round(counts.DeclinedPeople * 100d / totalPeople, 1));
    }

    private static IReadOnlyList<InviteeDayAttendance> CalculateAttendanceByDay(InviteeCountAccumulator counts) =>
    [
        .. counts.DayAttendeeCounts
            .Select((attendees, index) => new InviteeDayAttendance(
                index + 1,
                attendees,
                counts.AttendingPeople == 0 ? 0 : Math.Round(attendees * 100d / counts.AttendingPeople, 1)))
    ];

    private static InviteeEmailStatusCounts CalculateEmailStatuses(IEnumerable<InviteeStatisticsData> invitees)
    {
        var saveDateSent = 0;
        var invitesSent = 0;
        var noEmailsSent = 0;

        foreach (var invitee in invitees)
        {
            if (invitee.InviteEmailSent.HasValue)
                invitesSent++;
            else if (invitee.SaveTheDateEmailSent.HasValue)
                saveDateSent++;
            else
                noEmailsSent++;
        }

        return new InviteeEmailStatusCounts(saveDateSent, invitesSent, noEmailsSent);
    }

    private static InviteeCostBreakdown? CreateCostBreakdown(
        EventStatisticsData @event,
        int attendingPeople,
        IReadOnlyList<InviteeAdditionalCost> additionalCosts) =>
        @event.ShowPricingInStatistics
            ? new InviteeCostBreakdown(
                @event.PricePerHead,
                attendingPeople,
                attendingPeople * @event.PricePerHead,
                additionalCosts)
            : null;

    #endregion

    private sealed class InviteeCountAccumulator(int eventDuration)
    {
        public int PendingGroups { get; set; }
        public int AttendingGroups { get; set; }
        public int DeclinedGroups { get; set; }
        public int PendingPeople { get; set; }
        public int AttendingPeople { get; set; }
        public int DeclinedPeople { get; set; }
        public int[] DayAttendeeCounts { get; } = Enumerable.Repeat(0, Math.Max(0, eventDuration)).ToArray();
        public int AttendeesWithoutValidDay { get; set; }
        public InviteeStatusCounts Groups => new(PendingGroups, AttendingGroups, DeclinedGroups);
        public InviteeStatusCounts People => new(PendingPeople, AttendingPeople, DeclinedPeople);
    }
}

internal sealed record EventStatisticsData(
    int Id,
    DateTime StartDate,
    DateTime EndDate,
    decimal PricePerHead,
    bool ShowPricingInStatistics)
{
    public int EventDuration => Math.Max(1, (int)Math.Round((EndDate - StartDate).TotalDays) + 1);
}

internal sealed record InviteeStatisticsData(
    int EventId,
    string UserId,
    DateTime? InviteEmailSent,
    DateTime? SaveTheDateEmailSent,
    int? GuestGroupCapacity,
    RsvpStatisticsData? Rsvp)
{
    public IReadOnlyList<ParticipantAttendanceStatisticsData> ParticipantsAttendance { get; init; } = [];
    public int Capacity => Math.Max(0, GuestGroupCapacity ?? 1);
}

internal sealed record RsvpStatisticsData(bool Attending, DateTime SubmittedAt);

internal sealed record ParticipantAttendanceStatisticsData(string UserId, IReadOnlyList<int> AttendingDays);
