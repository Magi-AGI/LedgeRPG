# Track B: where an encounter plays out (a recorded requirement, not built yet)

Recorded in round 19 (2026-12-11) at the owner's request, for the RPG lane to pick up when the
encounter work resumes. Nothing in this note is implemented. It needs coordination with the
card-game (TCG) lane first, and that coordination has not started.

## The requirement, as the owner stated it

- **An encounter plays out on the map, at the current scale or a finer one.** Which scale depends
  on the encounter: its type or its own encounter scale.
- **Each encounter has its own starting scale**, the scale where it begins.
- **The cards are laid on the map's own hexes.** The hexes the card game lays its cards in are the
  actual RPG map hexes where the encounter takes place, with their terrain and floor, exactly as
  the map has them. The card game does not get a duplicate or abstract board.
- This needs coordination between the RPG lane and the card-game lane. The owner asked to address
  the other open issues first (round 19: the end-turn key, the technical-debt increment, the first
  terrain baseline).

## What the RPG lane has today (round 19, uncommitted working tree)

- The encounter slice (`LedgeRPG/Assets/_Project/Scripts/BrickEncounters.cs`) raises one
  `EncounterRequest` per contact. The request carries:
  - both actor ids;
  - the initiator's cell and the target's cell, as `WalkCell` (chunk column plus floor) on the
    fine walk grid;
  - the turn and the movement mode;
  - the frozen map state (`EncounterResume`).
- **The request has no scale and no footprint.** It does not say at which scale the encounter
  starts, nor which hexes around the contact belong to the encounter.
- No card-game entry point can be called from the RPG yet (`UnavailableEncounterPort`). The map is
  held while an encounter is open, and the RPG's own withdrawal closes it.
- The scale ladders exist: decimal gameplay scales with time tiers, and binary visual steps x1 to
  x128 (`BrickScaleLadder`). A coarse cell owns 2 x 2 x 2 finer ones (`BrickScales`).

## What this will need later (questions, not decisions)

- **Starting scale per encounter.** Where it comes from: the encounter's type, the actors, or the
  card game. How it relates to the scale on screen when contact happens: "the current scale or
  lower".
- **The footprint.** Which map hexes, at the starting scale, the encounter's board consists of
  (around the contact cell, or the actors' cells), and how hexes are identified so that both lanes
  name the same ones. Candidates: the RPG's `WalkCell` / chunk-column ids, or the coarse-cell ids
  at the starting scale.
- **Terrain and floor per hex**, as the map has them: which surface of a multi-floor column (a
  bridge deck over a road is two surfaces), and its terrain kind. These are what the cards would
  sit on.
- **What the map does while the encounter runs** on its own hexes: whether other actors and the
  rest of the map stay held (today the whole map is held), and how a result hands the map back.
- **Ownership stays as the lanes have it:** the RPG owns the map, the actors, the encounter
  triggers and resumption; the card game owns how an encounter is resolved; the board game owns
  the fundamentals. These are behavioural conventions, not a ratified interface. Nothing here
  defines a signature for the other lane.

## Pointers

- Code: the comment on `EncounterRequest` in `BrickEncounters.cs` points here.
- Status of the card-game side, as last inspected read-only: no RPG-callable encounter entry, and
  no packaged module, on any branch inspected (round 18).
