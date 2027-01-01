using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private bool conversationHeld;
    private readonly HashSet<string> patients = [];
    private int treatmentDays = 1;

    private void ResetVisit()
    {
        pendingRathausAction = null;
        conversationHeld = false;
        patients.Clear();
        treatmentDays = 1;
        siteBusiness = false;
        ResetMarket();
    }

    private void ContactGrade(Control panel, string site)
    {
        if (view.Services?.Discounts.TryGetValue(site, out int discount) != true) return;
        Note(panel, discount switch
        {
            0 => "Acquaintance",
            5 => "Familiar · 5% off",
            10 => "Trusted · 10% off",
            _ => $"{discount}% off"
        });
    }

    private void DrawServices(Control panel, CitySite site, bool visiting)
    {
        if (view.Services is not { } services) return;
        foreach (var quote in services.Offers.Where(q => q.Offer.SiteId == site.Id))
        {
            var offer = quote.Offer;
            Gap(panel);
            RowTitle(panel, offer.Name);
            if (offer.Service == TownService.Treatment)
            {
                DrawTreatment(panel, services, quote.PriceSilver, visiting);
                continue;
            }
            if (offer.Beds > 0) Note(panel, $"+{offer.Beds} beds · {services.Beds} beds now");
            if (offer.ResearchValue > 0) Note(panel, $"+{MoneyText.FromSechser(offer.ResearchValue)} library value for new research");
            if (offer.DailyIncome > 0)
            {
                string cost = offer.DailyCost > 0 ? $" less {MoneyText.FromSechser(offer.DailyCost)} for supplies" : "";
                Note(panel, $"+{MoneyText.FromSechser(offer.DailyIncome)}{cost} each morning after completion");
            }
            if (quote.CompletionTick is int ready)
            {
                string state = ready > view.Time.Tick ? "Due" : "Completed";
                Note(panel, $"Paid {MoneyText.FromSechser(quote.PriceSilver)} · {state} {Date(ready)}");
                continue;
            }
            long due = view.Time.Tick + 1L + offer.LeadWatches;
            if (due <= int.MaxValue) Note(panel, $"{MoneyText.FromSechser(quote.PriceSilver)} · Ready {Date((int)due)}");
            if (visiting) FinishService(panel, new(offer.Service), "Order and finish visit");
        }
    }

    private void DrawTreatment(Control panel, TownServiceView services, int price, bool visiting)
    {
        Note(panel, $"{MoneyText.FromSechser(price)} per patient each morning · +1 Wound after a full day in town");
        foreach (var day in services.Appointments)
            Note(panel, $"{NameOf(day.PatientId)} · {Date(day.StartTick)} · {MoneyText.FromSechser(day.PriceSilver)}");
        if (services.EligiblePatients.IsEmpty)
        {
            Note(panel, "No wounded patients in town need a booking.");
            return;
        }
        if (services.TreatmentStartTick > int.MaxValue) return;
        Note(panel, $"First day · {Date((int)services.TreatmentStartTick)}");
        foreach (string id in services.EligiblePatients)
        {
            var health = view.Roster.Single(h => h.Person.Id == id).Condition!;
            string label = $"{NameOf(id)} · {health.Wounds}/{health.MaxWounds} Wounds";
            if (!visiting) Note(panel, label);
            else ButtonFor(panel, label, () => Change(() =>
            {
                if (!patients.Add(id)) patients.Remove(id);
            }), patients.Contains(id));
        }
        if (!visiting) return;
        var days = new HBoxContainer();
        panel.AddChild(days);
        QuantityButton(days, "−", () => Change(() => treatmentDays--), treatmentDays <= 1);
        var count = Text($"Days · {treatmentDays}", 19, Cream, align: HorizontalAlignment.Center);
        count.AutowrapMode = TextServer.AutowrapMode.Off;
        days.AddChild(count);
        QuantityButton(days, "+", () => Change(() => treatmentDays++), treatmentDays >= TownServices.MaxTreatmentDays);
        Note(panel, $"Total · {MoneyText.FromSechser((long)price * treatmentDays * patients.Count)}");
        Note(panel, "Leaving cancels future care. Today’s payment is kept once treatment starts.");
        if (patients.Count > 0)
            FinishService(panel, new(TownService.Treatment) { Patients = [.. patients.Order()], Days = treatmentDays },
                "Book and finish visit");
    }

    private void FinishService(Control panel, ServiceOrder order, string label)
    {
        var command = new FinishTownVisit(view.Time.Tick) { Service = order, Conversation = conversationHeld };
        string? error = session.Validate(command);
        if (error != null) Note(panel, error);
        var site = view.ActiveTownVisit;
        ButtonFor(panel, label, async () => await Submit(command, () => Navigate(Place.City, inspectSite: site)),
            emphasized: true, disabled: error != null);
    }

    private Dialogue ContactDialogue(string site)
    {
        var (portrait, name) = TownContactPortrait(site)!.Value;
        var (greeting, question, answer, farewell) = site switch
        {
            "builders-yard" => ("Good day, mistress. Is there work to be done at your inn?",
                "What would it cost to make room for more beds?",
                view.Services?.Offers.FirstOrDefault(q => q.Offer.Service == TownService.Lodging)?.CompletionTick is int ready
                    ? ready > view.Time.Tick ? "Your work is already in hand. Here’s when we expect to be finished."
                        : "The work is done. You can put those new beds to use."
                    : "I can give you a price for the work. Look at when it’ll be ready, too.",
                "Take your time over it."),
            "book-dealer" => ("Good day. What sort of books are you after?",
                "Anything to help a scholar with their studies?",
                view.Services?.Offers.Any(q => q.Offer.ResearchValue > 0 && q.OrderedTick == null) == true
                    ? "Have a look at these. A scholar comes back to them again and again."
                    : "I have nothing of that sort to offer at present.",
                "You’re welcome to look through them."),
            "doctor" => ("Good day. Is someone in need of tending?", "How do I arrange a day of treatment?",
                view.Services?.EligiblePatients.IsEmpty == false
                    ? "Tell me who’s coming and for how many days. They must be here from morning through the night."
                    : "Bring me the particulars when there’s someone in need of care.",
                "Let me know which morning will suit you."),
            "rathaus" => ("Good day, mistress. What business brings you to the Rathaus?",
                "Are there any new petitions?", "I can look through the petitions and have the particulars entered for you.",
                "Thank you for calling."),
            "market" => ("Good day! What are you short of at the Three Flames?", "What supplies have you for sale?",
                "Have a look at what I’ve laid out. Tell me what you need and how much.", "Look around at your leisure."),
            "smithy" => ("What brings you to the forge?", "I’m looking to commission a blade.",
                "Then tell me who’s to carry it.", "I’ll be here."),
            "armory" => ("Come in. What are you looking for today?", "Can I commission a piece of armour?",
                "Tell me who’s to wear it. I’ll need that before I can take your order.", "Good day to you."),
            "graveyard" => ("Good day. Have you come to remember someone?", "May I read the names?",
                view.Memorial.IsEmpty ? "There are no names on the list yet." : "Of course. The names we have on record are here.",
                "Take as long as you wish."),
            _ => throw new ArgumentOutOfRangeException(nameof(site))
        };
        return new(name, portrait,
        [
            new(name, greeting, [new(question, 1, () =>
            {
                if (site == "graveyard") return;
                conversationHeld = true;
                siteBusiness = site is "market" or "armory" or "smithy";
                marketOrdersOpen = false;
                selectedMarketItem = null;
                if (site == Rathaus.SiteId) pendingRathausAction = new RathausInquiry();
            }), new("Perhaps another time.", 2)]),
            new(name, answer, [new("Thank you.", 3)]),
            new(name, farewell)
        ]);
    }
}
