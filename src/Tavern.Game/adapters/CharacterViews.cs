using System.Collections.Immutable;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private void DrawRoster()
    {
        var roster = Flow(right);
        Heading(roster, "Roster");
        var living = view.Roster.Where(hire => hire.Status != Whereabouts.ConfirmedDead).ToArray();
        if (living.Length == 0) Note(roster, "No adventurers on the roster.");

        foreach (var (title, status) in new[]
            {
                ("In town", Whereabouts.InTown), ("Adventuring", Whereabouts.Away),
                ("Reported missing", Whereabouts.ReportedMissing), ("Disappeared", Whereabouts.Disappeared)
            })
        {
            var members = living.Where(hire => hire.Status == status).ToArray();
            if (members.Length == 0) continue;
            RosterSection(roster, title);
            foreach (var group in members.Where(hire => !Retainers.IsRetainer(hire.Person))
                .GroupBy(hire => hire.Person.Class).OrderBy(group => group.Key))
            {
                RowTitle(roster, group.Key == "Magic-User" ? "Magic-users" : group.Key + "s");
                foreach (var hire in group)
                {
                    RosterButton(roster, hire);
                    var attached = members.Where(candidate => candidate.EmployerId == hire.Person.Id).ToArray();
                    if (attached.Length == 0) continue;
                    var retainers = Indented(roster);
                    Note(retainers, "Retainers");
                    foreach (var retainer in attached) RosterButton(retainers, retainer);
                }
            }

            var separateRetainers = members.Where(hire => Retainers.IsRetainer(hire.Person) &&
                !members.Any(member => member.Person.Id == hire.EmployerId)).ToArray();
            if (separateRetainers.Length == 0) continue;
            RowTitle(roster, "Retainers");
            foreach (var retainer in separateRetainers)
            {
                RosterButton(roster, retainer);
                if (retainer.EmployerId is { } employer) Note(roster, $"Retained by {NameOf(employer)}");
            }
        }

        if (examinedPerson is { } examined && dialogue == null)
        {
            var hire = view.Roster.First(member => member.Person.Id == examined.Id);
            DrawCharacter(hire.Person, hire);
        }
    }

    private void RosterSection(Control roster, string title)
    {
        Gap(roster, 4);
        roster.AddChild(Text(title, 24, Gold, true));
        roster.AddChild(new HSeparator());
    }

    private void RosterButton(Control roster, HireView hire)
    {
        var button = ButtonFor(roster, DisplayName(hire.Person), () => Change(() => examinedPerson = hire.Person),
            examinedPerson?.Id == hire.Person.Id);
        if (hire.Volunteer || Retainers.IsRetainer(hire.Person) || hire.Person.PortraitIndex != null)
            SetPortraitIcon(button, hire.Person);
    }

    private static VBoxContainer Indented(Control parent)
    {
        var indent = new MarginContainer();
        Insets(indent, 16, 0, 0, 0);
        parent.AddChild(indent);
        var column = Column(4);
        indent.AddChild(column);
        return column;
    }

    private void DrawCharacter(Adventurer person, HireView? hire = null, LibraryEntry? departure = null,
        MemorialEntry? memorial = null, ApplicantView? applicant = null)
    {
        string name = DisplayName(person);
        Clear(center);
        Surface(center, Paper, false);
        var margin = new MarginContainer();
        Insets(margin, 24, 20, 24, 18);
        Full(center, margin);
        var sheet = Column(8);
        margin.AddChild(sheet);
        var header = Column(6);
        sheet.AddChild(header);
        DrawCharacterHeader(header, name, person, hire, departure, memorial);

        var overview = new HBoxContainer();
        overview.AddThemeConstantOverride("separation", 16);
        sheet.AddChild(overview);
        var attributes = Column(6);
        overview.AddChild(attributes);
        DrawCharacterAttributes(attributes, person);
        if (person.Role != FormationRole.Support)
        {
            var saves = Column(6);
            overview.AddChild(saves);
            DrawCharacterSaves(saves, person);
        }
        var condition = Column(1);
        overview.AddChild(condition);
        DrawCharacterCondition(condition, person, hire, memorial, applicant);

        var detailsScroll = new ScrollContainer
        {
            Name = "CharacterDetails",
            CustomMinimumSize = new Vector2(216, 0),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        sheet.AddChild(detailsScroll);
        var details = ScrollBody(detailsScroll, 6);
        var traits = applicant?.Personality ?? hire?.Personality ??
            view.Roster.FirstOrDefault(member => member.Person.Id == person.Id)?.Personality;
        if (traits is { } known && known != Personality.None) DrawTraits(details, known);
        if (hire != null) DrawSpellStatus(details, hire, hire.Spells, paper: true);
        DrawCharacterEquipment(details, person, memorial);
        if (applicant != null) Note(details, OfferPay(applicant.StandardOffer), true);
        if (hire != null)
        {
            Note(details, hire.Volunteer ? $"{hire.Experience} XP · {Introduction.Terms}" :
                $"{hire.Experience} XP · {hire.AgreedTerms} terms · {MoneyText.FromSechser(hire.WagesPaid)} paid in wages", true);
            DrawRetainerDetails(details, hire);
        }
        if (hire == null && person.Spellbook.Length > 0)
            Note(details, $"Spellbook · {string.Join(", ", person.Spellbook.Select(tag => Words(tag)))}", true);
        foreach (var skill in person.SkillIncreases) Note(details, $"{Words(skill.Key)} +{skill.Value}", true);
        DrawCharacterPortrait(person, faded: memorial != null);
    }

    private void DrawSpellStatus(Control details, HireView hire, ImmutableArray<SpellView> spells, bool paper)
    {
        bool here = hire.Status == Whereabouts.InTown;
        if (hire.Blessing is { } gift)
        {
            string kind = gift switch { "Healing" => "Active gift", "Protection" => "Passive gift", _ => "Gift" };
            RowTitle(details, $"{kind} · {gift}", paper);
            if (here && hire.PrayerLocked == true) Note(details, "Prayer blocked until dawn.", paper);
        }
        if (here && hire.BlessPoints is int points && (points > 0 || hire.Blessing != null))
            Note(details, $"Bless · {points} {(points == 1 ? "point" : "points")} left", paper);
        if (here && paper && hire.HolyWater is { } ritual)
            Note(details, ritual.VialBlessedTick is int tick ? $"Holy water · Vial blessed {Date(tick)}"
                : $"Holy water · {ritual.BasinCastings} basin castings", paper);
        if (here && paper)
        {
            foreach (var job in hire.Identifications.Where(job => job.End == null))
            {
                var item = view.Stock.FirstOrDefault(i => i.Id == job.Item)?.Name ??
                    view.OtherRecoveredProperty.FirstOrDefault(i => i.Id == job.Item)?.Name ?? "a returned item";
                RowTitle(details, "Identify", paper);
                Note(details, $"Examining {item} since {Date(job.Start)}", paper);
            }
        }

        if (spells.IsEmpty)
        {
            if (!hire.Spells.IsEmpty) Note(details, "Casting preview unavailable.", paper);
            return;
        }
        RowTitle(details, hire.Blessing == null ? $"Spellbook · {spells.Length} known" : "Miracles", paper);
        if (!here) Note(details, "Awaiting a report.", paper);
        foreach (var spell in spells)
        {
            var row = Column(1);
            details.AddChild(row);
            string tier = spell.Tier > 0 ? $" · Tier {spell.Tier}" : "";
            row.AddChild(Text(spell.Name + tier, 18, paper ? Ink : Cream, true));
            if (!here || spell.PreparedCopies is not int copies)
            {
                Note(row, spell.Context, paper);
                continue;
            }
            string preparation = copies == 0 ? "Not prepared" : $"{copies} prepared";
            if (copies > 0 && spell.BlockedReason == null) preparation += " · Ready";
            Note(row, spell.Context + (paper ? "\n" : " · ") + preparation, paper);
            if (spell.BlockedReason is { } reason && reason != "Not prepared." &&
                !(hire.PrayerLocked == true && reason == "Prayer blocked until dawn."))
                Note(row, reason, paper);
        }
    }

    private void DrawTraits(Control details, Personality traits)
    {
        RowTitle(details, "Traits", true);
        foreach (var trait in System.Enum.GetValues<Personality>())
        {
            if ((traits & trait) == 0) continue;
            var entry = Column(1);
            details.AddChild(entry);
            string title = trait == Personality.AfraidOfTheDark ? "Afraid of the Dark" : Words(trait);
            entry.AddChild(Text(title, 18, Ink, true));
            if (TraitEffect(trait) is { } effect) Note(entry, effect, true);
        }
        details.AddChild(new HSeparator());
    }

    // Describe inclinations from content/traits/quirks.json without revealing encounter details.
    private static string? TraitEffect(Personality trait) => trait switch
    {
        Personality.Curious => "Likes to inspect finds and search again.",
        Personality.Loyal => "Tries to free companions and recover their journals.",
        Personality.Greedy => "Is keen to take valuables, even at a risk.",
        Personality.Timid => "Prefers to back away from danger.",
        Personality.Resolute => "Prefers to stand firm.",
        Personality.Zoophobia => "Tends to give animals a wide berth.",
        Personality.NightOwl => "At night, favours pressing on and searching again.",
        Personality.Photomania => "In the light, favours staying to investigate.",
        Personality.AfraidOfTheDark => "In darkness, prefers to turn back or head home.",
        Personality.DawnChaser => "In the morning, favours searching and pressing on.",
        Personality.AnimalFriend => "Tries to coax animals with food.",
        Personality.GraveDread => "Tends to retreat from the walking dead.",
        Personality.Strongarm => "Favours forcing hinges and catches.",
        Personality.LightTouch => "Prefers to pick locks when possible.",
        Personality.Rummager => "Likes to open things and search thoroughly.",
        Personality.LightPacker => "Prefers to leave finds behind.",
        Personality.Peacemaker => "Tries to talk things over or give way.",
        Personality.Pugnacious => "Favours a fight over giving way.",
        Personality.Generous => "Readily shares food and drink.",
        Personality.Gregarious => "Likes to strike up a conversation or join a song.",
        Personality.Taciturn => "Prefers to pass by without talking.",
        Personality.Superstitious => "Favours trying holy water or leaving things alone.",
        Personality.SureFooted => "Readily attempts climbs and crossings.",
        Personality.Vertigo => "Prefers ropes and hoists at heights.",
        Personality.Hasty => "Favours cutting things loose and casting spells early.",
        Personality.Thrifty => "Prefers to undo fastenings and save spells for later.",
        Personality.Methodical => "Likes to study the masonry and plan each step.",
        Personality.ShieldHugger => "Favours raising shields or taking cover.",
        _ => null
    };

    private void DrawCharacterPortrait(Adventurer person, bool faded)
    {
        if (SpriteTexture(PortraitFor(person)) is not { } portrait) return;

        // Anchor the portrait to the pane so the text layout does not move or resize it.
        center.ClipContents = false;
        var profile = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Full(center, profile);
        profile.OffsetLeft = 242;
        profile.OffsetTop = 159;
        var image = DisplayTexture(portrait);
        image.ZIndex = CharacterPortraitLayer;
        if (faded) image.Modulate = new Color(1f, 1f, 1f, 0.30f);
        AnchorBetween(profile, image, 0f, 0.16f, 0f, 1f);
        image.OffsetLeft = 16;
        float aspect = portrait.GetWidth() / (float)portrait.GetHeight();
        void FitPortraitWidth() => image.OffsetRight = image.OffsetLeft + profile.Size.Y *
            (image.AnchorBottom - image.AnchorTop) * aspect;
        profile.Resized += FitPortraitWidth;
        FitPortraitWidth();
    }

    private void DrawCharacterCondition(Control summary, Adventurer person, HireView? hire,
        MemorialEntry? memorial, ApplicantView? applicant)
    {
        RowTitle(summary, $"{HireRole(person)} · Level {person.Level}", true);
        if (Retainers.IsMercenary(person))
        {
            Note(summary, "Fixed level", true);
            Note(summary, $"Weapon skill {person.WeaponSkill} · Ballistic skill {person.BallisticSkill}", true);
        }
        if (hire != null)
            Note(summary, Words(hire.Status), true);
        if ((hire?.Condition ?? applicant?.StartingCondition) is { } health)
        {
            Note(summary, $"Wounds · {health.Wounds}/{health.MaxWounds}", true);
            Note(summary, $"Stamina · {health.Stamina}/{health.MaxStamina}", true);
        }
        if (memorial != null)
        {
            Note(summary, $"Max wounds · {memorial.MaxWounds}", true);
            Note(summary, $"Max stamina · {memorial.MaxStamina}", true);
        }
    }

    private void DrawCharacterHeader(Control sheet, string name, Adventurer person, HireView? hire,
        LibraryEntry? departure, MemorialEntry? memorial)
    {
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 14);
        sheet.AddChild(actions);
        var close = ButtonFor(actions, "‹  Close", () => Change(CloseSheet), paper: true);
        close.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var summary = new HBoxContainer();
        summary.AddThemeConstantOverride("separation", 14);
        sheet.AddChild(summary);
        var title = Text(name, 30, Ink, true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        summary.AddChild(title);
        var memorialDetails = Column(1);
        summary.AddChild(memorialDetails);

        if (memorial != null && departure != null)
        {
            string prefix = memorial.IdentifiedLater ? "Identified · " : "";
            string location = view.Destinations.FirstOrDefault(d => d.Id == departure.Destination)?.DungeonKnowledge?
                .Rooms.FirstOrDefault(r => r.Id == memorial.EvidenceLocation)?.Name ?? Words(memorial.EvidenceLocation);
            RowTitle(memorialDetails, "In memoriam", true);
            Note(memorialDetails, $"{prefix}{Date(memorial.EvidenceTick)} · {location}", true);
            var accountButton = ButtonFor(actions, "Read expedition account", () => Change(() => readingMemorialAccount = true),
                paper: true, emphasized: true);
            accountButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }
        else if (hire != null && view.Personas.FirstOrDefault(p => p.MemberId == person.Id) is { } resident)
        {
            memorialDetails.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            DrawConversationActions(actions, memorialDetails, resident);
        }
        else if (reviewCast && hire?.Status == Whereabouts.InTown && FixturePersona(person) is { } persona)
        {
            var talk = ButtonFor(actions, $"Talk to {persona.Name.Split(' ')[0]}", () => OpenDialogue(persona),
                paper: true, emphasized: true);
            talk.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }
        if (actions.GetChildCount() == 1) actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        sheet.AddChild(new HSeparator());
    }

    private void DrawCharacterAttributes(Control details, Adventurer person)
    {
        RowTitle(details, "Attributes", true);
        var attributes = StatGrid(details);
        var scores = person.Abilities;
        Stat(attributes, "Strength", scores.Strength, AbilityScores.Modifier(scores.Strength));
        Stat(attributes, "Intelligence", scores.Intelligence, AbilityScores.Modifier(scores.Intelligence));
        Stat(attributes, "Willpower", scores.Willpower, AbilityScores.Modifier(scores.Willpower));
        Stat(attributes, "Agility", scores.Agility, AbilityScores.Modifier(scores.Agility));
        Stat(attributes, "Toughness", scores.Toughness, AbilityScores.Modifier(scores.Toughness));
        Stat(attributes, "Leadership", scores.Leadership, AbilityScores.Modifier(scores.Leadership));
    }

    private void DrawCharacterSaves(Control details, Adventurer person)
    {
        RowTitle(details, "Saving throws", true);
        var saves = StatGrid(details);
        saves.TooltipText = "Adjusted target, with the roll modifier in parentheses.";
        var targets = person.SavingThrows;
        int will = person.WillpowerModifier + person.RelationshipBonus;
        int intellect = person.IntelligenceModifier + person.RelationshipBonus;
        Stat(saves, "Paralyse", targets.Paralyse, will);
        Stat(saves, "Poison", targets.Poison, will);
        Stat(saves, "Breath", targets.Breath, will);
        Stat(saves, "Device", targets.Device, intellect);
        Stat(saves, "Magic", targets.Magic, intellect);
    }

    private void DrawCharacterEquipment(Control sheet, Adventurer person, MemorialEntry? memorial)
    {
        if (memorial is { Equipment: var equipment })
        {
            RowTitle(sheet, equipment.RecordedAtDeath ? "Equipment at death" : "Last recorded equipment", true);
            if (equipment.Equipped.IsEmpty && equipment.Carried.IsEmpty)
                Note(sheet, "No equipment recorded.", true);
            if (!equipment.Equipped.IsEmpty)
            {
                Note(sheet, "Equipped", true);
                foreach (var item in equipment.Equipped) EquipmentRow(sheet, item.Id, item.Name);
            }
            if (!equipment.Carried.IsEmpty)
            {
                Note(sheet, "Carried", true);
                foreach (var item in equipment.Carried) EquipmentRow(sheet, item.ArtKey, item.Name);
            }
        }
        else
        {
            RowTitle(sheet, "Equipment", true);
            if (person.Equipped.IsEmpty) Note(sheet, "No personal equipment recorded.", true);
            foreach (var item in person.Equipped) EquipmentRow(sheet, item.Id, item.Name);
        }
    }

    private void DrawRetainerDetails(Control sheet, HireView hire)
    {
        if (hire.RetainerAllowance is int allowance)
        {
            int occupied = view.Roster.Count(retainer =>
                retainer.EmployerId == hire.Person.Id && retainer.Status != Whereabouts.ConfirmedDead);
            Note(sheet, $"Retainer places · {occupied}/{allowance} filled", true);
            return;
        }

        if (hire.EmployerId is { } current) Note(sheet, $"Retained by {NameOf(current)}", true);
        if (hire.Status != Whereabouts.InTown) return;
        var assignments = view.Roster.Where(employer => employer.RetainerAllowance > 0 && employer.Person.Id != hire.EmployerId)
            .Select(employer => new AssignRetainer(view.Time.Tick, hire.Person.Id, employer.Person.Id))
            .Where(assignment => session.Validate(assignment) == null).ToArray();
        if (assignments.Length == 0) return;
        RowTitle(sheet, "Assign retainer", true);
        foreach (var assignment in assignments)
        {
            var employer = view.Roster.First(h => h.Person.Id == assignment.EmployerId).Person;
            var button = ButtonFor(sheet, $"{DisplayName(employer)} · {HireRole(employer)}",
                async () => await Submit(assignment), paper: true);
            SetPortraitIcon(button, employer);
        }
    }

    private static GridContainer StatGrid(Control parent)
    {
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 1);
        parent.AddChild(grid);
        return grid;
    }

    private void Stat(GridContainer grid, string label, int value, int modifier)
    {
        var text = Text(label, 16, SoftInk);
        text.AutowrapMode = TextServer.AutowrapMode.Off;
        text.CustomMinimumSize = new Vector2(98, 0);
        grid.AddChild(text);
        var amount = Text(value.ToString(), 16, Ink, align: HorizontalAlignment.Right);
        amount.CustomMinimumSize = new Vector2(fonts.Body.GetStringSize("00", fontSize: 16).X, 0);
        amount.AutowrapMode = TextServer.AutowrapMode.Off;
        grid.AddChild(amount);
        var adjustment = new HBoxContainer();
        adjustment.AddThemeConstantOverride("separation", 0);
        grid.AddChild(adjustment);
        foreach (var (glyph, width) in new (string, int)[]
        {
            ("(", 0), (modifier < 0 ? "−" : "+", 12), (Mathf.Abs(modifier).ToString(), 10), (")", 0)
        })
        {
            var part = Text(glyph, 16, Ink, align: HorizontalAlignment.Center);
            part.AutowrapMode = TextServer.AutowrapMode.Off;
            part.CustomMinimumSize = new Vector2(width, 0);
            adjustment.AddChild(part);
        }
    }

    private void EquipmentRow(Control parent, string key, string name)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 9);
        parent.AddChild(row);
        row.AddChild(ItemIcon(key, 64));
        var label = Text(name, 16, SoftInk);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(label);
    }
}
