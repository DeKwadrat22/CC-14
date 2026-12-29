# Claw Command - the intimacy panel with more than one partner: the window's portraits, the Group tab, the ways to
# finish, versions of activities for bodies with both, and the two-person positions group arrangements use.
# Group narration is in intimacy-group.ftl, finish narration in intimacy-finish.ftl.

## Joining and leaving.

intimacy-group-joined = {CAPITALIZE(THE($user))} joins you.
intimacy-group-left = {CAPITALIZE(THE($user))} isn't with the group any more.
intimacy-group-ended = {$what} is over: the group changed.
intimacy-invite-popup-group = {CAPITALIZE(THE($user))} wants to join you.
intimacy-invite-chat-group = {CAPITALIZE(THE($user))} wants to join your intimate moment. To let them in, press their name at the top of your intimacy panel (or examine them and press the heart). To decline, just ignore it.
intimacy-too-many-panels = You already have the panel open on three people.
intimacy-group-full = That would make more than {$max} of you.

## In a group: closing clauses on touches, about the others. $other is the third person.

intimacy-group-flourish-busy-1 = , even as {THE($other)} keeps {OBJECT($target)} busy
intimacy-group-flourish-busy-2 = , while {THE($other)} is still working {OBJECT($target)} over
intimacy-group-flourish-busy-3 = , catching {POSS-ADJ($target)} gasp as {THE($other)} hits just the right spot
intimacy-group-flourish-busy-4 = , sharing a hungry look with {THE($other)} over {POSS-ADJ($target)} shoulder
intimacy-group-flourish-busy-5 = , adding to everything {THE($other)} is already doing to {OBJECT($target)}
intimacy-group-flourish-self-busy-1 = , never missing a beat with {THE($other)}
intimacy-group-flourish-self-busy-2 = , without slowing down for {THE($other)} one bit
intimacy-group-flourish-self-busy-3 = , one hand for {THE($target)} and the rest of {REFLEXIVE($user)} for {THE($other)}
intimacy-group-flourish-self-busy-4 = , breathless from {THE($other)} and greedy for more

## Window.

intimacy-ui-title-group = Intimacy - {$name} and {$count ->
    [1] one more
   *[other] {$count} more
}
intimacy-ui-partners = With:
intimacy-ui-tab-group = Group
intimacy-ui-you = you
intimacy-ui-chip-connected = Together. Click to see them.
intimacy-ui-chip-waiting = Waiting for them to open the panel on you too.
intimacy-ui-chip-asks = {$name} (asks you)
intimacy-ui-chip-close = Let go of just them: it ends for both of you, and everyone else stays.
intimacy-ui-chip-invite = + {$name}
intimacy-ui-chip-invite-tooltip = {$name} opened the panel on you. Click to open it back and let them in.
intimacy-ui-chip-link = + {$name}
intimacy-ui-chip-link-tooltip = {$name} is with your group but not with you yet. Click to open the panel on them; they have to open it back.

## Together tab.

intimacy-ui-activity-variant = {$activity}: {$variant}
intimacy-ui-running-grouped = {$text} · group
intimacy-ui-finish = Choose how you climax:
intimacy-ui-finish-hint = Clicking one makes you climax that way, right away.
intimacy-ui-finish-button-tooltip = Climax now: {$finish}. {$description}
intimacy-ui-climax-open = Climax...
intimacy-ui-climax-close = Hide climax
intimacy-ui-climax-open-tooltip = Show the ways you can climax right now.
intimacy-ui-together = Together
intimacy-ui-together-tooltip = Ask them to come with you, at the same moment. They choose by accepting.
intimacy-proposal-together-mine = You're right at the edge and want to come together ({$finish}).
intimacy-proposal-together-theirs = {CAPITALIZE(THE($user))} is right at the edge and wants to come together with you ({$finish}). Will you let go with them?

## Group tab.

intimacy-ui-group-members = Everyone here
intimacy-ui-group-member-with-you = with you
intimacy-ui-group-member-waiting = waiting for them to open it back on you
intimacy-ui-group-member-not-linked = not with you yet
intimacy-ui-group-member-asks = wants to join you
intimacy-ui-group-open = Open on them
intimacy-ui-group-let-in = Let them in
intimacy-ui-group-watching = watching from close by
intimacy-ui-group-activities = Together, all at once
intimacy-ui-group-activities-later = after you arrange yourselves (below)
intimacy-ui-group-climax-hint = To finish: Climax... at the top, with whoever's portrait is picked.
intimacy-ui-group-watcher-locked = Only people with a place in it set the pace.
intimacy-ui-group-wait-proposal = One question at a time: answer, or wait for, the one above first.
intimacy-ui-group-link = {$lead} with {$partner}: {$activity}
intimacy-ui-arrangements = Arrange yourselves
intimacy-ui-arrangements-none = Arrangements need three of you.
intimacy-ui-arrangement-current = Now: {$arrangement}. {$cast}
intimacy-ui-arrangement-now = (now)
intimacy-ui-leave-arrangement = Everyone ease out
intimacy-ui-propose-group = Suggest to everyone
intimacy-ui-propose-group-tooltip = Ask everyone with a place in it: it starts once they all say yes.
intimacy-ui-your-place = Your place:
intimacy-ui-your-place-tooltip = Take this place; where everyone else goes follows below.
intimacy-ui-swap-others = Swap others ({$index}/{$count})
intimacy-ui-swap-others-tooltip = Another way of placing everyone else, with you staying where you are.
intimacy-ui-casting-you = you: {$slot}
intimacy-ui-casting-other = {$name}: {$slot}
intimacy-ui-casting-you-watch = you watch
intimacy-ui-casting-watch = {$name} watches

intimacy-group-proposal-mine = You suggested {$what}.
intimacy-group-proposal-theirs = {$user} suggests {$what}.
intimacy-group-proposal-waiting = Waiting for: {$waiting}
intimacy-group-proposal-wait = Wait until everyone has answered {THE($user)}'s suggestion.
intimacy-group-proposal-declined = {CAPITALIZE(THE($target))} said no to {$what}.
intimacy-group-proposal-expired = Not everyone answered in time: {$what}.
intimacy-group-proposal-dropped = The suggestion ({$what}) lapsed: the group changed.

## Why something can't happen in a group.

intimacy-blocked-arrangement = You're placed by the group's arrangement ({$arrangement}). Ease out of it in the Group tab first.
intimacy-blocked-group-activity = This is part of what the whole group is doing: change it in the Group tab.
intimacy-blocked-posture-self = You're in {$position} with {THE($other)}; that doesn't fit with this.
intimacy-blocked-posture-partner = {CAPITALIZE(THE($target))} is in {$position} with {THE($other)}; that doesn't fit with this.
intimacy-arr-blocked-size = It takes at least {$count} of you.
intimacy-arr-blocked-link-you = You and {THE($target)} would be together in it, but haven't opened the panel on each other.
intimacy-arr-blocked-link = {CAPITALIZE(THE($a))} and {THE($b)} would be together in it, but haven't opened the panel on each other.
intimacy-arr-blocked-pair = {CAPITALIZE(THE($a))} and {THE($b)} don't fit those places as they are.
intimacy-arr-blocked-changed = Things changed; try again.
intimacy-gact-blocked-arrangement = Arrange yourselves first.
intimacy-gact-blocked-watcher = You're watching this one; take a place in the arrangement to join in.
intimacy-gact-blocked-place = Nobody here can do that part.

## Versions of an activity for bodies that fit more than one (shown after its name, from the one suggesting it).

intimacy-variant-penis = their cock
intimacy-variant-vagina = their pussy
intimacy-variant-vaginal = cock in pussy
intimacy-variant-taken = their cock in you
intimacy-variant-scissor = pussy to pussy
intimacy-variant-makelove-vaginal = your cock in their pussy
intimacy-variant-makelove-taken = their cock in your pussy
intimacy-variant-makelove-scissor = scissoring, pussy to pussy
intimacy-variant-makelove-penis = your cock in them
intimacy-variant-ride-vaginal = riding their cock with your pussy
intimacy-variant-ride-penis = riding their cock
intimacy-variant-anal-penis = your cock
intimacy-variant-titfuck-penis = their cock
intimacy-variant-sixtynine-penis = with their cock
intimacy-variant-sixtynine-vagina = with their pussy
intimacy-variant-worship-penis = worship their cock
intimacy-variant-worship-vagina = worship their pussy
intimacy-variant-handpleasure-penis = stroke their cock
intimacy-variant-handpleasure-vagina = finger their pussy
intimacy-variant-oral-penis = suck their cock
intimacy-variant-oral-vagina = eat their pussy

## Two-person positions inside group arrangements (never offered to a couple).

intimacy-category-group = Group
intimacy-pos-name-groupnear = Close by
intimacy-pos-desc-groupnear = Across from each other in the group, near enough to touch and kiss.
intimacy-role-groupnear = close by
intimacy-pos-name-groupallfoursfacing = On all fours, facing
intimacy-pos-desc-groupallfoursfacing = One on all fours, the other kneeling right in front of their face.
intimacy-role-kneelingbeforethem = one kneeling in front of them
intimacy-pos-name-grouppressedclose = Pressed close
intimacy-pos-desc-grouppressedclose = Standing chest to chest, bodies flush.
intimacy-role-pressedclose = pressed close
intimacy-pos-name-groupsidebysidekneeling = Kneeling side by side
intimacy-pos-desc-groupsidebysidekneeling = Kneeling shoulder to shoulder, close enough to kiss.
intimacy-role-kneelingbeside = kneeling beside them
intimacy-pos-name-groupbetweenlegs = Between their legs
intimacy-pos-desc-groupbetweenlegs = One lies back, the other kneels between their spread thighs.
intimacy-role-betweenlegs = one between their legs
intimacy-pos-name-groupatthehead = At their head
intimacy-pos-desc-groupatthehead = One lies back, the other kneels at their head.
intimacy-role-atthehead = one at their head
intimacy-pos-name-groupfacingastride = Face to face astride
intimacy-pos-desc-groupfacingastride = Both sitting astride someone, facing each other.
intimacy-role-facingastride = astride, facing them
intimacy-pos-name-groupchain = In a ring
intimacy-pos-desc-groupchain = Lying in a ring, one's mouth at the other's hips.
intimacy-role-chainmouth = mouth at their hips
intimacy-role-chainhips = hips at their mouth
intimacy-pos-name-grouplyingsidebyside = Lying side by side
intimacy-pos-desc-grouplyingsidebyside = Lying next to each other, close enough to kiss.
intimacy-role-lyingbeside = lying beside them
intimacy-pos-name-grouphuddle = Huddled close
intimacy-pos-desc-grouphuddle = Standing in a close knot with the others.
intimacy-role-huddle = huddled close
intimacy-pos-name-groupkneelbeforeseated = Kneeling before them, seated
intimacy-pos-desc-groupkneelbeforeseated = One sits, the other kneels between their knees.
intimacy-role-seatedabove = one sitting above them
