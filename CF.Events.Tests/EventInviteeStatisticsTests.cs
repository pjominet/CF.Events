using CF.Events.Web.Data;
using CF.Events.Web.Models;
using CF.Events.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace CF.Events.UnitTests;

public class EventInviteeStatisticsTests
{
    [Fact]
    public void CalculateStatistics_ShouldCountEachParticipantOncePerSelectedDay()
    {
        var invitee = CreateInvitee(1, "attendee", CreateRsvp("attendee", 1, true, DateTime.UtcNow, [1, 2, 2], [2], [3]), 3);

        var statistics = CreateStatistics([invitee], eventDuration: 3);

        Assert.Equal(3, statistics.People.Attending);
        Assert.Equal(
            [
                new InviteeDayAttendance(1, 1, 33.3),
                new InviteeDayAttendance(2, 2, 66.7),
                new InviteeDayAttendance(3, 1, 33.3)
            ],
            statistics.AttendanceByDay);
        Assert.Equal(0, statistics.AttendeesWithoutValidDay);
    }

    [Fact]
    public void CalculateStatistics_ShouldOnlyIncludeSubmittedAttendingRsvpsForRequestedEvent()
    {
        var invitees = new[]
        {
            CreateInvitee(1, "pending", CreateRsvp("pending", 1, true, DateTime.MinValue, [1])),
            CreateInvitee(1, "declined", CreateRsvp("declined", 1, false, DateTime.UtcNow, [1])),
            CreateInvitee(2, "other-event", CreateRsvp("other-event", 2, true, DateTime.UtcNow, [1])),
            CreateInvitee(1, "attending", CreateRsvp("attending", 1, true, DateTime.UtcNow, [2]))
        };

        var statistics = CreateStatistics(invitees, eventDuration: 3);

        Assert.Equal(new InviteeStatusCounts(1, 1, 1), statistics.Groups);
        Assert.Equal(new InviteeStatusCounts(1, 1, 1), statistics.People);
        Assert.Equal(
            [
                new InviteeDayAttendance(1, 0, 0),
                new InviteeDayAttendance(2, 1, 100),
                new InviteeDayAttendance(3, 0, 0)
            ],
            statistics.AttendanceByDay);
    }

    [Fact]
    public void CalculateStatistics_ShouldApplyGuestGroupCapacityToDayCounts()
    {
        var invitee = CreateInvitee(1, "group", CreateRsvp("group", 1, true, DateTime.UtcNow, [1], [2], [2]), 2);

        var statistics = CreateStatistics([invitee], eventDuration: 3);

        Assert.Equal(2, statistics.People.Attending);
        Assert.Equal([1, 1, 0], statistics.AttendanceByDay.Select(day => day.Attendees));
    }

    [Fact]
    public void CalculateStatistics_ShouldReportAttendeesWithoutAnyValidDay()
    {
        var invitees = new[]
        {
            CreateInvitee(1, "invalid-days", CreateRsvp("invalid-days", 1, true, DateTime.UtcNow, [0, 3])),
            CreateInvitee(1, "valid-and-invalid-days", CreateRsvp("valid-and-invalid-days", 1, true, DateTime.UtcNow, [2, 99])),
            CreateInvitee(1, "legacy", CreateRsvp("legacy", 1, true, DateTime.UtcNow))
        };

        var statistics = CreateStatistics(invitees, eventDuration: 2);

        Assert.Equal(3, statistics.People.Attending);
        Assert.Equal([0, 1], statistics.AttendanceByDay.Select(day => day.Attendees));
        Assert.Equal(2, statistics.AttendeesWithoutValidDay);
    }

    [Fact]
    public void CalculateStatistics_ShouldIncludeZeroCountDaysWhenThereAreNoAttendees()
    {
        var statistics = CreateStatistics([], eventDuration: 2);

        Assert.Equal(0, statistics.People.Attending);
        Assert.Equal(
            [
                new InviteeDayAttendance(1, 0, 0),
                new InviteeDayAttendance(2, 0, 0)
            ],
            statistics.AttendanceByDay);
        Assert.Equal(0, statistics.AttendeesWithoutValidDay);
        Assert.Null(statistics.CostBreakdown);
    }

    [Fact]
    public void CalculateStatistics_ShouldCountEmailStatusesAndIncludeOrderedCostBreakdownWhenEnabled()
    {
        var eventInfo = CreateEvent();
        eventInfo.PricePerHead = 15.5m;
        eventInfo.ShowPricingInStatistics = true;
        eventInfo.AdditionalCosts =
        [
            new EventAdditionalCost { Id = 3, EventId = 1, Label = "Second", Amount = 4m, SortOrder = 1 },
            new EventAdditionalCost { Id = 2, EventId = 1, Label = "First", Amount = 7m, SortOrder = 1 }
        ];
        var attending = CreateInvitee(1, "attending", CreateRsvp("attending", 1, true, DateTime.UtcNow, [1]), 2);
        attending.InviteEmailSent = DateTime.UtcNow;
        attending.SaveTheDateEmailSent = DateTime.UtcNow;
        var saveDateSent = CreateInvitee(1, "save-date", capacity: 1);
        saveDateSent.SaveTheDateEmailSent = DateTime.UtcNow;
        var noEmailsSent = CreateInvitee(1, "no-emails", CreateRsvp("no-emails", 1, false, DateTime.UtcNow));

        var statistics = EventInviteeStatisticsService.CalculateStatistics(eventInfo, [attending, saveDateSent, noEmailsSent]);

        Assert.Equal(new InviteeEmailStatusCounts(1, 1, 1), statistics.EmailStatuses);
        var costBreakdown = Assert.IsType<InviteeCostBreakdown>(statistics.CostBreakdown);
        Assert.Equal(15.5m, costBreakdown.PricePerHead);
        Assert.Equal(1, costBreakdown.AttendingPeople);
        Assert.Equal(15.5m, costBreakdown.AttendeeHeadCost);
        Assert.Equal(26.5m, costBreakdown.Total);
        Assert.Equal(
            [new InviteeAdditionalCost("First", 7m), new InviteeAdditionalCost("Second", 4m)],
            costBreakdown.AdditionalCosts);
    }

    [Fact]
    public void CalculateStatistics_ShouldOmitCostBreakdownWhenPricingIsDisabled()
    {
        var eventInfo = CreateEvent();
        eventInfo.PricePerHead = 20m;

        var statistics = EventInviteeStatisticsService.CalculateStatistics(eventInfo, []);

        Assert.Null(statistics.CostBreakdown);
    }

    private static EventInviteeStatistics CreateStatistics(IEnumerable<EventUser> invitees, int eventId = 1, int eventDuration = 3) =>
        EventInviteeStatisticsService.CalculateStatistics(CreateEvent(eventId, eventDuration), invitees);

    private static Event CreateEvent(int eventId = 1, int eventDuration = 3)
    {
        var startDate = new DateTime(2025, 1, 1);
        return new Event
        {
            Id = eventId,
            StartDate = startDate,
            EndDate = startDate.AddDays(eventDuration - 1)
        };
    }

    private static EventUser CreateInvitee(int eventId, string userId, Rsvp? rsvp = null, int capacity = 1) => new()
    {
        EventId = eventId,
        UserId = userId,
        User = new AppUser
        {
            Id = userId,
            GuestGroup = new GuestGroup
            {
                Label = "Guests",
                GuestUserId = userId,
                MaxPeople = capacity
            }
        },
        Rsvp = rsvp
    };

    private static Rsvp CreateRsvp(string userId, int eventId, bool attending, DateTime submittedAt, params int[][] attendingDays) => new()
    {
        EventId = eventId,
        UserId = userId,
        Attending = attending,
        SubmittedAt = submittedAt,
        ParticipantsAttendance =
        [
            .. attendingDays.Select((days, index) => new ParticipantAttendance
            {
                EventId = eventId,
                UserId = userId,
                ParticipantName = $"Person {index + 1}",
                AttendingDays = [.. days]
            })
        ]
    };
}
