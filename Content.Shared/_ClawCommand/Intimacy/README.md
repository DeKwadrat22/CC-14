# Intimacy panel: how it fits together

Claw Command's intimacy panel (the heart button when examining someone). Two players open it on each other, within
one tile; nothing happens before that, and closing it on either side or stepping apart ends it. Positions and
activities need the partner's yes. A player can have it open on up to three people at once (one window, a portrait
per partner): everyone linked that way is one group of up to four, see "Groups" below.

Almost everything is data. New content needs YAML and locale text; C# is only needed for new *kinds* of behaviour,
and even then usually just a handler for one of the events below.

## Where things live

| What | Prototype (`Resources/Prototypes/_ClawCommand/Intimacy/`) | Text (`Resources/Locale/en-US/_ClawCommand/intimacy/`) |
|---|---|---|
| Body zones (clickable areas) | `zones.yml` (`intimacyZone`) | names in `intimacy-ui.ftl` |
| Actions (caress, kiss...) | `actions.yml` (`intimacyAction`) | `intimacy-actions.ftl` |
| Positions | `positions.yml` (`intimacyPosition`) | names in `intimacy-ui.ftl`, lines in `intimacy-positions.ftl` |
| Activities | `activities.yml` (`intimacyActivity`) | names in `intimacy-ui.ftl`, lines in `intimacy-positions.ftl` |
| Moods | `moods.yml` (`intimacyMood`) | names in `intimacy-ui.ftl`, lines in `intimacy-reactions.ftl` |
| Voices (moan, purr...) | `voices.yml` (`intimacyVoice`) | names in `intimacy-ui.ftl`, lines in `intimacy-reactions.ftl` |
| Sound sets | `sounds.yml` | files in `Resources/Audio/_ClawCommand/Intimacy/` |
| Species anatomy (footpaws, pads, scales...) | `anatomy.yml` (`intimacyAnatomy`) | `intimacy-anatomy.ftl` |
| Size lines and size reasons | `size:` / `sizeBy:` on positions and activities | `intimacy-size.ftl` |
| Feet and paws | Feet means, foot positions and activities | `intimacy-feet.ftl` |
| Group arrangements (3-4 people) | `arrangements.yml` (`intimacyArrangement`), `positions_group.yml` | `intimacy-group.ftl`, names in `intimacy-group-ui.ftl` |
| Group activities | `group_activities.yml` (`intimacyGroupActivity`) | `intimacy-group.ftl` |
| Ways to finish (Climax menu) | `finishes.yml` (`intimacyFinish`) | `intimacy-finish.ftl` |

Code: `Content.Shared/_ClawCommand/Intimacy/` (prototypes, messages, events, the heart button),
`Content.Server/_ClawCommand/Intimacy/` (everything that happens), `Content.Client/_ClawCommand/Intimacy/` (the window).

## Narration text

Every line is a locale string with numbered variants (`...-1`, `...-2`, ...); one is picked at random. Add more
variants just by adding more numbers. Lookups go from most to least specific and use the first key that has any:

- Actions: `intimacy-act-<action>-<zone>-<firmness>-N`, then `-<action>-<zone>-N`, `-<action>-<firmness>-N`,
  `-<action>-N`. Lines for one position come first when they exist: `intimacy-act-<action>-<zone>-in-<position>-N`
  (holding an ankle while they sit on your shoulders). Firmness is `gentle`, `firm` or `rough`. Arguments: `$user`, `$target`, `$part` (zone name),
  `$through` (" through her jumpsuit" or empty), `$flourish` (", grinning the whole time" or empty).
- Positions: `intimacy-pos-<position>-N`, arguments `$a`, `$b` (the two sides).
- Activities: `intimacy-activity-<id>-start-N`, `-stop-N`, `-<pace>-N` (slow/steady/fast/frantic),
  `-dom-N` / `-sub-N` (leader's stance), `-partner-N` (the other side's response). `$user` leads, `$target` is
  the partner (swapped for `-partner-` lines).
- Moods: `intimacy-react-<mood>-N` (reactions in that mood), `intimacy-mood-<mood>-N` (switching to it).
- Voices: `intimacy-voice-<voice>-N`.

Every line about two characters also gets their bodies, as text: `$ufeet`, `$uhands`, `$umouth` (paws, footpaws,
muzzle, beak...) and `$ucock`, `$uballs`, `$upussy`, `$ubreasts` (their own genitals by size and feature, "thick
knotted cock"), the same with `$t` for the target, and `$a` / `$b` in position lines (`IntimacySystem.AddBodyArgs`).
A character without a part still gets the plain word, so genital variables only belong in lines whose keys already
say the part is there.

IDs are lower-cased in keys (`LowerBack` becomes `lowerback`). The server logs a warning at startup for an action,
position or activity without any text, and `IntimacyTextTest` fails on missing names.

## Size: height and weight

The two partners' current height and weight (`BodyWeightComponent`, so the character's sliders plus any growth or
shrinking) are compared in `IntimacySize` on three axes, each in tiers from -3 to 3:

- Overall: `bigger` / `much-bigger` / `huge`, `smaller` / `much-smaller` / `tiny`.
- Height, only while both stand: `taller` / `much-taller` / `towering`, `shorter` / `much-shorter` / `dwarfed`.
- Weight: `heavier` / `much-heavier` / `massive`, `lighter` / `much-lighter` / `featherweight`.

Size changes three things:

- **Text.** Any key above can get a size word appended, from the point of view of whoever the line is about:
  `intimacy-pos-embrace-much-bigger-N` (side A much bigger than B), `intimacy-act-kiss-lips-shorter-N`,
  `intimacy-activity-ride-partner-heavier-N`, `intimacy-react-size-smaller-N`, `intimacy-climax-bigger-N`,
  `intimacy-turn-away-much-lighter-N`, `intimacy-meet-taller-N` (as the moment starts). Closing clauses:
  `intimacy-size-<means>-<zone>-<word>`, `-<means>-<level>-<word>` (zone `level`: High / Upper / Middle / Low),
  `-<means>-<word>`. Lookups fall back from the strongest word to the mildest, so a `-bigger` line also covers
  anyone much bigger. `sizeBy:` on a position or activity picks the axis looked at first (overall is the fallback).
  The bigger the difference, the more often a size line is picked.
- **Positions.** `size:` on a side lists how whoever takes it must compare to the partner, as a ratio of theirs to
  the partner's: `axis`, `atLeast`, `atMost`, and the `reason` / `partnerReason` shown on the locked button.
  Lifting needs weight behind it; laps, riding and lying on top have limits; size-play positions need big gaps.
  The panel tags such positions "size play" and shows the partner's height and weight under their name.
- **Reach.** Standing, a much shorter partner's mouth reaches the other's chest and shoulders, a much taller one's
  the top of their head (only where their hands already reach).

## Species anatomy

`intimacyAnatomy` maps species to part names (`names:`, winning over marking-based names) and feature `tags`
(`pads`, `claws`, `fur`, `scales`...; `surface` marks the ones that are skin). Tags pick lines where text exists:
`intimacy-act-<action>-<zone>-<tag>-N` (the partner's bare body), `intimacy-anatomy-<means>-<tag>-N` (what the actor
touches with), `intimacy-anatomy-on-<tag>-N` (skin under their hands) and `intimacy-activity-<id>-<tag>-N`
(`anatomyOf:` on the activity says whose body). Action lines also get `$ufeet` / `$uhands`, position lines
`$afeet` / `$bfeet` / `$ahands` / `$bhands`, activity lines `$ufeet` / `$tfeet` / `$uhands` / `$thands`.

Feet: the `Feet` means acts with one's own feet, which must be bare (socks are fine); positions list `feet:` reach.

## Genitals (`genitals.yml`, generated)

Breasts, cock, balls and pussy are zones (`requiresGenital`) that exist only when the character's markings give them
one. `intimacyGenital` maps every genital marking to a part, a size and features; it is generated from the marking
prototypes by measuring the sprites (penis length 3/4/6/7/8 px, breast cup A-F, balls by tier), so regenerate it when
markings are added (`python Tools/generate_intimacy_genitals.py .`). Features: penis `small`/`big`/`huge`/`knot`/`barbs`/`hard`/`soft`/`sheathed`, breasts
`petite`/`full`/`heavy`, balls `small`/`big`/`sheath`, pussy `tight`/`hairy`/`furred`/`spade`.

- Names: `intimacy-part-<part>-N`, or `-<feature>-N` now and then ("knotted cock", "heavy breasts").
- Touch lines: `intimacy-act-<action>-<zone>-<feature>-N` come first on bare skin.
- Genital zones are reached wherever their `reachAs` zone is (chest, groin), so positions don't list them.
- Activities: `leadParts`/`partnerParts` (genitals needed), `leadBare`/`partnerBare` (zones that must be bare or
  reachable under/past the clothes, checked again while it runs), `anyPosition` (offered wherever the lead reaches
  that zone with that means: oral, by hand) and `anatomyLines` (first match picks
  `intimacy-activity-<id>-<key>-...` lines, then `-<key>-<feature>-N`; climax `intimacy-climax-<id>-<key>-<lead|partner>-N`,
  then `intimacy-climax-penis|vagina-N`).

## Clothing (`garments.yml`, `clothing_words.yml`)

Every worn slot counts (head, eyes, ears, mask, neck, outerwear, uniform, gloves, belt, back, shoes, socks and both
underwear slots), plus underwear worn as a marking (`coveredByMarkings`). Items are grouped into `intimacyGarment`
kinds by their tags and the words of their prototype ID and name (highest priority wins; `regions` lets one outfit be
a "shirt" above and "jeans" below), with a colour (paint colour or a colour word) and material in front: "black leather
boots". A kind's `access` decides how a touch that needs bare skin gets past it: `Under` (skirts, dresses, hats, opened
jackets), `Aside` (underwear, glasses, headsets) or not at all until it comes off; `sealed` (hardsuits, armour, gas
masks) blocks every touch but pressing close. The wardrobe tags `ShirtlessClothing`, `BottomlessClothing` and
`BottomAccessibleClothing` are honoured on top.

## Adding things

- **A zone:** add an `intimacyZone` with shapes per angle (`Front`, `Back`, `Side`; rectangles on the 32x32 body
  sprite, `x0,y0,x1,y1`, y downwards), the slots that cover it and optionally `requiresAnyLayer` for zones only some
  bodies have (tails). Then list it in the actions that can target it and in positions' `reach`.
- **An action:** add an `intimacyAction` with its means (`Hands`, `Mouth`, `Body`, `Tail`), zones, sound, and text.
  Use `effects:` for anything mechanical (see below).
- **A position:** add an `intimacyPosition` with its two sides (`a`, `b`; leave `b` out for symmetric ones), each
  with a posture (`Lying` lays them down in game), an optional fixed `view` of the partner, and `reach` (which zones
  each means reaches). `facing` turns them on entry; `requiresSeat` / `requiresWall` gate it; `activities` lists
  what can be done in it and who may lead.
- **An activity:** add an `intimacyActivity` (paces, line intervals, rhythm `beatSound`, `climax: true` to allow
  climaxing) and link it from positions.
- **A mood:** add an `intimacyMood` (reaction chance, heat, the feelings reactions lean towards). It shows up in
  the panel by itself.
- **A voice:** add an `intimacyVoice`, either with `emote:` (uses the character's own emote sound, only offered if
  their voice set has it) or with its own sound sets.

## Effects without code

Actions (`effects`), positions (`effects`), activities (`tickEffects`, `climaxEffects`) take entity effects, the
same ones reagents use (mood, status effects, adding chemicals, healing...):

```yaml
  effects:
    user:            # whoever does it / side A / the leader / the one climaxing
    - !type:SomeEntityEffect
      ...
    target:          # their partner
    - !type:SomeEntityEffect
      ...
```

## Hooks for code (`IntimacyEvents.cs`, server only, raised on the characters)

- `IntimacyEligibilityEvent`: set `DenyReason` to keep someone out (checked on open and every few ticks).
- `IntimacyActionAttemptEvent`: set `DenyReason` to block an action; the reason shows on the greyed button.
  Raised while building the panel too, so keep it cheap.
- `IntimacyActionPerformedEvent`, `IntimacySessionStartedEvent`, `IntimacySessionEndedEvent`,
  `IntimacyPositionChangedEvent`, `IntimacyActivityStartedEvent`, `IntimacyActivityTickEvent`,
  `IntimacyActivityStoppedEvent`, `IntimacyClimaxEvent`: react to what happened.

And the other way round, `IntimacySystem` offers `TryGetPartner`, `TryGetPosition`, `TryGetActivity`, `GetStance`,
`GetMood`, `SetMood`, `StopIntimacy` and `TryNarrate`.

## Groups

Consent stays pairwise: every two people who have the panel open on each other share an ordinary session (their own
position, proposal, activity). A group is everyone connected that way, at most four (`IntimacySystem.MaxGroupSize`).
Opening the panel on someone already busy asks to join; they let you in from the portraits at the top of their window.

- **Arrangements** put three or four people into places at once. Each listed pair of places uses an ordinary
  two-person position (side A first), so touches, reach and activities between those two work as usual; linked people
  the arrangement doesn't pair get its `fallback` (`GroupNear`). Positions only used here are `groupOnly: true`.
  Places can be `optional` (filled when the group is big enough). Everyone given a place has to accept. While it
  stands, the pairs can't change position on their own; anyone can ease everyone out. People with places can be a bit
  further apart than a couple (`GroupRange`).
- **Group activities** run one ordinary activity per link at a shared pace, each link taking the first activity its
  two bodies allow (so every genital mix works; `variant` picks oral on the cock or on the pussy for someone with
  both). Group lines and the links' own lines take turns.
- Narration arguments in group lines are the places' ids (`$middle`). Keys: `intimacy-arr-<id>-N`,
  `intimacy-gact-<id>[-<anatomy>][-<optional place>]-<start|slow|...|stop|climax-<place>>-N`.

## Finishing

The Climax menu lists the ways to finish (`intimacyFinish`) that fit what's going on: the running activity and who
leads it, both bodies, and (for `zone:`) what the one finishing reaches in the position. How much comes out is the
character's reservoir (`LewdReservoirSystem.TryTake`); `release` decides where it goes: `Inside` (stays in the
partner as `LewdFilledComponent`, leaks onto the floor over time, overflows past 40u), `Mouth` (5u swallowed, the
rest spills; a big load can make them sputter), `On` (`LewdMessComponent`: shows on examine for 15 minutes; a lot
drips or floods onto the floor), `Self`, or `None` (held back at the edge). Lines are picked by amount
(`-small/-normal/-large/-huge`). "Together" asks the partner to come at the same moment.

Activities whose anatomy lines fit two different ways for these bodies (oral on someone with a cock and a pussy) get a
button per version (`intimacy-variant-<activity>-<key>` names it).

## Depth

While a cock is inside one of the two (an anatomy line with `penetrator: Lead|Partner`, `into: Body|Mouth`), one of
them decides how deep: tip, shallow, deep, hilt (a mouth: down the throat) and knot (a knotted cock, never a mouth).
Who decides: a Dominant partner over one who isn't; else the side of the position with `decidesDepth: true` (riding,
on top, behind, pinning, lifting); else whoever leads. The other one's clicks ask for it instead (a line and a popup).
Lines (`IntimacySystem.Depth.cs`): running `intimacy-activity-<id>-<anatomy>-<depth>[-<cock feature>]-N` and
`-<depth>-partner-N` (here the knot depth is `tied`, as `-knot-` already means a knotted cock at any depth); changing `...-depth-<depth>-<giving|taking>-N`, `intimacy-depth-<body|mouth>-<depth>-<role>-N`,
`intimacy-depth-unknot-<role>-N`; asking `intimacy-depth-ask-...`; finishing `intimacy-finish-depth-<kind>-<depth>[-<amount>]-N`;
climaxing `intimacy-climax-depth-<kind>-<depth>-<role>-N`. Text: `intimacy-depth.ftl`, `intimacy-depth-moments.ftl`.

## The panel

Text first, colour-coded: touch pink, together red, positions violet, climax hot pink, group teal, you gold. Your
stance and mood are two dropdowns in a strip at the top (a mood also sets the feeling of your touches: `intent:` on
the mood); what's happening now (pace and depth meters, climax menu, stop) is pinned above the tabs while it runs;
two tabs below: Touch (firmness meter, the part picked on the body and what can be done to it) and Together (things to
do, positions as tiles with category filters, a side picker for positions with two sides), plus Group with three or
more. Parts are picked on the body only: names show near the mouse, the wheel switches between overlapping parts,
parts out of view show as small buttons under it. Descriptions are tooltips. A few small obvious buttons carry a colour
icon from `intimacy_icons.rsi` (Twemoji, CC-BY 4.0, only the icons used; `IntimacyStyle.Icon` looks them up by emoji).

## Right now

The bottom of the panel has a "Right now" card beside the narration (`IntimacySystem.Now.cs`, lines in
`IntimacyUiState.Now`): the position and your side, what's running (who leads, pace, depth), each person's latest touch
for 12 seconds, a climax for 30 seconds, and in a group what the other pairs are doing. Stance and mood aren't repeated
(they show by each name). Text: `intimacy-now-*` in `intimacy-ui.ftl`.

## Station AI holograms

A station AI takes part through the character hologram it projects at a holopad (`_ClawCommand/Silicons/StationAi`).
Every session, panel and rule works with **bodies**; the system maps once at its edges: `Body(uid)` turns the AI's
brain into its walking hologram (messages from the AI's player are remapped before the handlers run), and `Player(uid)`
turns a hologram back into the AI for panels, popups, client settings and the present/awake checks. The hologram carries
a real `HumanoidProfileComponent` (species, sex, age, height, width) and `BodyWeightComponent`, so size and anatomy
work unchanged; its markings come from the character (`TryGetMarkings`: genitals and tails always, underwear only while
it shows). Its hands are always free, nothing it releases is real fluid (the line is told as usual, nothing is left
behind) and anything released into or onto it lands on the floor. No hologram-specific lines.

## Rules that stay in code on purpose

Consent (both panels open), the age limit (18, `ic.intimacy_minimum_age` can only raise it), range, and that only
awake, present player characters take part. Everything a client sends is checked again on the server.

Narration (`ChatSystem.SendIntimacyNarration`) reaches living players who can see the source: as far as an emote
reaches (10 tiles, line of sight), or only 2 tiles if the one causing the line turned that off in their panel
(`ic.intimacy_narration_far`); the sounds carry about as far. Ghosts (observers and admin ghosts) always see it
within 2 tiles, never further. It isn't recorded for replays; the admin log (`LogType.Intimacy`) keeps every line.
