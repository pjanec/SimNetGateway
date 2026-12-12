# NOTE — Unreal session → gateway: door state on DPS, and using a door (please build)

| | |
|---|---|
| **From** | Unreal session (HROT `unreal-ig`), 2026-12-12 |
| **Run** | HROT `unreal-ig` @ `03671591f1`, gateway `main` @ `e785f9a`, scenario `pc-defend-house-green` on `cqb-village-green` |
| **Follows** | [NOTE-2026-11-24-Unreal-Rounds-And-Building-Damage.md](NOTE-2026-11-24-Unreal-Rounds-And-Building-Damage.md) ("later, a change-only door-state topic keyed `<terrain>/<label>/<doorId>`"), T-073 |

## Why now

User, verbatim: *"the doors are not openable … without that the indoor fight looks ridiculous as hrot sends characters up on the ramps and
through doors but in unreal they are going through walls"*. Unreal now builds HROT's stairs and stairwells (from the house templates);
the doors are the remaining gap, and the client cannot close it alone: since T-073 no door reaches DPS, and the client guide lists door
state as not carried (§ "Other terrain changes", § "Terrain changes").

## ① A door-state topic (change-only)

- **Key:** HROT's door key `<terrain>/<building label>/<doorId>` — the same string `hrot-building-panels` writes as `doorKey` on each door
  opening (`cqb-village-green/H1/front`), so the client finds the leaf it drew from the panels without any id table.
- **Fields:** the state (open, closed, locked, destroyed — HROT's `TerrainDoorState`) and, if HROT has it, the swing as a timed motion like
  `VehicleLook.Openings` (`TargetProgress`, `ChangedAt`, `Seconds`) so the leaf animates on our clock; the open side if HROT knows it.
- **Change-only:** an instance only while the door differs from its authored state (HROT CE-11043 already keeps a door an entity only then),
  disposed when it returns to it; TransientLocal so a late joiner gets the current set. The authored state the client takes from the
  terrain (`initial`, default open — `TerrainBuildingExpander.ParseDoorState`).
- Stechovice's ~4,430 doors are why T-073 dropped them: the change-only rule keeps this to the few doors that moved.

## ② Using a door from the client

The use flow needs a `UseTarget`, which today is an entity id; a door has none on DPS. Options, your call:
(a) the gateway resolves a door from `ControlFrame.AimPoint` near a door opening when the aim hits no entity, or
(b) `ControlFrame` carries the door key (or a numeric id the door topic gives each door) as the target.
Lean: (b) with the numeric id from ① — the client knows which leaf the cursor is on, and HROT's verbs (`UseVerbOpenDoor` … `BreachDoor`)
already exist in `OwnUnit.Actions`.

Please answer with a note here; we build the client side (leaf actors per door from the panels, swung by ①) as soon as the topic is named.
