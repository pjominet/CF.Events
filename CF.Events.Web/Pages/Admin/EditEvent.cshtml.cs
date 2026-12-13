using System.ComponentModel.DataAnnotations;
using CF.Events.Web.Data;
using CF.Events.Web.Infrastructure.Extensions;
using CF.Events.Web.Infrastructure.ModelBinders;
using CF.Events.Web.Infrastructure.Validators;
using CF.Events.Web.Models;
using CF.Events.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using AspNetCoreHero.ToastNotification.Abstractions;
using static CF.Events.Web.Infrastructure.Constants;

namespace CF.Events.Web.Pages.Admin;

[Authorize(Roles = Roles.Admin)]
public class EditEventModel(
    EventsDbContext db,
    IFileService fileService,
    INotyfService toastNotification,
    IEmailTemplateService emailTemplateService) : PageModel
{
    [BindProperty] public EventModel Event { get; set; } = null!;

    [BindProperty] public string? RedirectAfterSave { get; set; }
    [BindProperty] public string? ActiveTab { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var @event = await db.Events
                .Include(e => e.BookingLinks)
                .Include(e => e.EventFaq)
                .Include(e => e.EventSchedule)
                .Include(e => e.AdditionalCosts)
                .FirstOrDefaultAsync(e => e.Id == id.Value);

            if (@event is null)
            {
                toastNotification.Error("Event not found");
                return RedirectToPage("/Admin/Events");
            }

            Event = new EventModel
            {
                Id = @event.Id,
                Name = @event.Name,
                StartDate = @event.StartDate,
                EndDate = @event.EndDate,
                Location = @event.Location,
                Description = @event.Description,
                TravelInstructions = @event.TravelInstructions,
                AccommodationCodes = @event.AccommodationCodes,
                AccommodationDetails = @event.AccommodationDetails,
                SaveDateEmailTemplateId = @event.SaveDateTemplateId,
                InvitationEmailTemplateId = @event.InvitationTemplateId,
                MaxParticipantsPerRsvp = @event.MaxParticipantsPerRsvp,
                PricePerHead = @event.PricePerHead,
                ShowPricingInStatistics = @event.ShowPricingInStatistics,
                SendWithLink = @event.EmailWithLink,
                DonationTypes = GetDonationTypes(@event),
                DonationIban = @event.DonationIban,
                AccountOwner = @event.IbanAccountOwner,
                TransactionReference = @event.IbanTransferReference,
                DonationLink = @event.DonationLink,
                PhysicalGiftInfo = @event.PhysicalGiftInfo,
                BookingLinks = [.. @event.BookingLinks.Select(bl => bl.Link)],
                IsFinalised = @event.IsFinalised,
                RsvpDeadline = @event.RsvpDeadline,
                FaqItems =
                [
                    .. @event.EventFaq.OrderBy(f => f.SortOrder)
                        .Select(f => new FaqInputModel
                        {
                            Question = f.Question,
                            Answer = f.Answer,
                            SortOrder = f.SortOrder
                        })
                ],
                ScheduleSteps =
                [
                    .. @event.EventSchedule.OrderBy(es => es.Day)
                        .ThenBy(s => s.StartTime.Hour < 6 ? 1 : 0)
                        .ThenBy(s => s.StartTime)
                        .Select(s => new ScheduleInputModel
                        {
                            Day = s.Day,
                            StartTime = s.StartTime,
                            EndTime = s.EndTime,
                            Label = s.Label
                        })
                ],
                AdditionalCosts =
                [
                    .. @event.AdditionalCosts.OrderBy(cost => cost.SortOrder)
                        .Select(cost => new AdditionalCostInputModel
                        {
                            Label = cost.Label,
                            Amount = cost.Amount
                        })
                ]
            };

            Event.TemplateOptions = await GetEmailTemplateOptions([Event.SaveDateEmailTemplateId, Event.InvitationEmailTemplateId]);
        }
        else
        {
            Event = new EventModel
            {
                StartDate = DateTime.Today.AddDays(1),
                EndDate = DateTime.Today.AddDays(1),
                DonationTypes = [],
                AdditionalCosts = [],
                UploadSessionId = Guid.NewGuid().ToString(),
                TemplateOptions = await GetEmailTemplateOptions([Event.SaveDateEmailTemplateId, Event.InvitationEmailTemplateId])
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var isSudo = User.IsSudo();
        var isNew = Event.Id == 0;
        Event? existingEvent = null;

        if (!isNew)
        {
            existingEvent = await db.Events
                .Include(e => e.BookingLinks)
                .Include(e => e.EventFaq)
                .Include(e => e.EventSchedule)
                .Include(e => e.AdditionalCosts)
                .FirstOrDefaultAsync(e => e.Id == Event.Id);

            if (existingEvent is null)
            {
                toastNotification.Error("Event not found");
                return RedirectToPage("/Admin/Events");
            }
        }

        var pricingBindingErrors = ModelState
            .Where(entry => entry.Value?.Errors.Count > 0 &&
                            (entry.Key.Equals("Event.PricePerHead", StringComparison.OrdinalIgnoreCase) ||
                             entry.Key.StartsWith("Event.AdditionalCosts[", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(entry => entry.Value!.Errors.Select(error => (
                entry.Key,
                entry.Value.AttemptedValue,
                ErrorMessage: string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Enter a valid amount." : error.ErrorMessage)))
            .ToList();

        if (!isSudo)
        {
            Event.PricePerHead = existingEvent?.PricePerHead ?? 0m;
            Event.ShowPricingInStatistics = existingEvent?.ShowPricingInStatistics ?? false;
            Event.AdditionalCosts = existingEvent is null
                ? []
                : [.. existingEvent.AdditionalCosts.OrderBy(cost => cost.SortOrder)
                    .Select(cost => new AdditionalCostInputModel { Label = cost.Label, Amount = cost.Amount })];
            Event.SaveDateEmailTemplateId = existingEvent?.SaveDateTemplateId;
            Event.InvitationEmailTemplateId = existingEvent?.InvitationTemplateId;
            Event.SendWithLink = existingEvent?.EmailWithLink ?? false;
            Event.MaxParticipantsPerRsvp = existingEvent?.MaxParticipantsPerRsvp ?? 4;
            Event.RsvpDeadline = existingEvent?.RsvpDeadline;
            Event.IsFinalised = existingEvent?.IsFinalised ?? false;
        }

        // Pre-filter FAQ and Schedule steps to ignore empty ones to avoid model state tripping over invalid entries
        Event.FaqItems = [.. Event.FaqItems.Where(f => f.Question.HasValue() || f.Answer.HasValue())];
        Event.ScheduleSteps = [.. Event.ScheduleSteps.Where(s => s.Label.HasValue() && s.Day <= Event.MaxEventDays())];

        ModelState.Clear();
        TryValidateModel(Event, nameof(EventModel));

        if (isSudo)
        {
            foreach (var (key, attemptedValue, errorMessage) in pricingBindingErrors)
            {
                ModelState.SetModelValue(key, attemptedValue ?? string.Empty, attemptedValue);
                ModelState.AddModelError(key, errorMessage);
            }
        }

        if (decimal.Round(Event.PricePerHead, 2) != Event.PricePerHead)
            ModelState.AddModelError("Event.PricePerHead", "Use no more than 2 decimal places.");

        for (var i = 0; i < Event.AdditionalCosts.Count; i++)
        {
            var amount = Event.AdditionalCosts[i].Amount;
            if (amount.HasValue && decimal.Round(amount.Value, 2) != amount.Value)
                ModelState.AddModelError($"Event.AdditionalCosts[{i}].Amount", "Use no more than 2 decimal places.");
        }

        if (Event.EndDate < Event.StartDate)
            ModelState.AddModelError("Event.EndDate", "End Date cannot be earlier than Start Date");

        if (Event.DonationTypes.Contains(DonationType.Iban))
        {
            if (Event.DonationIban.HasValue() && !IbanValidator.IsValid(Event.DonationIban))
                ModelState.AddModelError("Event.DonationIban", "Invalid Iban");

            if (!Event.AccountOwner.HasValue())
                ModelState.AddModelError("Event.AccountOwner", "Account Owner is required");
        }

        if (!ModelState.IsValid)
        {
            Event.TemplateOptions = await GetEmailTemplateOptions([Event.SaveDateEmailTemplateId, Event.InvitationEmailTemplateId]);
            toastNotification.Warning($"There are {ModelState.ErrorCount} form issues");
            return Page();
        }

        Event @event;
        if (isNew)
        {
            @event = new Event { CreatedAt = DateTime.UtcNow };
            db.Events.Add(@event);
        }
        else
        {
            @event = existingEvent!;
        }

        @event.Name = Event.Name;
        @event.StartDate = Event.StartDate;
        @event.EndDate = Event.EndDate;
        @event.Location = Event.Location;
        @event.Description = Event.Description;
        @event.TravelInstructions = Event.TravelInstructions;
        @event.AccommodationCodes = Event.AccommodationCodes;
        @event.AccommodationDetails = Event.AccommodationDetails;
        if (isSudo)
        {
            @event.SaveDateTemplateId = Event.SaveDateEmailTemplateId;
            @event.InvitationTemplateId = Event.InvitationEmailTemplateId;
            @event.EmailWithLink = Event.SendWithLink;
            @event.MaxParticipantsPerRsvp = Event.MaxParticipantsPerRsvp;
            @event.PricePerHead = Event.PricePerHead;
            @event.ShowPricingInStatistics = Event.ShowPricingInStatistics;
            @event.IsFinalised = Event.IsFinalised;
            @event.RsvpDeadline = Event.RsvpDeadline;
        }

        if (Event.DonationTypes.Contains(DonationType.Iban))
        {
            @event.DonationIban = Event.DonationIban;
            @event.IbanAccountOwner = Event.AccountOwner;
            @event.IbanTransferReference = Event.TransactionReference.HasValue() ? Event.TransactionReference : @event.GetDonationReference();
        }
        else
        {
            @event.DonationIban = null;
            @event.IbanAccountOwner = null;
            @event.IbanTransferReference = null;
        }

        @event.DonationLink = Event.DonationTypes.Contains(DonationType.Link) ? Event.DonationLink : null;
        @event.PhysicalGiftInfo = Event.DonationTypes.Contains(DonationType.Physical) ? Event.PhysicalGiftInfo : null;

        // Booking Links
        @event.BookingLinks.Clear();
        foreach (var link in Event.BookingLinks.Where(l => l.HasValue()))
        {
            var trimmedLink = link.Trim();
            var type = LinkType.Web;
            if (trimmedLink.IsEmail()) type = LinkType.Email;
            else if (trimmedLink.IsPhoneNumber()) type = LinkType.Phone;
            else if (!trimmedLink.StartsWith("http", StringComparison.OrdinalIgnoreCase)) trimmedLink = $"https://{trimmedLink}";

            @event.BookingLinks.Add(new BookingLink { Link = trimmedLink, Type = type });
        }

        // FAQ
        @event.EventFaq.Clear();
        var faqIndex = 1;
        foreach (var faq in Event.FaqItems)
        {
            @event.EventFaq.Add(new EventFaqItem { Question = faq.Question, Answer = faq.Answer, SortOrder = faqIndex++ });
        }

        // Schedule
        @event.EventSchedule.Clear();
        foreach (var step in Event.ScheduleSteps)
        {
            @event.EventSchedule.Add(new EventScheduleStep { Day = step.Day, StartTime = step.StartTime, EndTime = step.EndTime, Label = step.Label });
        }

        if (isSudo)
        {
            @event.AdditionalCosts.Clear();
            for (var i = 0; i < Event.AdditionalCosts.Count; i++)
            {
                var cost = Event.AdditionalCosts[i];
                @event.AdditionalCosts.Add(new EventAdditionalCost { Label = cost.Label!, Amount = cost.Amount!.Value, SortOrder = i });
            }
        }

        await db.SaveChangesAsync();

        if (isNew && Event.UploadSessionId.HasValue())
        {
            await fileService.MoveEventImagesAsync(Event.UploadSessionId, @event.Id);

            // Update URLs in Description and TravelInstructions
            var tempPath = $"/events/{Event.UploadSessionId}/image/";
            var permanentPath = $"/events/{@event.Id}/image/";

            if (@event.Description.HasValue())
                @event.Description = @event.Description.Replace(tempPath, permanentPath);

            if (@event.TravelInstructions.HasValue())
                @event.TravelInstructions = @event.TravelInstructions.Replace(tempPath, permanentPath);

            await db.SaveChangesAsync();
        }

        var currentEventImages = @event.ExtractEventImageFileNames();
        await fileService.SyncEventImagesAsync(@event.Id, currentEventImages);

        toastNotification.Success($"Event {(isNew ? "created" : "updated")} successfully!");

        if (!RedirectAfterSave.HasValue() || (!Url.IsLocalUrl(RedirectAfterSave) && !RedirectAfterSave.StartsWith('/')))
            return RedirectToPage(new { id = @event.Id, tab = ActiveTab });

        var redirectUrl = RedirectAfterSave;
        if (!ActiveTab.HasValue())
            return Redirect(redirectUrl);

        var separator = redirectUrl.Contains('?') ? "&" : "?";
        redirectUrl += $"{separator}tab={ActiveTab}";
        return Redirect(redirectUrl);
    }

    private static List<DonationType> GetDonationTypes(Event @event)
    {
        var types = new List<DonationType>();
        if (@event.DonationIban.HasValue()) types.Add(DonationType.Iban);
        if (@event.DonationLink.HasValue()) types.Add(DonationType.Link);
        if (@event.PhysicalGiftInfo.HasValue()) types.Add(DonationType.Physical);
        return types;
    }

    private async Task<List<SelectListItem>> GetEmailTemplateOptions(string?[] selectedTemplateIds)
    {
        var eventEmailTemplates = await emailTemplateService.GetEmailTemplatesAsync(["event"]);
        var options = eventEmailTemplates.Select(t => new SelectListItem
        {
            Value = t.Id,
            Text = t.Label,
            Selected = selectedTemplateIds.Contains(t.Id)
        }).ToList();

        // Ensure currently selected templates are always in the list to avoid data loss on connection issues
        foreach (var selectedId in selectedTemplateIds)
        {
            if (selectedId.HasValue() && options.All(o => o.Value != selectedId))
            {
                options.Add(new SelectListItem
                {
                    Value = selectedId,
                    Text = $"Template {selectedId}",
                    Selected = true
                });
            }
        }

        return options;
    }

    public class EventModel
    {
        public int Id { get; set; }
        public string? UploadSessionId { get; set; }
        [Required, StringLength(100)] public string Name { get; set; } = null!;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Location { get; set; }
        public bool IsFinalised { get; set; }
        public DateOnly? RsvpDeadline { get; set; }
        [Required] public string Description { get; set; } = null!;
        public string? TravelInstructions { get; set; }

        [ModelBinder(BinderType = typeof(FlatListModelBinder))]
        public List<string> AccommodationCodes { get; set; } = [];

        public string? AccommodationDetails { get; set; }
        public string? SaveDateEmailTemplateId { get; set; }
        public bool SendWithLink { get; set; }
        public string? InvitationEmailTemplateId { get; set; }
        public List<SelectListItem> TemplateOptions { get; set; } = [];
        public int MaxParticipantsPerRsvp { get; set; } = 4;

        [Range(typeof(decimal), "0", "100000.00")]
        public decimal PricePerHead { get; set; }
        public bool ShowPricingInStatistics { get; set; }

        public List<DonationType> DonationTypes { get; set; } = [];
        public string? DonationIban { get; set; }
        public string? AccountOwner { get; set; }
        public string? TransactionReference { get; set; }
        public string? DonationLink { get; set; }
        public string? PhysicalGiftInfo { get; set; }

        [ModelBinder(BinderType = typeof(FlatListModelBinder))]
        public List<string> BookingLinks { get; set; } = [];

        public List<FaqInputModel> FaqItems { get; set; } = [];
        public List<ScheduleInputModel> ScheduleSteps { get; set; } = [];
        public List<AdditionalCostInputModel> AdditionalCosts { get; set; } = [];

        public int MaxEventDays() => (EndDate - StartDate).Days + 1;
    }

    public class FaqInputModel
    {
        public string Question { get; set; } = null!;
        public string Answer { get; set; } = null!;
        public int SortOrder { get; set; }
    }

    public class ScheduleInputModel
    {
        public int Day { get; set; }
        public TimeOnly StartTime { get; set; }
        public TimeOnly? EndTime { get; set; }
        public string Label { get; set; } = null!;
    }

    public class AdditionalCostInputModel
    {
        [Required, StringLength(100)] public string? Label { get; set; }
        [Required, Range(typeof(decimal), "0", "9999999999999999.99")] public decimal? Amount { get; set; }
    }

    public enum DonationType
    {
        Iban,
        Link,
        Physical
    }
}
