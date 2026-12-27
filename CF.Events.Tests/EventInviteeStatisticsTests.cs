using CF.Events.Web.Models;

namespace CF.Events.UnitTests;

public class EventInviteeStatisticsTests
{
    [Fact]
    public void Create_ShouldCountEachParticipantOncePerSelectedDay()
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
    public void Create_ShouldOnlyIncludeSubmittedAttendingRsvpsForRequestedEvent()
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
    public void Create_ShouldApplyGuestGroupCapacityToDayCounts()
    {
        var invitee = CreateInvitee(1, "group", CreateRsvp("group", 1, true, DateTime.UtcNow, [1], [2], [2]), 2);

        var statistics = CreateStatistics([invitee], eventDuration: 3);

        Assert.Equal(2, statistics.People.Attending);
        Assert.Equal([1, 1, 0], statistics.AttendanceByDay.Select(day => day.Attendees));
    }

    [Fact]
    public void Create_ShouldReportAttendeesWithoutAnyValidDay()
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
    public void Create_ShouldIncludeZeroCountDaysWhenThereAreNoAttendees()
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
    }

    private static EventInviteeStatistics CreateStatistics(IEnumerable<EventUser> invitees, int eventId = 1, int eventDuration = 3) =>
        EventInviteeStatistics.Create(eventId, eventDuration, invitees, 0, [], false);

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
