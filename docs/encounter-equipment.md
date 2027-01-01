# Encounter equipment review

Reviewed against the December quarry branch and the 225-item Vogelfrei catalogue. This is a referee index. The party sees only witnessed cues. The reviewer used the encounter-item-uses production batches directly, with a second sweep of the full list. No calibration answers were written into the skill.

The table lists implemented decisions. A slash means alternatives on one ticket. COMBO requires distinct objects. Keep equipment unless marked spent or explicitly consumed by an effect. Spent supplies leave on attempt, including failures. Lamp oil spent on the bolt cannot fuel a lamp. A round runs without advancing light, rest or wandering. A turn advances all three, even on failure. Trained checks take the same time unless a shortcut is shown. Exposure and collection remain separate. The referee notes also list rejected attempts and possible spell uses. Those notes do not grant actions.

Every contact was checked for oil, holy water and magic. A splash cannot reveal hidden contents, loosen a stone joint, stop falling rock or buy trust. Spilled oil alone is not fire. Solid lard works as bait or contact grease. Charging a second ignition source and tracking a burning room would need fire rules. Unlisted splashes do not consume supplies. Light is illumination only. Detect Magic cannot reveal a mundane secret, Dispel Magic needs a removable effect and Enlarge targets whole objects or people.

Pack a reusable lantern and lamp oil separately. Lighting or refilling spends one flask for 24 exploration turns or two watches beneath Sterzing. The small site's stuck door and the sheltered cache beneath Sterzing each take one unopened flask to lubricate. The Counting Room lock also accepts soap or lard. If lighting uses the last flask, only those substitutes remain for the lock. A lantern job needs a burning lantern. Using it during the same charge costs no extra flask.

## Expedition magic and skills · issue 17

The [Wizard table](https://expendableretainer.github.io/vogelfrei/Character/Classes/Magic-User/Careers/Wizard/index.md) and [preparation rules](https://expendableretainer.github.io/vogelfrei/Character/Classes/Magic-User/Special%20Rules/Spells/index.md) govern capacity. A rested Magic-User with their book studies through the morning in town. An uninterrupted study replaces the loadout. Dawn away from town preserves unused copies. Each eligible tier draws uniformly from distinct supported entries in that book, with replacement. Level 1 has one first-tier slot. Level 2 gains a second. Levels 3 and 4 add one second-tier slot each. Fly can fill a tier-three slot. Water Breathing and Dispel Magic stay out of automatic study until a viable situation exists. Identify enters the draw only for a funded town examination. An empty tier stays empty.

Expedition decisions name the spell spent or Save. Each cast consumes one copy immediately, including unsuccessful Sleep. Other prepared copies remain available, including copies of the same spell. A caster must be mobile, able to fight and carrying at most two personal load points. The game assumes a free hand and speech for these actions. Each combatant makes at most one spell decision per round after melee. An ambush prevents a first-round response. Earlier damage prevents casting that round and leaves the slot intact, following the game's spell phase. Equipment, class and the number of copies grant eligibility without adding tickets. Relative danger, the cost of the available alternatives and the current light supply inform use. Only the returning witnesses or their recovered account bring word of a cast to town.

Spell | Implemented use | Time and cost
---|---|---
[Light](https://expendableretainer.github.io/vogelfrei/Character/Classes/Magic-User/Spells/Level%201/Light/index.md) | In both quarries and the Wiesen Icehouse, carry the light on an object. Keep an active source. When it runs out, try a lantern with oil first, then prepared copies before spending torches. Count reserve copies from eligible casters in the moving group. Recalculate after injury, separation or changes of load. | One round. Three exploration turns per caster level, including rests. On casting, move the entire duration from reserve to active light. No ignition or blinding.
[Knock](https://expendableretainer.github.io/vogelfrei/Character/Classes/Magic-User/Spells/Level%202/Knock/index.md) | The stuck door in the small site, cupboard VII, the false bottom of the painted chest, the stopped ledger drawer, the strongbox bolt, the crystal cabinet and the Wiesen fastenings listed below. Attempt only after contact. Opening exposes the same contents as ordinary success. Collection remains separate. | One round. One fastening per cast, without a tool, noise check or lubricant. The opened state persists. A cheap reliable alternative gives a reason to save the slot.
[Sleep](https://expendableretainer.github.io/vogelfrei/Character/Classes/Magic-User/Spells/Level%201/Sleep/index.md) | Available in combat against living opponents, including the bay dog, vixen, yard dogs, wolf and both Wiesen guards. The party can pass and can take the pay while the dog sleeps. Suppress permanent clearance, death flags and victory awards for the bypass. The dead, funeral bearers, stone household, animated porter and living statues are immune. | Spell phase after closing, including in the dark. Roll 2d8 total Hit Dice against one homogeneous group of up to 4 HD each. Excess capacity is lost. Sleep lasts d4 turns. Retain surviving wounds and restore eligibility on waking. No separate wake action.
Magic Missile | An illuminated surviving opponent in combat. Armour or a magical defence makes ordinary attacks less useful. | Spell phase, 1d3 per caster level. The usual hit pool absorbs damage.
Feather Fall | Prevent the laundry fall impact, including a fall by the caster. The threatened impact strongly favours intervening. | Instant reaction before damage. No recovery of goods.

The following pointcrawl actions spend one prepared copy after the caster and sight checks. Choose an action once regardless of how many casters could supply it. The listed result ends the intervention. Failed checks spend the copy. The last lit turn counts.

Action | Time | Requires | Result
---|---|---|---
`ktt-ledger-drawer-stage/read-pay-desk` | round | Comprehend Languages, light | Read the Latin stop instructions and open the drawer. Expose both parcels.
`ktt-drying-frame-stage/climb-wall-to-frame` | round | Spider Climb, light | Secure the washing from the wall. Expose the edging and brooches.
`wiesen-beam-stage/wiesen-enlarge-board` | 1t | Enlarge, light, rope not ready | Lengthen the whole loose board and pin the beam.
`ktt-guest-chair-stage/unloop-unseen` | round | Invisibility, light, sleight-of-hand +2 | Expose the hall gifts on success. A rasping ribbon gives away the attempt on failure.
`ktt-loose-dogs/web-the-trace` | round | Web, light | Pass while the trace holds. No victory.
`ktt-retrieve-laundry/fly-to-laundry` | round | Fly, light, frame dropped | Reach the rubble and expose the same edging and brooches.
`ktt-demo-refit-choice/still-the-figure` | round | Dispel Magic, light, fitting removed | Record the unsuccessful attempt once. The movement continues. Requires a fixture copy.

For new pointcrawl content, set `knock_opens` on a stage to the ID of an option with the desired opening result. Use `stage/option` when the opposite side of the same door supplies that result. The result must set a flag, may expose goods or witness a cue and cannot chain another stage. Knock omits the mundane method's report. Set `sleep_immune` on supernatural opponents. Existing saves retain the original adventure data, so older stage and opponent IDs also work. A ward doorway already open to travel, a fixed grille, a load limit, the winch, cords, straps and the freight hoist offer no lock to open. Household admission is a social obstacle.

### Skill audit

The [common skills](https://expendableretainer.github.io/vogelfrei/Adventuring/Skills/index.md) modify execution. Search rolls once per mobile searcher in both quarries. The best eligible member makes the single check for Architecture, Climb, Tinkering, Doors or Sleight of Hand. Retain each authored class, tool and light requirement, time, special natural-six outcome and failure cost. A rank adds one chance in six. The ordinary cupboard catch uses Doors with Strength at the original 4 in 6 base. Wiesen's vent uses 3 in 6. The small site's initial bash uses Doors to improve surprise up to 5 in 6. The spare cuff uses Tinkering and the watched gifts use Sleight of Hand at the original 3 in 6 base. The eased bolt keeps its +2. The sheltered post, usable rope and matching token provide their keyed reliable alternatives. Device and Magic saves stay with the exposed character.

No keyed encounter here requires translating an unknown tongue, tracking a hidden trail, foraging or initiating a surprise attack from concealment. Consequently Languages, Bushcraft, Stealth and Sneak Attack grant no generic bonus to talk, observation, attack or a device save. A damaged door and a stone slab are different problems. A crowbar's quick opening applies only where authored.

### Deferred applications

- Spider Climb and Fly could help recover the rack. Free hands, load, descent and return within the duration need separate movement and retrieval outcomes. Floating Disc needs expiry, cargo placement and repacking during flight. Enlarge and its reverse require whole-target size, mass and fit.
- Detect Magic, Identify and Dispel Magic require a visible suspect object, town identification or a removable effect respectively. There is no identified dispellable ward on the strongbox. Comprehend Languages lacks an unknown text or utterance in these actions.
- Charm Person, Faerie Fire, Shield, Invisibility, Web and Water Breathing still need target, reaction, duration, area or hazard rules in their respective encounters. Hold Portal is outside the current research list. Reversed spells need their own preparation. Cleric magic is separate work.
- The current combat packs use whole Hit Dice and identical opponents within a group. Mixed groups, fractional Hit Dice, individual waking within a rank and deliberate attacks on sleepers need separate target state. The spell phase uses the game's direct Sleep ruling. Opponent magic saves are absent from this combat model.

## Old Quarry decisions

Stage and action | Time | Kit and check | Result and failure
---|---|---|---
`ktt-sift-bath-silt-stage/search` | 1t | search | set-flag ktt-silt-exposed, expose ktt-horses-basin-silt / account or no change
`ktt-sift-bath-silt-stage/wash-through-sack` | 2t | COMBO cooking-pots + sack, light | set-flag ktt-silt-exposed, expose ktt-horses-basin-silt
`ktt-reserve-cache-stage/search` | 1t | search | set-flag ktt-reserve-exposed, expose ktt-reserve-outer / account or no change
`ktt-reserve-cache-stage/lever-slab` | 1t | crowbar / pick / horsemans-pick / silver-horsemans-pick, strength, light | set-flag ktt-reserve-exposed, expose ktt-reserve-outer / account or no change
`ktt-fox-yields/pass` | round | hands, speech or local situation | set-flag ktt-fox-room-cleared
`ktt-fox-aisle-stage/give-room` | 1t | hands, speech or local situation | set-flag ktt-fox-room-cleared
`ktt-fox-aisle-stage/approach-den` | round | hands, speech or local situation | ktt-fox-fight-stage
`ktt-fox-aisle-stage/turn-back` | round | hands, speech or local situation | avoid-passage ktt-e04
`ktt-fox-aisle-stage/toss-bait` | round | rations / rations-iron-day / lard (spent), light | set-flag ktt-fox-feeding
`ktt-fox-aisle-stage/offer-wrapped-arm` | round | clothing-normal / clothing-winter-travel / clothing-poor / clothing-extravagant / bedroll / tent-personal / tent-regular / tent-grand / tent-pavilion / buff-coat / mail-shirt / padded-doublet (packed), combat ktt-fox, light | set-flag ktt-den-cleared, set-flag ktt-fox-room-cleared / local-withdraw ktt-fox-withdraw
`ktt-fox-aisle-stage/try-holy-water` | round | holy-water (spent), light | ktt-fox-fight-stage
`ktt-den-choice/give-room` | 1t | hands, speech or local situation | set-flag ktt-fox-room-cleared
`ktt-den-choice/approach-den` | round | hands, speech or local situation | ktt-fox-fight-stage
`ktt-den-choice/inspect-den-from-cover` | 1t | mirror-glass / mirror-steel / mirror-silver, light | set-flag ktt-den-inspected
`ktt-fox-fight-stage/fight` | round | combat ktt-fox | set-flag ktt-den-cleared, set-flag ktt-fox-room-cleared / local-withdraw ktt-fox-withdraw
`ktt-elbow-sweep/duck` | round | device | account or no change / damage ktt-demo-sweep, withdraw ktt-demo-knocked-clear
`ktt-demo-open-choice/leave-bound` | round | hands, speech or local situation | account or no change
`ktt-demo-open-choice/open-from-post` | 1t | hands, speech or local situation | set-flag ktt-demo-open, expose ktt-demo-silver-cuff, take ktt-demo-silver-cuff
`ktt-demo-open-choice/open-in-sweep` | 1t | device | set-flag ktt-demo-open, expose ktt-demo-silver-cuff, take ktt-demo-silver-cuff / set-flag ktt-demo-open, expose ktt-demo-silver-cuff, take ktt-demo-silver-cuff, damage ktt-demo-sweep, withdraw ktt-demo-knocked-clear
`ktt-demo-open-choice/open-fitted-blank` | 1t | hands, speech or local situation | set-flag ktt-demo-open, clear-flag ktt-demo-blank-in-place, expose ktt-demo-blank, take ktt-demo-blank
`ktt-demo-refit-choice/leave-open` | round | hands, speech or local situation | account or no change
`ktt-demo-refit-choice/refasten-original` | 1t | ktt-demo-silver-cuff | restore ktt-demo-silver-cuff, clear-flag ktt-demo-open
`ktt-demo-refit-choice/fit-blank-from-hook` | 1t | ktt-demo-blank, Specialist, tinkering +2 | bind ktt-demo-blank, clear-flag ktt-demo-open, set-flag ktt-demo-blank-in-place / place-loose ktt-demo-blank
`ktt-demo-refit-choice/fit-carried-blank` | 1t | ktt-demo-blank, Specialist, tinkering +2 | bind ktt-demo-blank, clear-flag ktt-demo-open, set-flag ktt-demo-blank-in-place / place-loose ktt-demo-blank
`ktt-demo-refit-choice/test-holy-water` | 1t | holy-water (spent), light | set-flag ktt-demo-water-tried
`ktt-porter-release-choice/leave-bound` | round | hands, speech or local situation | account or no change
`ktt-porter-release-choice/release` | 1t | hands, speech or local situation | set-flag ktt-porter-unbound, expose ktt-porter-belt, take ktt-porter-belt
`ktt-porter-release-choice/strike-the-clasp` | round | combat ktt-bale-carrier | set-flag ktt-porter-unbound, set-flag ktt-porter-broken, clear-flag ktt-porter-hostile, expose ktt-porter-belt / set-flag ktt-porter-hostile, withdraw ktt-strike-the-clasp-lost
`ktt-porter-delivered/haul` | 1t | ktt-porter-sack | deliver-load ktt-porter-sack
`ktt-blind-embrace/within-reach` | round | hands, speech or local situation | embrace ktt-embrace
`ktt-embrace-stage/cross` | round | hands, speech or local situation | embrace ktt-embrace
`ktt-embrace-stage/bypass` | round | hands, speech or local situation | avoid-passage ktt-e06
`ktt-embrace-stage/offer-decoy` | 1t | sack / stuffed-coat | stage-decoy soft-decoy, embrace ktt-embrace
`ktt-ossuary-survey/survey` | 1t | hands, speech or local situation | set-flag ktt-ossuary-surveyed
`ktt-take-tray/take-tray` | 1t | hands, speech or local situation | expose ktt-scullery-service-tray, take ktt-scullery-service-tray, set-flag ktt-tray-taken
`ktt-take-tray/leave-tray` | round | hands, speech or local situation | account or no change
`ktt-take-cup-a/take-cup` | 1t | hands, speech or local situation | expose ktt-scullery-cup-a, take ktt-scullery-cup-a, set-flag ktt-cup-a-taken
`ktt-take-cup-a/leave-cup` | round | hands, speech or local situation | account or no change
`ktt-take-cup-b/take-cup` | 1t | hands, speech or local situation | expose ktt-scullery-cup-b, take ktt-scullery-cup-b, set-flag ktt-cup-b-taken
`ktt-take-cup-b/leave-cup` | round | hands, speech or local situation | account or no change
`ktt-hatch-watch/watch-station` | round | hands, speech or local situation | leave-observer ktt-carving-hatch
`ktt-ask-cover/show-cover` | 1t | ktt-scullery-service-tray | set-flag ktt-cover
`ktt-ask-cover/give-reply` | 1t | ktt-service-reply-cue | set-flag ktt-cover
`ktt-ask-cover/improvise` | 1t | leadership | set-flag ktt-cover / avoid-passage ktt-e21
`ktt-ask-cover/back-away` | round | hands, speech or local situation | avoid-passage ktt-e21
`ktt-ask-cover/offer-musician-service` | 1t | instrument, leadership, light | set-flag ktt-cover / avoid-passage ktt-e21
`ktt-ask-cover/attack-household` | round | combat ktt-diners | set-flag ktt-cover / withdraw ktt-attack-household-lost
`ktt-ask-cover/pass-empty-places` | round | hands, speech or local situation | set-flag ktt-cover
`ktt-give-order/answer-order` | round | magic | account or no change / capture-and-stay cup
`ktt-replace-cup/repair-wax` | 1t | wax | consume-supply wax, set-flag ktt-cup-sound
`ktt-replace-cup/replace-a` | 1t | ktt-scullery-cup-a | bind ktt-scullery-cup-a, set-flag ktt-cup-sound
`ktt-replace-cup/replace-b` | 1t | ktt-scullery-cup-b | bind ktt-scullery-cup-b, set-flag ktt-cup-sound
`ktt-replace-cup/sound-vessel-in-place` | round | hands, speech or local situation | ktt-divert-order
`ktt-replace-cup/seal-with-candle-wax` | 1t | candle (spent), light | set-flag ktt-cup-sound
`ktt-divert-order/divert` | 1t | leadership | set-flag ktt-diversion / ktt-fill-cup
`ktt-divert-order/play-diversion` | 1t | instrument, leadership, light | set-flag ktt-diversion / ktt-fill-cup
`ktt-fill-cup/fill-and-exit` | 1t | hands, speech or local situation | release-captive cup
`ktt-fill-cup/fill` | 1t | hands, speech or local situation | release-and-stay cup
`ktt-fresh-order/answer-fresh-order` | round | magic | withdraw ktt-fresh-order-return / capture cup
`ktt-hear-marcella/listen` | round | hands, speech or local situation | account or no change
`ktt-wandering-skeleton/fight` | round | combat ktt-skeleton | account or no change / withdraw ktt-wandering-skeleton-withdraw
`ktt-stair-riser-stage/search` | 1t | search | set-flag ktt-stair-riser-opened, expose ktt-chalk-stakes, expose ktt-chalk-pennies / account or no change
`ktt-stair-riser-stage/lever-and-prop-tread` | 1t | COMBO crowbar / pick / horsemans-pick / silver-horsemans-pick + spike-wooden / spike-iron / belaying-pin, light | set-flag ktt-stair-riser-opened, expose ktt-chalk-stakes, expose ktt-chalk-pennies
`ktt-dog-collar-stage/lift-panel` | 1t | hands, speech or local situation | set-flag ktt-dog-collar-opened, expose ktt-dog-bells, expose ktt-dog-tags
`ktt-dog-collar-stage/prise-panel-edge` | round | crowbar / pick / horsemans-pick / silver-horsemans-pick, light | set-flag ktt-dog-collar-opened, expose ktt-dog-bells, expose ktt-dog-tags
`ktt-numbered-cupboard-stage/match-token` | 1t | hands, speech or local situation | set-flag ktt-numbered-cupboard-opened, expose ktt-cloakroom-fittings, expose ktt-ivory-combs
`ktt-numbered-cupboard-stage/force-catch` | 1t | one round with crowbar / pick / horsemans-pick / silver-horsemans-pick, doors +3 and Strength | set-flag ktt-numbered-cupboard-opened, expose ktt-cloakroom-fittings, expose ktt-ivory-combs / account or no change
`ktt-dry-niche-stage/search` | 1t | search | set-flag ktt-dry-niche-opened, expose ktt-travellers-buckles, expose ktt-chest-money / account or no change
`ktt-dry-niche-stage/work-foot-catch` | round | specialists-tools, Specialist, tinkering, light | set-flag ktt-dry-niche-opened, expose ktt-travellers-buckles, expose ktt-chest-money / account or no change
`ktt-basin-hook-stage/hook-net` | 1t | bill / silver-bill / halberd / silver-halberd / ranseur / silver-ranseur / military-fork / silver-military-fork / gun-halberd-2h / grappling-hook OR COMBO pole + fishing-gear, light | set-flag ktt-basin-hook-opened, expose ktt-horses-basin-near
`ktt-pool-lime-stage/scrape-lime` | 1t | one round with spike-iron / crowbar / pick / horsemans-pick / silver-horsemans-pick | set-flag ktt-pool-lime-opened, expose ktt-pool-grey-team, expose ktt-pool-wager
`ktt-bench-flue-stage/search` | 1t | search | set-flag ktt-bench-flue-opened, expose ktt-scent-box / account or no change
`ktt-bench-flue-stage/read-service-masonry` | 1t | Specialist, architecture, light | set-flag ktt-bench-flue-opened, expose ktt-scent-box / account or no change
`ktt-laundry-fall/fall` | round | hands, speech or local situation | damage ktt-laundry-fall-impact
`ktt-drying-frame-stage/wind-frame` | 1t | hands, speech or local situation | noise-check ktt-drying-frame-wheel-noise, set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches
`ktt-drying-frame-stage/quick-wind-frame` | round | Specialist, tinkering, light | noise-check ktt-drying-frame-wheel-noise, set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches / noise-check ktt-drying-frame-wheel-noise
`ktt-drying-frame-stage/climb-to-rack` | 2t | climb, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches / account or no change
`ktt-drying-frame-stage/lower-on-rope` | 1t | rope, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches
`ktt-drying-frame-stage/catch-rack` | 1t | pole / fishing-gear / bill / silver-bill / halberd / silver-halberd / ranseur / silver-ranseur / military-fork / silver-military-fork / gun-halberd-2h / grappling-hook, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches
`ktt-drying-frame-stage/rig-hoist` | 1t | block-and-tackle OR COMBO grappling-hook + grappling-hook, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches
`ktt-drying-frame-stage/cut-tensioned-cord` | round | dagger / silver-dagger / hunting-knife / silver-hunting-knife / bollock-dagger / silver-bollock-dagger / poniard / silver-poniard / hatchet / silver-hatchet / sailors-axe / silver-sailors-axe / short-sword / silver-short-sword / sword / silver-sword / broadsword / silver-broadsword / cutlass / silver-cutlass / sabre / silver-sabre / hanger / silver-hanger / messer / silver-messer / tomahawk / silver-tomahawk / backsword / silver-backsword / falchion / silver-falchion, light | set-flag ktt-frame-dropped, noise-check ktt-frame-drop-noise
`ktt-split-cask-stage/loosen-hoop` | 1t | hands, speech or local situation | set-flag ktt-split-cask-opened, expose ktt-freight-cups, expose ktt-freight-lamps
`ktt-split-cask-stage/lever-loose-hoop` | round | crowbar / pick / horsemans-pick / silver-horsemans-pick, light | set-flag ktt-split-cask-opened, expose ktt-freight-cups, expose ktt-freight-lamps
`ktt-ledger-drawer-stage/search` | 1t | search | set-flag ktt-ledger-drawer-opened, expose ktt-cutters-pay, expose ktt-carters-pay / account or no change
`ktt-ledger-drawer-stage/work-handle-stop` | round | specialists-tools, Specialist, tinkering, light | set-flag ktt-ledger-drawer-opened, expose ktt-cutters-pay, expose ktt-carters-pay / account or no change
`ktt-strongbox-stage/pry-hinges` | 1t | strength | set-flag ktt-strongbox-opened, expose ktt-counting-rings, expose ktt-counting-fees / account or no change
`ktt-strongbox-stage/drive-hinge-pins` | 1t | spike-iron, strength, light | noise-check ktt-strongbox-hammering, set-flag ktt-strongbox-opened, expose ktt-counting-rings, expose ktt-counting-fees / noise-check ktt-strongbox-hammering
`ktt-strongbox-stage/pick-front-lock` | 1t | specialists-tools, Specialist, tinkering, light | set-flag ktt-strongbox-opened, expose ktt-counting-rings, expose ktt-counting-fees / account or no change
`ktt-strongbox-stage/split-oak-side` | 3t | hatchet / silver-hatchet / great-axe / silver-great-axe / horsemans-axe / silver-horsemans-axe / sailors-axe / silver-sailors-axe / gun-axe-2h / tomahawk / silver-tomahawk / poleaxe / silver-poleaxe, light | noise-check ktt-strongbox-splitting, set-flag ktt-strongbox-opened, expose ktt-counting-rings, expose ktt-counting-fees
`ktt-strongbox-stage/pick-loosened-lock` | 1t | specialists-tools, Specialist, tinkering, light | set-flag ktt-strongbox-opened, expose ktt-counting-rings, expose ktt-counting-fees / account or no change
`ktt-strongbox-stage/try-holy-water` | round | holy-water (spent), light | account or no change
`ktt-fitters-tools-stage/unfasten-roll` | 1t | hands, speech or local situation | set-flag ktt-fitters-tools-opened, expose ktt-workshop-tools, expose ktt-workshop-inlays
`ktt-fitters-tools-stage/cut-roll-straps` | round | dagger / silver-dagger / hunting-knife / silver-hunting-knife / bollock-dagger / silver-bollock-dagger / poniard / silver-poniard / main-gauche / short-sword / silver-short-sword / messer / silver-messer / cutlass / silver-cutlass / hanger / silver-hanger, light | set-flag ktt-fitters-tools-opened, expose ktt-workshop-tools, expose ktt-workshop-inlays
`ktt-spare-harness-stage/unpick-harness` | 1t | hands, speech or local situation | set-flag ktt-spare-harness-opened, expose ktt-harness-links, expose ktt-harness-discs
`ktt-spare-harness-stage/cut-harness-stitches` | round | dagger / silver-dagger / hunting-knife / silver-hunting-knife / bollock-dagger / silver-bollock-dagger / poniard / silver-poniard / main-gauche / short-sword / silver-short-sword / messer / silver-messer / cutlass / silver-cutlass / hanger / silver-hanger, light | set-flag ktt-spare-harness-opened, expose ktt-harness-links, expose ktt-harness-discs
`ktt-salt-bin-stage/empty-bin` | 1t | one round with shovel / cooking-pots | set-flag ktt-salt-bin-opened, expose ktt-salt-cellar
`ktt-guest-chair-stage/clear-gifts` | 1t | sleight-of-hand +2 | set-flag ktt-guest-chair-opened, expose ktt-hall-gifts / account or no change
`ktt-guest-chair-stage/serve-bread-and-unloop` | 2t | rations / rations-iron-day (spent), light | set-flag ktt-guest-chair-opened, expose ktt-hall-gifts
`ktt-sing-verse-stage/sing` | 1t | leadership | set-flag ktt-sing-verse-opened, expose ktt-hall-pins / account or no change
`ktt-sing-verse-stage/accompany-verse` | 1t | instrument, leadership, light | set-flag ktt-sing-verse-opened, expose ktt-hall-pins / account or no change
`ktt-crystal-cabinet-stage/search` | 1t | search | set-flag ktt-crystal-cabinet-opened, expose ktt-hall-crystal / account or no change
`ktt-crystal-cabinet-stage/pick-fish-lock` | 1t | specialists-tools, Specialist, tinkering, light | set-flag ktt-crystal-cabinet-opened, expose ktt-hall-crystal / account or no change
`ktt-staged-bout-stage/stage-fall` | 1t | leadership | set-flag ktt-staged-bout-opened, expose ktt-hall-wager / account or no change
`ktt-staged-bout-stage/rehearse-and-signal-fall` | 2t | whistle / instrument, leadership, light | set-flag ktt-staged-bout-opened, expose ktt-hall-wager / account or no change
`ktt-ease-lock-stage/ease-lock` | round | COMBO soap / lard / lamp-oil (spent) + specialists-tools, Specialist, light | set-flag ktt-lock-lubricated
`ktt-retrieve-laundry/climb-to-rack` | 2t | climb, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches / account or no change
`ktt-retrieve-laundry/lower-on-rope` | 1t | rope, light | set-flag ktt-drying-frame-opened, expose ktt-laundry-edging, expose ktt-laundry-brooches
`ktt-make-way/stand-in-recess` | round | device | account or no change / ktt-bearer-fight
`ktt-make-way/retire-before-bier` | round | hands, speech or local situation | withdraw ktt-make-way
`ktt-make-way/break-the-file` | round | combat ktt-bearers | account or no change / withdraw ktt-break-the-file-lost
`ktt-bearer-fight/drive-them-back` | round | combat ktt-bearers | account or no change / withdraw ktt-drive-them-back-lost
`ktt-porter-rage/finish-the-porter` | round | combat ktt-bale-carrier | set-flag ktt-porter-unbound, set-flag ktt-porter-broken, clear-flag ktt-porter-hostile, expose ktt-porter-belt / withdraw ktt-finish-the-porter-lost
`ktt-porter-rage/leave-the-arcade` | round | hands, speech or local situation | withdraw ktt-porter-rage
`ktt-unbind-station/lead-out` | round | hands, speech or local situation | release-captive cup
`ktt-loose-dogs/throw-meat` | round | rations / rations-iron-day / lard (spent) | account or no change
`ktt-loose-dogs/back-away` | round | leadership | account or no change / ktt-hounds-fight
`ktt-loose-dogs/drive-off` | round | combat ktt-hounds | account or no change / withdraw ktt-drive-off-lost
`ktt-loose-dogs/withdraw` | round | hands, speech or local situation | withdraw ktt-hounds
`ktt-loose-dogs/offer-wrapped-arm` | round | clothing-normal / clothing-winter-travel / clothing-poor / clothing-extravagant / bedroll / tent-personal / tent-regular / tent-grand / tent-pavilion / buff-coat / mail-shirt / padded-doublet (packed), combat ktt-hounds, light | account or no change / withdraw ktt-fight-dogs-lost
`ktt-hounds-pass/give-room` | round | hands, speech or local situation | account or no change
`ktt-hounds-fight/fight-dogs` | round | combat ktt-hounds | account or no change / withdraw ktt-fight-dogs-lost
`ktt-runaway/pass-by` | round | hands, speech or local situation | account or no change
`ktt-runaway/give-provisions` | round | rations / rations-iron-day (spent) | account or no change
`ktt-runaway/show-the-road` | 1t | leadership | account or no change / account or no change
`ktt-cup-bearers/pour-wine` | round | bottle-of-wine-liquor-poor / bottle-of-wine-liquor-decent / bottle-of-wine-liquor-rich (spent) | account or no change
`ktt-cup-bearers/sprinkle-holy-water` | round | holy-water (spent) | account or no change
`ktt-cup-bearers/promise-a-refill` | round | leadership | account or no change / ktt-cup-fight
`ktt-cup-bearers/attack-servants` | round | combat ktt-thirsty | account or no change / withdraw ktt-attack-servants-lost
`ktt-cup-bearers/withdraw` | round | hands, speech or local situation | withdraw ktt-cups
`ktt-cup-fight/fight-servants` | round | combat ktt-thirsty | account or no change / withdraw ktt-fight-servants-lost
`ktt-polite-cups/let-them-pass` | round | hands, speech or local situation | account or no change
`ktt-rockfall/take-cover` | round | device | account or no change / damage ktt-slabs-hit
`ktt-rockfall/raise-shields` | round | shield / target-of-proof | account or no change
`ktt-rockfall/read-the-fault` | round | architecture, light | account or no change / damage ktt-slabs-graze

## Referee rulings

- **sift-bath-silt-stage** — Search only after the bearing. COMBO sieve with pot and sack retains the deposit. Oil would foul the water.
- **reserve-cache-stage** — Search the scrape or lever the slab from its seated lip. Striking the dog painting misses the seam.
- **fox-yields, fox-aisle-stage, den-choice, fox-fight-stage** — Give space, pass, withdraw or approach. A mirror scouts the den. Spend food to divert, or offer packed fabric to draw a first bite in a fight. A splash provokes her. Oil alone is no flame. Lighting the shelves would also risk the litter. Sleep can bypass her in combat. Invisibility would leave a scent.
- **elbow-sweep, demo-open-choice, demo-refit-choice** — Work from the post or risk the moving elbow. A loose probe cannot refasten a joint. Refit the original cuff or substitute the local blank. Holy water tests the moving figure. No opportunity to unpack after a blind collision.
- **porter-release-choice, porter-delivered, porter-rage** — Release or attack. A belt on the moving porter is no loose parcel. The porter supplies the haul, a second hoist cannot collect a second load. Weapons resolve in the fight.
- **blind-embrace, embrace-stage** — A stuffed coat or sack is a substitute target before the crossing. After contact only wrestling or a companion’s weapon can immediately free the victim. The blow also hurts them.
- **ossuary-survey, hatch-watch, hear-marcella** — Observe from the opening. A spyglass needs a sightline and cannot hear a reply. Neither a splash nor oil translates speech.
- **take-tray, take-cup-a, take-cup-b** — Take the actual prop or leave it. Substituting a cooking pot cannot establish service. Capacity still applies.
- **ask-cover, give-order, fresh-order** — Tray, learned reply, musicianship or bluff can gain entry. Armed resistance is a separate choice. No tool defeats a command once heard.
- **replace-cup, fill-cup, divert-order** — Replace the faulty vessel or plug it with wax. Music diverts attention. Oil does not seal a leak. Water from elsewhere cannot stand in for the order.
- **wandering-skeleton, bearer-fight, hounds-fight, cup-fight** — Contact is committed. Use readied weapons and armour. Scare noise risks more contact. Holy water before the fight belongs to the offering decision, not a free second attack.
- **stair-riser-stage** — Search or COMBO lift and prop. A lever alone will not hold the stone while both hands reach in.
- **dog-collar-stage** — Lift by hand or prise the loose panel in a round. A pommel cannot catch its edge.
- **numbered-cupboard-stage** — Match the local token or force the catch. A lever speeds the attempt without guaranteeing success.
- **dry-niche-stage, ledger-drawer-stage** — Search normally. Fine tools allow the trained hand to work a stop quickly. A weapon point is too wide.
- **basin-hook-stage** — Hooked heads reach the cord. COMBO pole and line can fish for it. No foot purchase for a safe wade.
- **pool-lime-stage** — Scrape the coating. A hard pointed tip saves the turn. Water wets lime without revealing what lies under it.
- **bench-flue-stage** — Search or read the masonry with Architecture. The issue is locating the flue, not moving the bench.
- **laundry-fall, drying-frame-stage, retrieve-laundry** — Fifteen feet to rubble. Wind the rack, use Tinkering, hoist it, snag the raised rail or descend. COMBO two hooks substitute for tackle. A blade drops the load. Afterward only descent works. A ten-foot ladder is short. Feather Fall prevents impact only. Spider Climb or Fly could enable recovery.
- **split-cask-stage** — Ease the split hoop by hand or use purchase for a quick lift. Routine tapping needs no special hammer.
- **strongbox-stage, ease-lock-stage** — Try force, drive pins, split the side noisily, or pick the bolt. COMBO lubricant and specialist tools prepares the separate pick. One dose, no stacking. An unwarded strap wastes holy water. A shot might jam the bolt. Knock opens the bolt without identifying or collecting the bags.
- **fitters-tools-stage, spare-harness-stage** — Unpick or cut close to the goods. Short edges control the cut. A long chopping head threatens the contents.
- **salt-bin-stage** — Empty by hand or scoop quickly. Water dissolves the salt but makes a slurry around the find.
- **guest-chair-stage, sing-verse-stage, crystal-cabinet-stage, staged-bout-stage** — Serve food, perform with music, work the lock or signal a staged fall. A weapon cannot substitute for playing along. A fallen diner cannot make another demand.
- **make-way** — The bier fills the passage. Step aside, fall back or break ranks. Caltrops cannot stop a file in time at first contact.
- **unbind-station** — The station is already released. Guide the captive out. No second lock to pick.
- **loose-dogs, hounds-pass** — Throw provisions, yield, withdraw or direct a bite. Once the pack allows passage there is no second cost. Oil without ignition does not reliably stop a leaping animal.
- **runaway** — Food wins trust. Otherwise point out the route or pass. No ransom or captive to cut loose.
- **cup-bearers, polite-cups** — Offer actual wine, spend a holy vial, promise a refill, withdraw or fight. Courteous passage needs nothing more.
- **rockfall** — Cover up, raise a broad shield or read the fault with Architecture. A buckler covers too little. No time to brace a roof.

## Source coverage

Scene | Entry or action | Ruling
---|---|---
`ktt-reserve-cache` | ktt-reserve-cache-stage | See stage and its follow-ups.
`ktt-sift-bath-silt` | ktt-sift-bath-silt-stage | See stage and its follow-ups.
`ktt-demo-cuff` | ktt-demo-open-choice | See stage and its follow-ups.
`ktt-demo-refit` | ktt-demo-refit-choice | See stage and its follow-ups.
`ktt-porter` | ktt-porter-release-choice | See stage and its follow-ups.
`ktt-embrace-reach` | ktt-embrace-stage | See stage and its follow-ups.
`ktt-ossuary-sweep` | ktt-ossuary-survey | See stage and its follow-ups.
`ktt-service-tray-shelf` | ktt-take-tray | See stage and its follow-ups.
`ktt-cup-a-shelf` | ktt-take-cup-a | See stage and its follow-ups.
`ktt-cup-b-shelf` | ktt-take-cup-b | See stage and its follow-ups.
`ktt-carving-observer` | ktt-hatch-watch | See stage and its follow-ups.
`ktt-supper-admission` | ktt-ask-cover | See stage and its follow-ups.
`ktt-supper-order` | ktt-give-order | See stage and its follow-ups.
`ktt-supper-cup` | ktt-replace-cup | See stage and its follow-ups.
`ktt-felix-order` | ktt-hear-marcella | See stage and its follow-ups.
`ktt-stair-riser` | ktt-stair-riser-stage | See stage and its follow-ups.
`ktt-dog-collar` | ktt-dog-collar-stage | See stage and its follow-ups.
`ktt-numbered-cupboard` | ktt-numbered-cupboard-stage | See stage and its follow-ups.
`ktt-dry-niche` | ktt-dry-niche-stage | See stage and its follow-ups.
`ktt-basin-hook` | ktt-basin-hook-stage | See stage and its follow-ups.
`ktt-pool-lime` | ktt-pool-lime-stage | See stage and its follow-ups.
`ktt-bench-flue` | ktt-bench-flue-stage | See stage and its follow-ups.
`ktt-drying-frame` | ktt-drying-frame-stage | See stage and its follow-ups.
`ktt-split-cask` | ktt-split-cask-stage | See stage and its follow-ups.
`ktt-ledger-drawer` | ktt-ledger-drawer-stage | See stage and its follow-ups.
`ktt-fitters-tools` | ktt-fitters-tools-stage | See stage and its follow-ups.
`ktt-spare-harness` | ktt-spare-harness-stage | See stage and its follow-ups.
`ktt-salt-bin` | ktt-salt-bin-stage | See stage and its follow-ups.
`ktt-guest-chair` | ktt-guest-chair-stage | See stage and its follow-ups.
`ktt-sing-verse` | ktt-sing-verse-stage | See stage and its follow-ups.
`ktt-crystal-cabinet` | ktt-crystal-cabinet-stage | See stage and its follow-ups.
`ktt-staged-bout` | ktt-staged-bout-stage | See stage and its follow-ups.
`ktt-fox-fight-stage` | — | Give space, pass, withdraw or approach. A mirror scouts the den. Spend food to divert, or offer packed fabric to draw a first bite in a fight. A splash provokes her. Oil alone is no flame. Lighting the shelves would also risk the litter. Sleep can bypass her in combat. Invisibility would leave a scent.
`ktt-porter-delivered` | — | Release or attack. A belt on the moving porter is no loose parcel. The porter supplies the haul, a second hoist cannot collect a second load. Weapons resolve in the fight.
`ktt-embrace-escape` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-divert-order` | — | Replace the faulty vessel or plug it with wax. Music diverts attention. Oil does not seal a leak. Water from elsewhere cannot stand in for the order.
`ktt-fill-cup` | — | Replace the faulty vessel or plug it with wax. Music diverts attention. Oil does not seal a leak. Water from elsewhere cannot stand in for the order.
`ktt-fresh-order` | — | Tray, learned reply, musicianship or bluff can gain entry. Armed resistance is a separate choice. No tool defeats a command once heard.
`ktt-shallow-small-sign` | — | A sign only. No present subject to manipulate.
`ktt-shallow-fox-sign` | — | A sign only. No present subject to manipulate.
`ktt-shallow-fox-crossing` | — | A sign only. No present subject to manipulate.
`ktt-deep-stone-sign` | — | A sign only. No present subject to manipulate.
`ktt-deep-distant-sign` | — | A sign only. No present subject to manipulate.
`ktt-deep-skeleton` | ktt-wandering-skeleton | See stage and its follow-ups.
`ktt-picture` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-statue` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-occupied` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-pocket` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-bell-tester` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-last-heat` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-spare-number` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-missing-stitch` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-rejected` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-special-rehearsal-strip` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-table-cloakroom` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-table-baths` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-table-laundry` | examine, search, open, close, take, steal-and-fight, leave | Inspect the generated subject. Search needs a pocket. The captive loop works by hand. Reach tools cannot avert theft retaliation. Only the matching object allows each action.
`ktt-remains-relief` | — | Identify the relief in light or defeat the skeleton before recovering its one journal. No pry or duplicate.
`ktt-remains-skeleton` | — | Identify the relief in light or defeat the skeleton before recovering its one journal. No pry or duplicate.
`ktt-journal` | — | Identify the relief in light or defeat the skeleton before recovering its one journal. No pry or duplicate.
`ktt-e01` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e02` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e03` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e04` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e05` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e06` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e07` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e08` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e09` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e10` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e11` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e12` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e13` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e14` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e15` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e16` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e17` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e18` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e19` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e20` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-e21` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-freight-gate` | — | Use the installed mechanism. Extra rigging cannot bypass the route or duplicate a load.
`ktt-freight-hoist` | — | Use the installed mechanism. Extra rigging cannot bypass the route or duplicate a load.
`ktt-warm-water-demonstration` | — | Use the installed mechanism. Extra rigging cannot bypass the route or duplicate a load.
`ktt-mouth` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-dare-stair` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-red-dog` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-cloakroom` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-baths` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-laundry` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-meal-ward` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-service-landing` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-freight-platform` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-counting-room` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-demo-ward` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-carriers-arcade` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-ossuary-view` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-scullery` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-carving-hatch` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-service-sill` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-supper-hall` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-horses-stair` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-horses-gutter` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-demo-blank` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-porter-sack` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-guest-purse` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-bronze-mirrors` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-horses-score` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-bath-bracelets` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-laundry-pins` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-laundry-clasps` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-freight-scales` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-freight-toll` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-counting-pouch` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-counting-stamps` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-workshop-chain` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-porter-badge` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-meal-plates` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-bell-pulls` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-sauce-boats` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-carving-knives` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`ktt-hall-strainer` | — | Take by hand subject to exposure, ownership and capacity. No second access check.
`thuins-dog-warning` | — | Hear the growl. No tool identifies its attitude.
`thuins-bay-dog` | — | OfferFood with rations, iron rations or lard spends one portion even on refusal. StandGround preserves it. A surprise precludes bait. Hold and Retreat use the ordinary weapons and withdrawal rules. Sleep can buy time to take the pouch. Magic Missile can injure the dog.
`thuins-haulers-pay` | — | Take or Leave the visible pouch. No lock or carrying bonus.
`thuins-tally-stash` | — | SearchAgain or go Home. The scrape is a sign, not a jammed lock.
`thuins-split-block-marker` | — | Read the marker. Taking notes is routine and needs no extra paper.
`thuins-quiet` | — | Listen or observe. No obstacle to remove.
`thuins-quarry-mouse` | — | Listen or observe. No obstacle to remove.
`thuins-roost-bats` | LetPass, WatchFlight | Observe the flight or speak to the picker. No payment or trapping objective.
`thuins-falling-grit` | — | Listen or observe. No obstacle to remove.
`thuins-spoil-picker` | Pass, ExchangeWords | Observe the flight or speak to the picker. No payment or trapping objective.
`thuins-bay-marten` | — | Listen or observe. No obstacle to remove.
`thuins-mouth-fork` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-fork-recess` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-fork-bay` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-mouth` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-cart-fork` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-tally-recess` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`thuins-loading-bay` | — | Movement or orientation only. Use light and respect bulk, load and discovered passage limits. No extra item charge.
`ktt-strongbox` | ktt-strongbox-stage | See stage and its follow-ups.
`ktt-fox-room` | ktt-fox-aisle-stage | See stage and its follow-ups.
`ktt-den-fox` | ktt-den-choice | See stage and its follow-ups.
`ktt-elbow` | ktt-elbow-sweep | See stage and its follow-ups.
`ktt-laundry-gap` | ktt-laundry-fall | See stage and its follow-ups.
`ktt-ease-lock` | ktt-ease-lock-stage | See stage and its follow-ups.
`ktt-fallen-laundry` | ktt-retrieve-laundry | See stage and its follow-ups.
`ktt-porter-revenge` | ktt-porter-rage | See stage and its follow-ups.
`ktt-freed-station` | ktt-unbind-station | See stage and its follow-ups.
`ktt-chain` | ktt-loose-dogs | See stage and its follow-ups.
`ktt-deserter` | ktt-runaway | See stage and its follow-ups.
`ktt-bier` | ktt-make-way | See stage and its follow-ups.
`ktt-cups` | ktt-cup-bearers | See stage and its follow-ups.
`ktt-shale` | ktt-rockfall | See stage and its follow-ups.
`road-shared-passing-cart` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-shared-bells-in-mist` | listen, keep-going | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-shared-lost-walker` | talk, pass | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-shared-loose-heel` | bind-heel, press-on | Bind with the existing straps or press on. Spare cord is credible but adds no outcome.
`road-valley-pack-train` | yield, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-valley-flood-sill` | inspect, pass | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-valley-shifted-load` | wait-for-clearance, take-ditch-edge | Avoid the fall line or risk a quick crossing. A loose rope with no secure anchorage cannot arrest a slide.
`road-thuins-wall-menders` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-thuins-sledge-grooves` | inspect, pass | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-thuins-falling-capstone` | stand-back, duck-past | Avoid the fall line or risk a quick crossing. A loose rope with no secure anchorage cannot arrest a slide.
`road-gravel-weighers` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-gravel-buried-wheel` | inspect, leave | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-gravel-bank-slump` | take-firmer-line, cross-shingle | Avoid the fall line or risk a quick crossing. A loose rope with no secure anchorage cannot arrest a slide.
`road-stange-timber-sorters` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-stange-wedge-face` | inspect, pass | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-stange-scree-rattle` | take-cover, cross-the-chute | Avoid the fall line or risk a quick crossing. A loose rope with no secure anchorage cannot arrest a slide.
`road-moos-reed-cutters` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-moos-hay-gate` | look, follow-field-edge | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-moos-hay-cart` | pass-on-foot, help-free-cart | Help by hand or pass. A lever might help if a wheel had to be lifted. No lifting check is keyed.
`road-moos-rail-and-chicks` | give-room, watch | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-moos-submerged-causeway` | look-from-bank, keep-to-stakes | Keep to marked ground or risk the edge. A pole can probe depth but cannot make the bank hold.
`road-moos-floating-mat` | keep-to-firm-stakes, step-on-mat | Keep to marked ground or risk the edge. A pole can probe depth but cannot make the bank hold.
`road-south-stock-drive` | open-space, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-south-water-post` | read-post, pass | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-south-seeping-verge` | walk-on-crown, keep-to-verge | Keep to marked ground or risk the edge. A pole can probe depth but cannot make the bank hold.
`road-wiesen-ditch-workers` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-wiesen-cold-spring` | drink, pass | Drink or pass. A flask can carry water but this game has no thirst reserve.
`road-wiesen-undercut-lip` | stand-on-firm-bank, look-over-edge | Keep to marked ground or risk the edge. A pole can probe depth but cannot make the bank hold.
`road-castle-boundary-mason` | pass, talk | Yield, pass or ask for news. A whistle may attract attention but cannot supply the informant’s knowledge.
`road-castle-signal-pan` | look, pass | Inspect signs in place or pass. Chalk could mark a return, but this route is already known. Moving the object loses the evidence.
`road-castle-stair-tumble` | take-inside-line, use-outer-step | Avoid the fall line or risk a quick crossing. A loose rope with no secure anchorage cannot arrest a slide.

## Wiesen Icehouse

The dairymaid gives the approach and door. The quiet trip uses one watch each way across the town bridge. Road events listed above belong to separate encounter tables. Inside, 12 rooms and 13 passages lead to the contacts below. Taking any exposed prize costs another turn and one available load slot. Selling the tongs removes their utility. The fixed hook, opened vent and cleared posts survive changes of party. The five prizes total 5,000 Sechser before division.

### Observations and alternatives

Equipment ideas here are referee notes. The spell and action tables below list active methods. The ordinary and trained times match. Training in Search improves the spring check. Tinkering has no speed override on the hook, grille or brake. At the vent, Doors ranks and the Strength modifier add to the same 3 in 6 check. The near bank stays passable without a climb. No writing requires translation.

Contact | What matters
--- | ---
`wiesen-ana` | Listen after the chest opens. Ana names the owner of the shoes without demanding the money. Neither trade goods nor holy water buy additional evidence.
`wiesen-firkin` | Lift the slip by hand. Raking lantern light could help read the shoe mark. Copying it in chalk adds no new information.
`wiesen-barred-shelf` | Check the obstruction from the shelf. Grease on the runner cannot release a far-side bar. A pry attempt from here would risk breaking the shelf without opening the vent.
`wiesen-bird` | Watch the wren. A spyglass cannot follow it through the slats or reveal another room.
`wiesen-tongs-reach` | Use the packing step. A pole or hooked bill could dislodge the handles but the step already gives safe access. No reach tool is required.
`wiesen-wheel-stop` | Inspect the gap, then work from the wheel side. Probing the gap cannot clear it.
`wiesen-rim-tool-check` | Check the lip with the carried crowbar. A pick point may break the rim before it moves.
`wiesen-wheel` | Lift the wheel or lever it intact. Once it crumbles, the gentle lift is lost and debris must be cleared.
`wiesen-carried-tool` | Fit the tongs carried on this trip. A past sighting or a sale provides no tool.
`wiesen-lid` | Read the seam, lift, use local brine or risk the icicle. A raised shield could cover the worker but cannot guarantee the impact point. Burning oil near painted wood risks the evidence.
`wiesen-rope-check` | Check whether the carried rope spans the beam. A loose chain of unspecified length offers no assurance of fit.
`wiesen-beam` | Brace with the local board or lash the beam. Crampons address footing alone. Splitting the rotten beam with nails risks losing the bearing for the lash.
`wiesen-hook` | Seat both dogs on the existing hook by hand. The bottle wire is already present. A separate pulley cannot operate its remote latch.
`wiesen-bastian-e07` | Consider withdrawal before the axe reaches the curb. A shouted challenge from a shield bearer might draw the guard. The muleteers shelter.
`wiesen-bastian-e08` | Check the other approach to the same guard. A spear could intercept a rush through the hatch. Passive armour alone cannot force a rush.
`wiesen-ruprecht-e09` | The pole blocks the stair. Back away or fight. Presenting a longer weapon could threaten the watchman. He already sees the party.
`wiesen-ruprecht-e10` | The same watchman holds the other side. A shield might deflect a thrust. Grabbing the pole risks a blow and would require closing first.
`wiesen-ring` | Work the ice or use the fixed line. A pick could chip faster but might pierce the tube. A grappling hook cannot engage a buried ring.
`wiesen-brake` | Hold the brake shoe. A wooden spike might jam the drum and prevent a clean adjustment. Cutting a loaded rope risks dropping it.
`wiesen-swing` | Stand clear. A pole might redirect one swing without making the walk safe for the whole party.
`wiesen-counting-tool` | Check the tongs against the holes. A single spike cannot turn both wings.
`wiesen-grille` | Use the permanent line or the paired tongs. Two matching pins could be tried together (COMBO, two iron spikes), but fit and simultaneous purchase are unproven. No keyway is visible.
`wiesen-desk` | Examine the casting seams and wire. Side light from torch or lantern might show the same seams. Cutting the wire could lose the remote method.
`wiesen-base` | Feel the thread and turn the base. Breaking it loses the intact state. A holy offering or washing with holy water has no keyed effect on the thread.
`wiesen-vent-tool` | Lift from the exposed side with the crowbar. A blade may snap in the gap.
`wiesen-vent-bar` | Force the swollen door from the vent side. A hatchet could split it destructively, sacrificing the intact opening. Solid goose fat cannot be poured through to lift a bar.
`wiesen-drips` | Listen and continue. Catching meltwater gains no clue.
`wiesen-grit` | Step aside. A shield might cover one person while grit falls. There is no separate injury roll.
`wiesen-warning` | Listen to Jakob’s warning. He is gone before a reply. A whistle attracts attention without locating him.

Lamp oil could lubricate a dry contact but cannot dissolve ice or disengage a bar. A spill would cost future light and need separate ignition to burn. Neither oil nor holy water is spent by these actions. Feather Fall has no Icehouse trigger. No ward or required magical identification is keyed here.

### Implemented spells

Each cast costs one prepared copy. Knock takes one round after contact, with no tool use, noise roll or exploration turn. The opening persists. Collecting an exposed prize still takes a separate turn. A cast after an unsuccessful attempt leaves the earlier time and damage in place.

Spell and contact | Result
--- | ---
Light throughout the Icehouse | Three turns per caster level, including rests. Counts towards the return budget and supports inspection. It cannot open the grille.
Knock at the barred shelf or rear vent | Open the same shortcut from either side and witness the draft. The party can cast from the shelf despite the distant bar, with or without a crowbar at the vent, or after a failed Doors check before splitting the swollen door.
Knock at the painted lid | Release the clasp without Els’s mark or the tongs and expose the dowry. A jammed lid can also be opened.
Knock at the grille | Release the latch and expose the box without rigging the hook or carrying the tongs. The hook remains as it was.
Knock at the reliquary | Open the threaded base intact and expose the offerings. The wheel, beam and hoist still require physical work.
Sleep against Bastian or Ruprecht | In the spell phase, 2d8 Hit Dice always covers either guard alone. For d4 turns both approaches to that guard allow passage. The guard can challenge the party again on waking. Wounds persist. Sleeping grants no victory, clearance report or permanent removal.
Magic Missile against either guard | In a lit fight, deal 1d3 per caster level to the surviving guard. Stamina absorbs the hit before wounds.

### Implemented actions

Times are exploration turns. Zero means one round without a light tick, rest progress or an elapsed-turn wandering check. Noise checks still apply. The Strength chances below precede the actor’s modifier. The tools are retained. The tongs must be accessible to a mobile bearer. A combat loss blocks that direction and sends the party home. Defeating a guard clears both approaches. Past wounds persist.

Stage and option | Turns | Resolution
--- | --- | ---
`wiesen-ana-stage/wiesen-ana-record` | 0 | Record Ana’s account once.
`wiesen-firkin-stage/wiesen-read-firkin` | 1 | Read the slip and keep Els’s mark.
`wiesen-barred-shelf-stage/wiesen-feel-bar` | 0 | Feel the far bar. The shelf remains closed.
`wiesen-bird-stage/wiesen-bird-record` | 0 | Record the scratched plan as the wren leaves.
`wiesen-tongs-reach-stage/wiesen-free-tongs` | 1 | Free the silver tongs on the step. Expose 200.
`wiesen-wheel-stop-stage/wiesen-feel-wheel` | 0 | The gap remains blocked.
`wiesen-rim-tool-check-stage/wiesen-rim-tool-check-record` | 0 | Recognise the crowbar fit for this visit.
`wiesen-wheel-stage/wiesen-roll-wheel` | 1 | Strength 3 in 6 clears the gap. Failure causes noise and requires clearing rubble.
`wiesen-wheel-stage/wiesen-pry-wheel` | 1 | A crowbar clears the gap safely.
`wiesen-wheel-rubble-stage/wiesen-clear-wheel` | 2 | Clear the collapsed wheel and reveal the refusal.
`wiesen-carried-tool-stage/wiesen-carried-tool-record` | 0 | Recognise the carried tongs.
`wiesen-lid-stage/wiesen-lift-lid` | 1 | Use Els’s mark to expose the dowry of 1,050.
`wiesen-lid-stage/wiesen-lift-with-tongs` | 1 | Use the carried tongs to expose the same dowry.
`wiesen-lid-stage/wiesen-sluice-seam` | 2 | Run local brine down the seam for safe access.
`wiesen-lid-stage/wiesen-lever-lid` | 1 | Risk a Device save. Failure costs 1d4 damage and jams the lid. Knock can still free it.
`wiesen-jam-stage/wiesen-free-jam` | 2 | Free the jam and expose the dowry.
`wiesen-rope-check-stage/wiesen-rope-check-record` | 0 | Recognise a usable rope.
`wiesen-beam-stage/wiesen-brace-beam` | 1 | Strength 4 in 6 secures the beam. Failure costs 1d4 damage, noise and a repair.
`wiesen-beam-stage/wiesen-lash-beam` | 1 | A rope secures the beam safely.
`wiesen-fallen-beam-stage/wiesen-pin-beam` | 2 | Recover and pin the beam.
`wiesen-hook-stage/wiesen-set-hook` | 1 | After securing the beam, fix the hook permanently on the wire.
`wiesen-bastian-e07-stage/wiesen-fight-bastian-e07` | 0 | Fight Bastian from the curb.
`wiesen-bastian-e07-stage/wiesen-decline-bastian-e07` | 0 | Avoid this approach.
`wiesen-bastian-e08-stage/wiesen-fight-bastian-e08` | 0 | Fight Bastian from the hatch.
`wiesen-bastian-e08-stage/wiesen-decline-bastian-e08` | 0 | Avoid this approach.
`wiesen-ruprecht-e09-stage/wiesen-fight-ruprecht-e09` | 0 | Fight Ruprecht from the well.
`wiesen-ruprecht-e09-stage/wiesen-decline-ruprecht-e09` | 0 | Avoid this approach.
`wiesen-ruprecht-e10-stage/wiesen-fight-ruprecht-e10` | 0 | Fight Ruprecht from the counting side.
`wiesen-ruprecht-e10-stage/wiesen-decline-ruprecht-e10` | 0 | Avoid this approach.
`wiesen-ring-stage/wiesen-draw-tube` | 1 | Use the rigged hook to expose 1,600 and the ledger.
`wiesen-ring-stage/wiesen-chip-ring` | 2 | Chip out the ring by hand for the same find.
`wiesen-brake-stage/wiesen-steady-hoist` | 1 | Strength 3 in 6 stops the hoist. Failure makes noise and requires tying off.
`wiesen-fallen-rope-stage/wiesen-tie-off-rope` | 2 | Tie off the fallen rope and clear the spring walk.
`wiesen-swing-stage/wiesen-stand-back` | 0 | Avoid the swinging rope. The brake still needs attention.
`wiesen-counting-tool-stage/wiesen-counting-tool-record` | 0 | Recognise the carried tongs at the grille.
`wiesen-grille-stage/wiesen-turn-grille` | 1 | The rigged hook releases the box of 1,200.
`wiesen-grille-stage/wiesen-turn-with-tongs` | 1 | The carried tongs release the same box.
`wiesen-desk-stage/wiesen-inspect-decoys` | 1 | Expose the false coins and wire clue once. Check noise.
`wiesen-base-stage/wiesen-open-base` | 1 | Search exposes 950 intact. Failure splits the base with noise and exposes the same offerings.
`wiesen-vent-tool-stage/wiesen-pry-vent` | 1 | A crowbar opens the vent safely.
`wiesen-vent-bar-stage/wiesen-open-vent` | 1 | Doors with Strength opens the vent at a base 3 in 6. On failure, split the door or cast Knock.
`wiesen-swollen-door-stage/wiesen-splinter-door` | 2 | Clear the split door and open the same shortcut.
