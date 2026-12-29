## Claw Command - intimacy panel: buttons, names, and why things can't be done.

intimacy-verb-text = Intimacy
intimacy-verb-message = Open the intimacy panel on them. Nothing happens until they open it on you too.
intimacy-verb-too-far = You need to be right next to them.

intimacy-narration-wrap = [font size=11][italic][color=#FFC2DD]{$message}[/color][/italic][/font]

intimacy-connected = You and {THE($partner)} are close now.
intimacy-ended-by-partner = {CAPITALIZE(THE($partner))} drew back from the moment.
intimacy-ended-reason = The moment with {THE($partner)} ended: {$reason}
intimacy-ended-too-far = You drifted too far apart.
intimacy-invite-popup = {CAPITALIZE(THE($user))} wants to be close to you.
intimacy-invite-chat = {CAPITALIZE(THE($user))} is inviting you to an intimate moment. To accept, examine them and press the heart. To decline, just ignore it.

intimacy-disabled = Intimacy is turned off on this server.
intimacy-not-eligible = {CAPITALIZE(THE($target))} can't take part in this.
intimacy-not-present = {CAPITALIZE(THE($target))} isn't really here right now.
intimacy-not-awake = {CAPITALIZE(THE($target))} needs to be awake and well for this.
intimacy-inside-something = {CAPITALIZE(THE($target))} can't be reached in there.
intimacy-busy = {CAPITALIZE(THE($target))} is already sharing a moment with someone else.
intimacy-already-busy = You're already sharing a moment with {THE($partner)}. Close that panel first.

intimacy-waiting = Waiting for {THE($target)} to open the panel on you too. They've been told.
intimacy-waiting-elsewhere = {CAPITALIZE(THE($target))} has the panel open on someone else.
intimacy-waiting-no-invites = {CAPITALIZE(THE($target))} isn't taking invitations right now, but can still open the panel on you.

intimacy-covering-generic = mask
intimacy-through = {" "}through {POSS-ADJ($target)} {$clothing}

intimacy-blocked-hands-bound = Your hands aren't free.
intimacy-blocked-hands-full = Your hands are full.
intimacy-blocked-own-mouth = Your mouth is covered.
intimacy-blocked-no-tail = You don't have a tail.
intimacy-blocked-own-shoes = Your {$shoes} have to come off first (socks are fine).
intimacy-blocked-reach-hands = You can't reach that with your hands from here.
intimacy-blocked-reach-mouth = You can't reach that with your mouth from here.
intimacy-blocked-reach-body = You can't press against that from here.
intimacy-blocked-reach-tail = Your tail can't reach that from here.
intimacy-blocked-reach-feet = Your feet can't reach that from here.
intimacy-blocked-partner-mouth = {CAPITALIZE(POSS-ADJ($target))} {$clothing} is in the way.
intimacy-blocked-covered = You'd have to get past the {$clothing} first.
intimacy-blocked-seat-self = You need to be sitting first: buckle into a chair, bench or bed.
intimacy-blocked-seat-partner = {CAPITALIZE(THE($target))} needs to be sitting first.
intimacy-blocked-wall-self = You need a wall right behind you.
intimacy-blocked-wall-partner = {CAPITALIZE(THE($target))} needs a wall right behind them.
intimacy-blocked-activity-lead = Only the {$role} can start this.
intimacy-blocked-activity-angle-front = You need to face each other.
intimacy-blocked-activity-angle-back = You need to be behind them.
intimacy-blocked-activity-angle-side = You need to be beside them.
intimacy-blocked-activity-running = Already happening.
intimacy-blocked-climax-activity = Only during something more heated.
intimacy-blocked-climax-recovering = You need a moment to recover first.

intimacy-turn-failed = {CAPITALIZE(THE($target))} can't be turned right now.

intimacy-proposal-popup = {CAPITALIZE(THE($user))} suggests: {$what}.
intimacy-proposal-answer-first = Answer their suggestion first.
intimacy-proposal-declined = {CAPITALIZE(THE($target))} would rather not.
intimacy-proposal-too-soon = Just a moment before the next suggestion.
intimacy-proposal-expired = {CAPITALIZE(THE($target))} didn't answer in time.
intimacy-auto-accepted = Auto-accepted: {$what}.
intimacy-auto-accepted-together = coming together with {THE($user)}
intimacy-proposal-position-mine-symmetric = You suggested: {$position}. Waiting for an answer...
intimacy-proposal-position-theirs-symmetric = {CAPITALIZE(THE($user))} suggests: {$position}.
intimacy-proposal-position-mine = You suggested {$position}: you as the {$role}, {THE($target)} as the {$other}. Waiting for an answer...
intimacy-proposal-position-theirs = {CAPITALIZE(THE($user))} suggests {$position}: you as the {$role}, {OBJECT($user)} as the {$other}.
intimacy-proposal-activity-mine = You suggested: {$activity}. Waiting for an answer...
intimacy-proposal-activity-theirs = {CAPITALIZE(THE($user))} suggests: {$activity}.

## Window

intimacy-ui-title = Intimacy - {$name}
intimacy-ui-tab-touch = Touch
intimacy-ui-tab-positions = Positions
intimacy-ui-tab-together = Together
intimacy-ui-tab-you = You
intimacy-ui-firmness = Firmness
intimacy-ui-intent = Intent
intimacy-ui-all-zones = Everywhere on them:
intimacy-ui-stance = Your stance towards them
intimacy-ui-mood = Your mood
intimacy-ui-voice = Your voice
intimacy-ui-consent-hint = Nothing happens until both of you have this panel open on each other. Closing it, or stepping apart, ends it for both of you at once. Positions and activities always need the other's yes. You can have it open on up to three people at once: everyone you open it on, who opens it back, joins one group, and anything the group does together needs a yes from everyone in it. The x next to someone's portrait lets go of just them.
intimacy-ui-turn = Turn them around
intimacy-ui-leave-position = Ease out of it
intimacy-ui-accept = Accept
intimacy-ui-decline = Decline
intimacy-ui-withdraw = Take it back
intimacy-ui-always-accept = Always accept
intimacy-ui-always-accept-tooltip = Accept this, and turn on auto-accept: everything partners suggest from now on starts without asking you, group arrangements and coming together included (you're told each time). It stays on, saved, until you switch it off at the top of the panel.
intimacy-ui-stop = Stop
intimacy-ui-stop-everyone = Stop for everyone
intimacy-ui-climax = Climax
intimacy-ui-climax-tooltip = Let go.
intimacy-ui-auto-react = React on my own (sounds and short lines) when touched
intimacy-ui-invites = Tell me when someone opens this panel on me
intimacy-ui-auto-accept = Say yes to everything partners suggest
intimacy-ui-auto-accept-tooltip = Positions, activities, coming together, group arrangements and asks for more or less depth start right away, without an Accept from you; a popup tells you each time. Partners still need the panel open on each other, and you can stop or leave anything at any time.
intimacy-ui-auto-accept-chip-on = Auto-accept: on
intimacy-ui-auto-accept-chip-off = Auto-accept: off
intimacy-ui-auto-accept-chip-tooltip = On: everything partners suggest starts without asking you, group arrangements and coming together included (a popup tells you each time). Off: you answer each one. Click to switch; it's saved.
intimacy-ui-narration-far = Let people further away read what I do (emote range)
intimacy-ui-narration-far-tooltip = On: anyone who can see you, up to 10 tiles away, reads the lines you cause. Off: only people right beside you (2 tiles), like a subtle message.
intimacy-ui-narration-far-hint = Each of you decides for the lines you cause, so your partner's choice can differ. Ghosts only see them when they're right beside you.
intimacy-ui-status-none = No stance or mood set
intimacy-ui-position-none = Not together yet
intimacy-ui-position-role = {$position} (you: {$role})
intimacy-ui-hover-hint = Hover for names · click a part to touch it
intimacy-ui-hover-waiting = Waiting for them...
intimacy-ui-hover-unreachable = {$part}: out of reach from here
intimacy-ui-hover-covered = {$part}: through the {$clothing}
intimacy-ui-pick-zone = Pick a place on them: on their body, or by name below.
intimacy-ui-covered = Covered by: {$clothing}
intimacy-ui-waiting-short = Waiting for them to open the panel on you.
intimacy-ui-zone-unreachable = Out of reach in this position.
intimacy-ui-current-position = Now: {$position}
intimacy-ui-propose = Suggest
intimacy-ui-propose-as = Suggest, you as the {$role}
intimacy-ui-propose-you = Suggest, you as:
intimacy-ui-propose-as-tooltip = Suggest {$position}: you as the {$role}, {$partner} as the {$other}.
intimacy-ui-propose-symmetric-tooltip = Suggest {$position} to {$partner}.
intimacy-ui-position-current = You're already in this.
intimacy-ui-running-you = {$activity}: you lead
intimacy-ui-running-partner = {$activity}: {$partner} leads
intimacy-ui-no-activities = Nothing to do together fits this position. Try another one under Positions.

## How the partner measures up (shown under their name)

intimacy-ui-size = {$height} cm, {$weight} kg · {$compare}
intimacy-ui-size-same = about your size
intimacy-ui-size-one = {$a} than you
intimacy-ui-size-and = {$a} and {$b} than you
intimacy-ui-size-but = {$a} but {$b} than you
intimacy-ui-size-height = { $word ->
    [towering] far taller
    [much-taller] much taller
    [taller] taller
    [shorter] shorter
    [much-shorter] much shorter
   *[dwarfed] far shorter
}
intimacy-ui-size-weight = { $word ->
    [massive] far heavier
    [much-heavier] much heavier
    [heavier] heavier
    [lighter] lighter
    [much-lighter] much lighter
   *[featherweight] far lighter
}
intimacy-ui-size-play-open = · size play
intimacy-ui-size-play-locked = · size play (locked)
intimacy-ui-size-play-open-tooltip = Open to you two because of how you compare in height and weight.
intimacy-ui-size-play-locked-tooltip = Depends on how you two compare in height and weight. Hover over its buttons to see what it needs.

intimacy-means-hands = With your hands
intimacy-means-mouth = With your mouth
intimacy-means-body = With your body
intimacy-means-tail = With your tail
intimacy-means-feet = With your feet (they need to be bare)

intimacy-firmness-name-gentle = Gentle
intimacy-firmness-desc-gentle = Feather-light, careful, tender.
intimacy-firmness-name-firm = Firm
intimacy-firmness-desc-firm = Sure and steady, with some weight behind it.
intimacy-firmness-name-rough = Rough
intimacy-firmness-desc-rough = Eager and insistent, still wanted.

intimacy-intent-name-tender = Tender
intimacy-intent-desc-tender = Loving and unhurried.
intimacy-intent-name-teasing = Teasing
intimacy-intent-desc-teasing = Holding back, leaving them wanting.
intimacy-intent-name-playful = Playful
intimacy-intent-desc-playful = Light, grinning, a little cheeky.
intimacy-intent-name-hungry = Hungry
intimacy-intent-desc-hungry = Wanting more, and showing it.

intimacy-stance-name-none = No stance
intimacy-stance-desc-none = Just yourself.
intimacy-stance-name-dominant = Dominant
intimacy-stance-desc-dominant = You take the lead and set the terms.
intimacy-stance-name-submissive = Submissive
intimacy-stance-desc-submissive = You follow their lead and like it that way.
intimacy-stance-name-switch = Switch
intimacy-stance-desc-switch = Either, as the moment takes you.

intimacy-mood-name-neutral = Calm
intimacy-mood-desc-neutral = Nothing in particular.
intimacy-mood-name-aloof = Cold
intimacy-mood-desc-aloof = Cool and composed, hard to impress. You react less.
intimacy-mood-name-playful = Playful
intimacy-mood-desc-playful = Giggly and up for mischief.
intimacy-mood-name-shy = Flustered
intimacy-mood-desc-shy = Shy and blushing, but very much into it.
intimacy-mood-name-inheat = In heat
intimacy-mood-desc-inheat = Needy and eager. You react more, and louder.
intimacy-mood-name-atpeak = At the peak
intimacy-mood-desc-atpeak = Right on the edge. Everything hits hard.
intimacy-mood-name-yielding = Yielding
intimacy-mood-desc-yielding = Melting, surrendering to it, gladly.
intimacy-mood-name-devoted = Devoted
intimacy-mood-desc-devoted = Adoring, wholly theirs for the moment.
intimacy-mood-name-afterglow = Afterglow
intimacy-mood-desc-afterglow = Spent and content.

intimacy-pace-name-slow = Slow
intimacy-pace-name-steady = Steady
intimacy-pace-name-fast = Fast
intimacy-pace-name-frantic = Frantic

## The panel's layout (icons and meters).
intimacy-ui-pace = Pace
intimacy-ui-off-view = Out of view:
intimacy-ui-touch-hint = On {$name} at the left, every part shows its name under the mouse: click one to touch it, and scroll where parts overlap. Greyed-out parts are out of reach from here (try another position).
intimacy-ui-hover-overlap = {$text}   (scroll: {$count} parts here)
intimacy-ui-section-activities = Things to do together
intimacy-ui-blocked-hint = Greyed out: hover over one to see why.
intimacy-ui-positions-blocked = Not possible right now (hover over one to see why):
intimacy-ui-section-positions = Positions
intimacy-ui-you-title = You
intimacy-ui-stance-prefix = {""}Stance:{" "}
intimacy-ui-mood-prefix = {""}Mood:{" "}
intimacy-ui-settings-tooltip = Settings
intimacy-ui-consent-short = How consent works here (hover for the rules)
intimacy-category-short-standing = Standing
intimacy-category-short-kneeling = Kneeling
intimacy-category-short-sitting = Sitting
intimacy-category-short-lying = Lying
intimacy-category-short-lifted = Lifted
intimacy-category-short-size = Size play
intimacy-category-short-feet = Feet
intimacy-category-short-group = Group
intimacy-ui-category-all = All
intimacy-ui-pick-side = {$position}: which side do you take?
intimacy-ui-cancel = Cancel

## Leaving, and drifting apart.
intimacy-ui-leave-question = Leave everyone? Closing ends things with all of them.
intimacy-ui-leave-question-tooltip = To let go of just one person, use the × next to their portrait at the top. Closing the panel again leaves everyone.
intimacy-ui-leave-all = Leave everyone
intimacy-ui-leave-stay = Stay
intimacy-ui-drifting = Too far apart: step closer to {THE($target)}, or it ends in a moment.
intimacy-ui-chip-drifting = {$name} (step closer)

## Coming together: the one asked picks how they finish.
intimacy-ui-accept-together-any = Just let go
intimacy-ui-accept-together-any-tooltip = Come with them, whichever way fits first. Or pick how, above.
intimacy-ui-together-finish-tooltip = Come with them: {$finish}. {$description}

## How deep (while a cock is inside one of them, or in a mouth).
intimacy-ui-depth = Depth
intimacy-depth-name-tip = Just the tip
intimacy-depth-name-shallow = Shallow
intimacy-depth-name-deep = Deep
intimacy-depth-name-hilt = To the hilt
intimacy-depth-name-knot = Knotted
intimacy-depth-name-mouth-hilt = Down the throat
intimacy-ui-depth-you-dominant = You decide how deep: you're in charge.
intimacy-ui-depth-you-position = You decide how deep: you're the {$role}.
intimacy-ui-depth-you-lead = You decide how deep: you're leading.
intimacy-ui-depth-other-dominant = {$name} is in charge and decides how deep. Click a depth to ask for it.
intimacy-ui-depth-other-position = {$name} decides how deep as the {$role}. Click a depth to ask for it.
intimacy-ui-depth-other-lead = {$name} leads this and decides how deep. Click a depth to ask for it.
intimacy-ui-depth-ask-popup = {CAPITALIZE(THE($user))} asks for it: {$depth}.
intimacy-ui-depth-ask-tooltip = Ask for it: {$depth}

intimacy-category-standing = Standing
intimacy-category-kneeling = Kneeling
intimacy-category-sitting = Sitting
intimacy-category-lying = Lying down
intimacy-category-lifted = Lifted and carried
intimacy-category-size = Size play
intimacy-category-feet = Feet and paws

## Body zones (as they appear in "Alex's ...")

intimacy-zone-hair = hair
intimacy-zone-ears = ears
intimacy-zone-face = face
intimacy-zone-lips = lips
intimacy-zone-muzzle = muzzle
intimacy-zone-neck = neck
intimacy-zone-nape = nape
intimacy-zone-shoulders = shoulders
intimacy-zone-arms = arms
intimacy-zone-hands = hands
intimacy-zone-chest = chest
intimacy-zone-breasts = breasts
intimacy-zone-belly = belly
intimacy-zone-waist = waist
intimacy-zone-back = back
intimacy-zone-lowerback = lower back
intimacy-zone-hips = hips
intimacy-zone-rear = rear
intimacy-zone-groin = groin
intimacy-zone-thighs = thighs
intimacy-zone-feet = feet
intimacy-zone-tail = tail

## Actions

intimacy-action-caress = Caress
intimacy-action-stroke = Stroke
intimacy-action-trace = Trace
intimacy-action-squeeze = Grab
intimacy-action-massage = Massage
intimacy-action-tease = Tease
intimacy-action-cup = Cup
intimacy-action-pullclose = Pull close
intimacy-action-scritch = Scritch
intimacy-action-tickle = Tickle
intimacy-action-tug = Tug
intimacy-action-swat = Swat
intimacy-action-hold = Hold
intimacy-action-kiss = Kiss
intimacy-action-lick = Lick
intimacy-action-nibble = Nibble
intimacy-action-nuzzle = Nuzzle
intimacy-action-whisper = Whisper
intimacy-action-lovebite = Love bite
intimacy-action-pressclose = Press against
intimacy-action-grindagainst = Grind against
intimacy-action-tailwrap = Tail wrap
intimacy-action-tailtease = Tail tease
intimacy-action-tend = Tend
intimacy-action-knead = Knead
intimacy-action-footsie = Footsie
intimacy-action-footpress = Press a foot
intimacy-action-foottease = Tease with feet

## Positions

intimacy-pos-name-close = Close together
intimacy-pos-desc-close = Standing near, free to move around them. Turn them around, or step behind them, to reach the other side.
intimacy-role-close = partner

intimacy-pos-name-embrace = Embrace
intimacy-pos-desc-embrace = Face to face and pressed together, arms around each other.
intimacy-role-embrace = partner

intimacy-pos-name-slowdance = Slow dance
intimacy-pos-desc-slowdance = Holding each other close, swaying to music only you two hear.
intimacy-role-dancer = dancer

intimacy-pos-name-holdfrombehind = Hold from behind
intimacy-pos-desc-holdfrombehind = One wraps their arms around the other from behind.
intimacy-role-behind = one behind
intimacy-role-held = one held

intimacy-pos-name-againstwall = Against the wall
intimacy-pos-desc-againstwall = One pins the other against a wall, face to face. Needs a wall behind the one pinned.
intimacy-role-pinning = one pinning
intimacy-role-pinned = one pinned

intimacy-pos-name-kneelingbefore = Kneeling before
intimacy-pos-desc-kneelingbefore = One kneels in front of the other.
intimacy-role-kneeling = one kneeling
intimacy-role-standingover = one standing

intimacy-pos-name-allfours = On all fours
intimacy-pos-desc-allfours = One on hands and knees, the other kneeling close behind.
intimacy-role-allfours = one on all fours

intimacy-pos-name-lapfacing = In their lap, facing
intimacy-pos-desc-lapfacing = One sits, the other settles into their lap face to face. The one sitting needs a seat.
intimacy-role-seated = one sitting
intimacy-role-inlap = one in their lap

intimacy-pos-name-lapfacingaway = In their lap, facing away
intimacy-pos-desc-lapfacingaway = One sits, the other settles back into their lap. The one sitting needs a seat.

intimacy-pos-name-lappillow = Head in their lap
intimacy-pos-desc-lappillow = One sits, the other lies down with their head in their lap. The one sitting needs a seat.
intimacy-role-resting = one resting

intimacy-pos-name-cuddle = Cuddling
intimacy-pos-desc-cuddle = Lying down face to face, tangled up together.
intimacy-role-cuddle = partner

intimacy-pos-name-spooning = Spooning
intimacy-pos-desc-spooning = Lying on your sides, one curled up behind the other.
intimacy-role-bigspoon = big spoon
intimacy-role-littlespoon = little spoon

intimacy-pos-name-ontop = On top
intimacy-pos-desc-ontop = One lies back, the other settles over them, face to face.
intimacy-role-ontop = one on top
intimacy-role-beneath = one beneath

intimacy-pos-name-astride = Astride
intimacy-pos-desc-astride = One lies back, the other sits astride their hips.
intimacy-role-astride = one astride

intimacy-pos-name-betweenthighs = Between their thighs
intimacy-pos-desc-betweenthighs = One lies back, the other settles low between their thighs.
intimacy-role-between = one between their thighs
intimacy-role-lyingback = one lying back

intimacy-pos-name-toptotail = Top to tail
intimacy-pos-desc-toptotail = Lying head to toe, each with the other's hips close.
intimacy-role-toptotail = partner

intimacy-pos-name-carried = Carried
intimacy-pos-desc-carried = One lifts the other up, legs wrapped around their waist. Whoever lifts can't be much lighter than whoever is lifted.
intimacy-role-lifting = one lifting
intimacy-role-carried = one carried

intimacy-pos-name-liftedagainstwall = Lifted against the wall
intimacy-pos-desc-liftedagainstwall = Held up against a wall, legs wrapped around them; the wall takes some of the weight. Needs a wall behind the one lifted.
intimacy-role-holdingup = one holding them up
intimacy-role-pinnedup = one pinned up

intimacy-pos-name-cradled = Swept off their feet
intimacy-pos-desc-cradled = Carried in their arms, one arm under the back and one under the knees.
intimacy-role-carrying = one carrying
intimacy-role-cradled = one carried

intimacy-pos-name-overtheshoulder = Over the shoulder
intimacy-pos-desc-overtheshoulder = Slung over a shoulder and carried off, rear in the air. Whoever carries can't be much lighter than whoever is carried.
intimacy-role-shouldering = one carrying them
intimacy-role-slungover = one slung over

intimacy-pos-name-ontheshoulders = Up on their shoulders
intimacy-pos-desc-ontheshoulders = Lifted onto their shoulders, thighs around their head, for some very devoted attention. Takes someone much heavier underneath.
intimacy-role-ontheirshoulders = one on their shoulders

intimacy-pos-name-upsidedownlift = Upside down
intimacy-pos-desc-upsidedownlift = Held upside down against them, each with the other's hips close: a real feat of strength. Takes someone much heavier, and taller, to hold.
intimacy-role-holdingupsidedown = one holding
intimacy-role-upsidedown = one upside down

intimacy-pos-name-kneelingeyetoeye = Kneeling to their level
intimacy-pos-desc-kneelingeyetoeye = Someone far taller kneels down, and at last you're eye to eye.
intimacy-role-kneelingtall = one kneeling
intimacy-role-standingclose = one standing

intimacy-pos-name-dancingonfeet = Dancing on their feet
intimacy-pos-desc-dancingonfeet = Standing on their feet while they dance you around. Needs a taller, heavier dancer.
intimacy-role-ontheirfeet = one on their feet

intimacy-pos-name-perchedonknee = Perched on their knee
intimacy-pos-desc-perchedonknee = Small enough to sit on just one knee of someone much bigger. The one sitting needs a seat.
intimacy-role-perched = one perched

intimacy-pos-name-thighride = Riding their thigh
intimacy-pos-desc-thighride = Someone big lies back; someone smaller straddles one thigh and rides it.
intimacy-role-ridingthigh = one riding

intimacy-pos-name-ontheirchest = On their chest
intimacy-pos-desc-ontheirchest = Someone much bigger lies back, and someone much smaller stretches out on top of their chest.
intimacy-role-pillow = one underneath
intimacy-role-onchest = one on their chest

intimacy-pos-name-caged = Caged beneath them
intimacy-pos-desc-caged = Someone much bigger braces over someone much smaller, covering them completely.
intimacy-role-caging = one above
intimacy-role-cagedbeneath = one beneath

intimacy-pos-name-cuppedinhands = Held in their hands
intimacy-pos-desc-cuppedinhands = So small next to them that they can lift you up in their cupped hands. Takes a truly huge size difference.
intimacy-role-holdinghands = one holding
intimacy-role-cupped = one held

intimacy-pos-name-feetinlap = Feet in their lap
intimacy-pos-desc-feetinlap = One sits, the other lies back with their feet up in their lap, ready to be spoiled.
intimacy-role-holdingfeet = one holding their feet
intimacy-role-feetup = one with their feet up

intimacy-pos-name-attheirfeet = At their feet
intimacy-pos-desc-attheirfeet = One sits enthroned, the other kneels at their feet. The one sitting needs a seat.
intimacy-role-attheirfeet = one at their feet
intimacy-role-enthroned = one enthroned

## Activities

intimacy-activity-name-makeout = Make out
intimacy-activity-desc-makeout = Kiss, and keep kissing.
intimacy-activity-name-sway = Sway together
intimacy-activity-desc-sway = Dance slowly, close.
intimacy-activity-name-snuggle = Snuggle
intimacy-activity-desc-snuggle = Just hold each other.
intimacy-activity-name-pamper = Pamper
intimacy-activity-desc-pamper = Stroke their hair and spoil them while they rest.
intimacy-activity-name-grind = Grind
intimacy-activity-desc-grind = Move against each other.
intimacy-activity-name-makelove = Make love
intimacy-activity-desc-makelove = Take each other, at whatever pace you both want.
intimacy-activity-name-ride = Ride
intimacy-activity-desc-ride = Set the rhythm from on top.
intimacy-activity-name-worship = Worship
intimacy-activity-desc-worship = Lavish slow, devoted attention on them with your mouth.
intimacy-activity-name-footrub = Foot rub
intimacy-activity-desc-footrub = Rub their feet, or footpaws, until they melt.
intimacy-activity-name-adorefeet = Adore their feet
intimacy-activity-desc-adorefeet = Kisses and devotion for their feet, toes and pads.
intimacy-activity-name-footplay = Footplay
intimacy-activity-desc-footplay = Use your own feet on them, slow and teasing.

## Voices

intimacy-voice-name-moan = Moan
intimacy-voice-name-sigh = Sigh
intimacy-voice-name-gasp = Gasp
intimacy-voice-name-giggle = Giggle
intimacy-voice-name-purr = Purr
intimacy-voice-name-trill = Trill
intimacy-voice-name-chirp = Chirp
intimacy-voice-name-whine = Whine
intimacy-voice-name-mew = Mew
intimacy-voice-name-yip = Yip
intimacy-voice-name-squeak = Squeak
intimacy-voice-name-growl = Growl
intimacy-voice-name-snarl = Snarl
intimacy-voice-name-hiss = Hiss
intimacy-voice-name-chitter = Chitter

## Right now: what's going on at a glance (the panel's summary card).

intimacy-now-title = Right now
intimacy-now-kind-position = Position
intimacy-now-kind-doing = Doing
intimacy-now-kind-touch = Touch
intimacy-now-kind-climax = Climax
intimacy-now-kind-group = Group
intimacy-now-you = You
intimacy-now-position = {$position} · you: {$mine}
intimacy-now-variant = {$activity} ({$variant})
intimacy-now-doing = {$activity} · {$lead} · {$pace}
intimacy-now-doing-depth = {$activity} · {$lead} · {$pace} · {$depth}
intimacy-now-lead-you = you lead
intimacy-now-lead-them = {$name} leads
intimacy-now-nothing = Nothing together yet
intimacy-now-zone-yours = your {$zone}
intimacy-now-zone-theirs = {$name}'s {$zone}
intimacy-now-touch = {$who} → {$where}: {$action}, {$firmness}
intimacy-now-climax = {$who} just came: {$finish}
intimacy-now-edge = {$who} is holding right at the edge
intimacy-now-group = {$a} & {$b}: {$what}
intimacy-now-with = With {$name}: {$text}
intimacy-now-group-doing = {$activity}, {$pace}
