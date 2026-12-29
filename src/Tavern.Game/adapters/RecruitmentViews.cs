using System;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private enum HiringPage { Choose, Characters, Mercenaries }
    private HiringPage hiringPage;
    private string? searchEmployer;
    private string? searchRole;
    private bool advertise;
    private string? acceptedOffer;

    private void ResetHiring(HiringPage page = HiringPage.Choose)
    {
        hiringPage = page;
        searchEmployer = null;
        searchRole = null;
        advertise = false;
        acceptedOffer = null;
    }

    private int FreePlaces(HireView hire) => (hire.RetainerAllowance ?? 0) -
        view.Roster.Count(r => r.EmployerId == hire.Person.Id && r.Status != Whereabouts.ConfirmedDead);

    private bool ChooseEmployer(Control parent, string? selectedId, Action<string?> choose)
    {
        var eligible = view.Roster.Where(h => h.Status == Whereabouts.InTown && FreePlaces(h) > 0).ToArray();
        if (eligible.Length == 0)
        {
            Note(parent, "You need a character in town with a free retainer place.");
            return false;
        }
        var selected = eligible.FirstOrDefault(h => h.Person.Id == selectedId);
        RowTitle(parent, selected == null ? "Choose an employer" : "Employer · click to change");
        foreach (var hire in eligible)
        {
            if (selected != null && hire != selected) continue;
            var person = hire.Person;
            int free = FreePlaces(hire);
            string caption = $"{DisplayName(person)}\n{HireRole(person)} · {free} free {(free == 1 ? "place" : "places")}";
            var button = ButtonFor(parent, caption, () => Change(() => choose(selected == null ? person.Id : null)),
                selected != null);
            SetPortraitIcon(button, person);
            button.CustomMinimumSize = new Vector2(0, 68);
            button.AddThemeConstantOverride("icon_max_width", 52);
            button.AddThemeConstantOverride("h_separation", 12);
            button.TooltipText = selected == null ? $"Hire for {DisplayName(person)}" : "Change employer";
        }
        return selected != null;
    }

    private void RecruitmentChoice(Control parent, string label, string prompt, string[] items,
        int selected, Action<int> choose)
    {
        RowTitle(parent, label);
        var field = new OptionButton { CustomMinimumSize = new Vector2(0, 42), FitToLongestItem = false };
        field.AddItem(prompt);
        field.SetItemDisabled(0, true);
        foreach (var item in items) field.AddItem(item);
        field.Select(selected + 1);
        field.AddThemeFontOverride("font", fonts.Body);
        field.AddThemeFontSizeOverride("font_size", 19);
        foreach (string key in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            field.AddThemeColorOverride(key, Cream);
        field.AddThemeStyleboxOverride("normal", Frame(new("#422d21"), Brass, 1, 3));
        field.AddThemeStyleboxOverride("hover", Frame(Wood, Gold, 1, 3));
        field.AddThemeStyleboxOverride("pressed", Frame(Wood, Gold, 1, 3));
        field.AddThemeStyleboxOverride("focus", Frame(Colors.Transparent, Gold, 2, 3));
        var popup = field.GetPopup();
        popup.AddThemeFontOverride("font", fonts.Body);
        popup.AddThemeFontSizeOverride("font_size", 19);
        popup.AddThemeColorOverride("font_color", Cream);
        popup.AddThemeColorOverride("font_hover_color", Gold);
        popup.AddThemeColorOverride("font_disabled_color", Muted);
        popup.AddThemeStyleboxOverride("panel", Frame(new("#322117"), Brass, 2, 3));
        popup.AddThemeStyleboxOverride("hover", Frame(Wood, Brass, 1, 3));
        popup.AddThemeConstantOverride("v_separation", 13);
        field.ItemSelected += index =>
        {
            if (index > 0) Change(() => choose((int)index - 1));
        };
        parent.AddChild(field);
    }

    private void DrawHiring()
    {
        var panel = Flow(right);
        Heading(panel, "Hire retainers");
        if (!view.TargetedRecruitment)
        {
            // Fixed-roster demonstration scenarios support only the original call.
            DrawSearchConfirmation(panel, new StartRecruitment(view.Time.Tick));
            return;
        }

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 8);
        panel.AddChild(tabs);
        foreach (var page in new[] { HiringPage.Characters, HiringPage.Mercenaries })
        {
            var tab = ButtonFor(tabs, page.ToString(), () => Change(() => ResetHiring(page)), hiringPage == page);
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tab.Alignment = HorizontalAlignment.Center;
        }
        if (hiringPage == HiringPage.Choose)
        {
            Note(panel, "Characters lead expeditions. Mercenaries and support hands serve a character already in town.");
            return;
        }
        Gap(panel);
        bool mercenary = hiringPage == HiringPage.Mercenaries;
        if (mercenary && !ChooseEmployer(panel, searchEmployer, id =>
            { searchEmployer = id; searchRole = null; advertise = false; })) return;

        string[] roles = mercenary ? [GeneratedRecruitment.AnyOccupation, .. GeneratedRecruitment.Occupations] :
            [GeneratedRecruitment.AnyClass, .. GeneratedRecruitment.CharacterClasses];
        RecruitmentChoice(panel, mercenary ? "Occupation" : "Class", mercenary ? "Choose an occupation" : "Choose a class",
            roles, Array.IndexOf(roles, searchRole), i => { searchRole = roles[i]; advertise = false; });
        if (searchRole == null) return;

        Gap(panel);
        if (view.OpeningRecruitment && searchRole == GeneratedRecruitment.AnyClass)
            Note(panel, "Your first general call brings four adventurers.");
        else
        {
            Note(panel, SearchDescription(searchRole, advertise));
            ButtonFor(panel, $"{(advertise ? "✓ " : "")}Improved search · {MoneyText.FromSechser(Hiring.ImprovedSearchFee)}",
                () => Change(() => advertise = !advertise), advertise);
        }
        DrawSearchConfirmation(panel, new StartRecruitment(view.Time.Tick, searchRole)
            { EmployerId = searchEmployer, Advertise = advertise });
    }

    private static string SearchDescription(string role, bool improved)
    {
        if (role is GeneratedRecruitment.AnyClass or GeneratedRecruitment.AnyOccupation)
        {
            var (first, more) = GeneratedRecruitment.GeneralChances(role, improved);
            string start = first == 6 ? "One applicant guaranteed." : $"{first} in 6 for the first applicant.";
            return $"{start} Keep rolling {more} in 6 for each additional applicant until a miss.";
        }
        int chance = GeneratedRecruitment.Chance(role, improved);
        string odds = chance == 6 ? "One applicant guaranteed." : $"{chance} in 6 to find an applicant.";
        return odds + (GeneratedRecruitment.Chance(role, false) == 1
            ? " At most one Magic-User." : " Each roll of 1 brings one more and rolls again.");
    }

    private void DrawSearchConfirmation(Control panel, StartRecruitment call)
    {
        int total = call.Advertise ? Hiring.ImprovedSearchFee : view.RecruitmentFeeSilver;
        Gap(panel);
        panel.AddChild(new HSeparator());
        RowTitle(panel, $"Total · {MoneyText.FromSechser(total)} · 1 watch");
        Note(panel, FundsLabel);
        if (total > 0) Note(panel, "The fee is due even if you hire nobody.");
        string? blocked = session.Validate(call);
        ButtonFor(panel, "Confirm search", async () => await Submit(call, () =>
        {
            CloseInspection();
            ResetHiring();
        }), emphasized: true, disabled: blocked != null);
        if (blocked != null) Note(panel, blocked);
    }

    private void DrawRecruitment(VBoxContainer menu)
    {
        RowTitle(menu, "Recruitment in progress");
        Note(menu, FundsLabel);
        if (view.RecruitmentEmployerId is string employer) Note(menu, $"Hiring for {NameOf(employer)}");
        if (!view.EmptySearch) Note(menu, "Each applicant considers one offer. Those you leave behind will move on at the end of the watch.");
        ButtonFor(menu, "Finish recruitment", async () => await Submit(new FinishRecruitment(view.Time.Tick), () =>
        {
            CloseInspection();
            room = Room.Rooms;
        }), emphasized: true);
        DrawApplicants(view.Applicants);
    }

    private static VBoxContainer ApplicantCard(Control parent, bool selected)
    {
        var box = new PanelContainer();
        box.AddThemeStyleboxOverride("panel", Frame(new("#301e16ee"), selected ? Gold : Brass, selected ? 2 : 1, 4));
        parent.AddChild(box);
        var card = Column(5);
        box.AddChild(card);
        return card;
    }

    private void DrawApplicants(ImmutableArray<ApplicantView> listings)
    {
        var applicants = Flow(right);
        string? employer = view.RecruitmentEmployerId;
        Heading(applicants, "Applicants", employer == null ? null : $"For {NameOf(employer)}");
        if (acceptedOffer != null) Note(applicants, acceptedOffer);
        if (listings.IsEmpty) Note(applicants, view.EmptySearch ? "Nobody answered the call this watch." : "No applicants left.");

        if (examinedPerson != null)
        {
            var selected = listings.FirstOrDefault(applicant => applicant.Person.Id == examinedPerson.Id);
            if (selected == null) CloseInspection();
            else DrawCharacter(selected.Person, applicant: selected);
        }

        foreach (var applicant in listings)
        {
            string name = DisplayName(applicant.Person);
            bool selected = examinedPerson?.Id == applicant.Person.Id;
            var card = ApplicantCard(applicants, selected);
            var title = ButtonFor(card, $"{name} · {HireRole(applicant.Person)}", () => Change(() =>
            {
                if (!selected) offerEmployer = null;
                examinedPerson = applicant.Person;
            }), selected);
            title.TooltipText = $"Inspect {name}";
            title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            title.AddThemeFontOverride("font", fonts.Heading);
            title.AddThemeFontSizeOverride("font_size", 20);
            SetPortraitIcon(title, applicant.Person);
            if (applicant.OfferClosed)
            {
                Note(card, $"Refused {applicant.LastRefusedTerms} terms. No further offer this watch.");
                continue;
            }

            // An older save may contain a mixed search without a bound employer.
            bool chooseHere = employer == null && Retainers.IsMercenary(applicant.Person);
            if (chooseHere)
            {
                if (!selected) { Note(card, "Inspect to choose an employer."); continue; }
                if (!ChooseEmployer(card, offerEmployer, id => offerEmployer = id)) continue;
            }

            var quote = applicant.StandardOffer;
            Note(card, quote.PrepaidWeekSechser == null ? OfferPay(quote) : ShareLabel(quote) + " · weekly pay");
            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", 6);
            card.AddChild(actions);
            string? reason = null;
            foreach (var (terms, price) in new[] { (OfferTerms.Standard, quote), (OfferTerms.Improved, applicant.ImprovedOffer) })
            {
                var offer = new Offer(view.Time.Tick, applicant.Person.Id, terms)
                    { EmployerId = chooseHere ? offerEmployer : employer };
                string? blocked = session.Validate(offer);
                reason ??= blocked;
                string caption = price.PrepaidWeekSechser is int cost ? $"{terms} · {MoneyText.FromSechser(cost, compact: true)}" : terms.ToString();
                var button = ButtonFor(actions, caption, async () => await Submit(offer, () =>
                {
                    // A refusal stays on the applicant card. A hire leaves the list.
                    var hire = view.Roster.FirstOrDefault(h => h.Person.Id == applicant.Person.Id);
                    acceptedOffer = hire == null ? null : $"{name} accepted {hire.AgreedTerms} terms.";
                }), disabled: blocked != null);
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.Alignment = HorizontalAlignment.Center;
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                button.TooltipText = $"{name} · {OfferPay(price)}" + (blocked == null ? "" : $" · {blocked}");
            }
            if (reason != null && actions.GetChildren().OfType<Button>().All(b => b.Disabled)) Note(card, reason);
        }
    }

    private static string ShareLabel(HiringQuote quote) => quote.Pay.Shares switch
    {
        0 => "No treasure share",
        1 => "1 treasure share",
        decimal amount => $"{amount:0.##} treasure shares"
    };

    private static string OfferPay(HiringQuote quote)
    {
        string pay = quote.PrepaidWeekSechser is int week ? $"{MoneyText.FromSechser(week)} per week" :
            quote.Pay.DailyWageSilver > 0 ? $"{MoneyText.FromSechser(quote.Pay.DailyWageSilver)} per day" : "No fixed pay";
        return $"{ShareLabel(quote)} · {pay}";
    }
}
