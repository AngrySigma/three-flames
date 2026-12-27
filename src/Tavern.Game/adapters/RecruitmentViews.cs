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
    private enum HiringPage { Choose, Characters, Mercenaries, Standing }
    private HiringPage hiringPage;
    private string? searchEmployer;
    private string? searchRole;
    private bool advertise;

    private void ResetHiring(HiringPage page = HiringPage.Choose)
    {
        hiringPage = page;
        searchEmployer = null;
        searchRole = null;
        advertise = false;
    }

    private HireView[] AvailableEmployers() => view.Roster.Where(h => h.Status == Whereabouts.InTown &&
        h.RetainerAllowance > view.Roster.Count(r => r.EmployerId == h.Person.Id &&
            r.Status != Whereabouts.ConfirmedDead)).ToArray();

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
        if (hiringPage == HiringPage.Standing)
        {
            DrawApplicants([.. view.StandingApplicants.Where(a => a.Person.Kind.ToString() == searchRole)], standing: true);
            return;
        }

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
        if (mercenary)
        {
            var employers = AvailableEmployers();
            if (employers.Length == 0)
            {
                Note(panel, "You need a character in town with a free retainer place.");
                return;
            }
            int selected = Array.FindIndex(employers, h => h.Person.Id == searchEmployer);
            RecruitmentChoice(panel, "Employer", "Choose a character", employers.Select(h => DisplayName(h.Person)).ToArray(),
                selected, i => { searchEmployer = employers[i].Person.Id; searchRole = null; advertise = false; });
            if (selected < 0) return;
        }

        string[] roles = mercenary ? [.. GeneratedRecruitment.Occupations] :
            [GeneratedRecruitment.AnyClass, .. GeneratedRecruitment.CharacterClasses];
        RecruitmentChoice(panel, mercenary ? "Occupation" : "Class", mercenary ? "Choose an occupation" : "Choose a class",
            roles, Array.IndexOf(roles, searchRole), i => { searchRole = roles[i]; advertise = false; });
        if (searchRole == null) return;

        if (mercenary && view.StandingApplicants.Any(a => a.Person.Kind.ToString() == searchRole))
        {
            Gap(panel);
            RowTitle(panel, "Already in town");
            ButtonFor(panel, "View standing offers · free", () => Change(() => hiringPage = HiringPage.Standing));
        }
        Gap(panel);
        RowTitle(panel, "New search");
        Note(panel, mercenary ? "One applicant for this occupation." :
            $"{GeneratedRecruitment.ClassedApplicants} applicants for this call.");
        Note(panel, $"Advertising gives a {GeneratedRecruitment.ExtraChanceInSix(searchRole)} in 6 chance of one more.");
        ButtonFor(panel, $"{(advertise ? "✓ " : "")}Advertise · +{Hiring.AdvertisingFee} Sechser",
            () => Change(() => advertise = !advertise), advertise);
        DrawSearchConfirmation(panel, new StartRecruitment(view.Time.Tick, searchRole)
            { EmployerId = searchEmployer, Advertise = advertise });
    }

    private void DrawSearchConfirmation(Control panel, StartRecruitment call)
    {
        int total = view.RecruitmentFeeSilver + (call.Advertise ? Hiring.AdvertisingFee : 0);
        Gap(panel);
        panel.AddChild(new HSeparator());
        RowTitle(panel, $"Total · {total} Sechser · 1 watch");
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
        if (view.RecruitmentEmployerId is string employer) Note(menu, $"Hiring for {NameOf(employer)}");
        Note(menu, "Each applicant considers one offer. Those you leave behind will move on at the end of the watch.");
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

    private void DrawApplicants(ImmutableArray<ApplicantView> listings, bool standing = false)
    {
        var applicants = Flow(right);
        string? employer = standing ? searchEmployer : view.RecruitmentEmployerId;
        Heading(applicants, standing ? "Standing offers" : "Applicants",
            employer == null ? null : $"For {NameOf(employer)}");
        if (standing)
            ButtonFor(applicants, "‹  Back to search", () => Change(() =>
            {
                CloseInspection();
                hiringPage = HiringPage.Mercenaries;
            }));
        if (listings.IsEmpty) Note(applicants, "No applicants left.");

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
            title.AddThemeFontOverride("font", fonts.Heading);
            title.AddThemeFontSizeOverride("font_size", 20);
            SetPortraitIcon(title, applicant.Person);
            if (applicant.OfferClosed)
            {
                Note(card, $"Refused {applicant.LastRefusedTerms} terms. No further offer this watch.");
                continue;
            }

            // Existing mixed searches can still be opened from saves or the terminal.
            bool chooseHere = employer == null && Retainers.IsMercenary(applicant.Person);
            if (chooseHere)
            {
                if (!selected) { Note(card, "Inspect to choose an employer."); continue; }
                var eligible = AvailableEmployers();
                if (eligible.Length == 0) { Note(card, "No character has a free retainer place."); continue; }
                RecruitmentChoice(card, "Employer", "Choose a character", eligible.Select(h => DisplayName(h.Person)).ToArray(),
                    Array.FindIndex(eligible, h => h.Person.Id == offerEmployer), i => offerEmployer = eligible[i].Person.Id);
                if (offerEmployer == null) continue;
            }

            var quote = applicant.StandardOffer;
            Note(card, quote.PrepaidWeekSechser == null ? OfferPay(quote) : ShareLabel(quote) + " · weekly pay in Sechser");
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
                string caption = price.PrepaidWeekSechser is int cost ? $"{terms} · {cost}" : terms.ToString();
                var button = ButtonFor(actions, caption, async () => await Submit(offer), disabled: blocked != null);
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.Alignment = HorizontalAlignment.Center;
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
        string pay = quote.PrepaidWeekSechser is int week ? $"{week} Sechser per week" :
            quote.Pay.DailyWageSilver > 0 ? $"{quote.Pay.DailyWageSilver} silver per day" : "No fixed pay";
        return $"{ShareLabel(quote)} · {pay}";
    }
}
