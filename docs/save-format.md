# Save format (v10 agency, v7 body shards)

## M8 campaign boundary

Only new v10 roots are playable. v1 through v9 agency slots remain archived.
The store checks existing roots before replacement and preserves generation,
body bake fingerprints and the optional Earth river dataset identity.
There is no conversion of historical pooled stock to physical locations.

Each body in campaign.json owns its depot, outposts, warehouses, reservations,
production buffers, recoveries, demand policies, power grid and surveyed
deposits. Hex zero denotes an unplaced depot. Shipments, terminal upgrades,
approved freight profiles and recent receipts live at agency level.
Body shards keep vehicle cargo, installations and factory queues. Their
legacy stockpile and engine inventory fields are empty for agency saves.
The root remains authoritative on load. The slot browser rebuilds summaries.

### Modular building layouts (existing v7 installation state)

Small and large layouts write `state.modelSize` as `small` or `large` in
the region shard. Missing or unrecognized values render the standard medium
model. The simulation definition ID, recipe, footprint and construction
progress are independent of layout. Existing saves need no conversion.

### M8.C4.3–5 Industry (additive v10 and v7)

Keep the seven recipe indices, input and output quantities, buffers, holds
and installation IDs. An old smelter finishes an issued batch or puts away
its output even without the new research. Unissued work must pass current
facility and research checks. Cancel a mismatched unissued order and queue
it at a specialist plant. The new building and technology IDs use the
existing shard and unlock collections.

The existing `restoreTo` field also carries the remaining replenishment
target while a multi-batch run is outstanding.

Missing order `priority` defaults to 2 (valid range 0–4). Missing demand
`deadlineHour` means no deadline. A supplied deadline must be a finite
nonnegative absolute game hour. Older roots acquire defaults in memory and
write them on the next normal save. Plans, cost estimates and depletion
ranges are derived. Existing version and fingerprint checks still apply.

### M8.C4.2 Atmospheric collection (additive v10 and v7)

Only the Mars catalogue adds `atmospheric_co2_collector`. It uses ordinary
installation state in the body shard. The root stores the collected gas as
`co2_scrubbed` in standard litres. Append `Atmosphere` to the material
movement reasons, preserving previous numeric IDs. No atmospheric reserve,
new inventory key or migration of existing gas is required.

### M8.C4.1 Geology (additive v10)

The bake manifest accepts `geologyVersion` 1 (the default for older bakes),
with a regional `oreGradeV1` of 1–100% or 20% if missing. The existing bake
fingerprint remains mandatory. Reject unknown input versions on world load.
Unversioned deposits keep model 1 with 100% effort. Newly surveyed or
mined cells use model 2 with 90–220% effort. Survey levels 0–2 represent
orbital, surface and laboratory knowledge. Map estimates are derived.

Before replacing a root, reject missing known deposits, changed model,
grade or effort, reduced survey levels, and any increase in remaining ore,
ice or regolith. Unknown models fail validation even for the first save.

### M8.C3.4 SOM reserves (additive v10 root and v7 shards)

The SOM budget and isolated local instructions in region shards may include
a power policy. Absence disables automation. Require a reserve of 1–99%,
a higher restart percentage up to 100 and a protected range ending at
P0–P3. Each battery in the root stores the first restricted priority
(1–4, absent for unrestricted). Preserve this cutoff between thresholds.
Each grid keeps up to 100 decisions with game hour, site, charge, resulting
cutoff and reason. Missing history defaults to empty. Reject unknown reasons,
invalid sites, future dates, negative charge and invalid cutoffs. The
installation's manual pause remains independent.

### M8.C3.3 Power history (additive v10)

Missing `grid.history` defaults to an empty list. Keep the last 720
chronological samples per body, including the latest partial interval.
Each records start and end in game hours, generation, demand, delivery,
line input, line and battery losses, and final charge in kWh. Reject
future, overlapping, nonpositive or overlong intervals (maximum one hour),
negative or nonfinite quantities, delivery above demand, line losses
above line input and priorities outside P0–P4. Recompute mean power and
circuit forecasts on demand.

### M8.C3.2 Transmission lines (additive v10)

An older manual link retains its endpoints, rating, loss and manual
`offline` switch. Missing fields mean a commissioned L1 line with 720
service hours left, no fault, no work and zero SOM response. The first
endpoint owns future bills. Preserve work kind and hours remaining, fault,
level, service counter, response fraction and optional district start hour.
The latter matches an expense keyed by the two sorted H3 IDs written as
little-endian 64-bit values. Resume without charging again. Reject unknown
work or faults, incompatible work and fault combinations, and invalid
levels, counters or progress. Automatic module cables remain derived.

### M8.C1.5 Logistics centre (additive v10)

Missing surface shipment `priority` defaults to P2, preserving the original
list order on ties. Accept P0 through P4. Filters, map geometry and selection
are transient. Cancelling a pending pickup releases its input hold and all
remaining output holds together. It never issues the cargo.

### M8.C1.4 Surface rescue (additive v10)

Missing `rescue` means normal transport. A disabled carrier still owns the
surviving cargo in the v7 shard. The root records its safe hex, part,
destruction flag and either a repair deadline or a replacement ID. The
replacement travels empty using the usual shard route and arrival clock.
Validate the disabled carrier at the recorded node, reserve both vehicle
IDs exclusively and check every outstanding output hold against survivors.
Store transit losses under the shipment ID in the existing body `losses`
map. Never debit the stationary ledger twice. A local salvage operation
moves survivors into a `SurfaceCargo` recovery job keyed by shipment ID.
Demand `restoreTo` defaults to zero. It records the pre-loss stock projection
up to the cap and clears once incoming and free stock cover it. Existing
v10 saves acquire these fields on their next normal save.

### M8.C1.3 Supply forecasts (additive v10)

Absent demand fields default to unrestricted surface pickup (`sourceHex`
null), zero `construction` allowance and zero `fundingShortfall`. Reject
invalid source cells, self-pickups and negative or nonfinite amounts. Rebuild
rates and lead times from the ledger, fleet and bookings after load.

### M8.C1.1–2 Surface freight (additive v10)

Keep v10 roots and v7 vehicle shards. A missing `ports` array means a direct
trip. Missing `leg`, `collecting` and `routing` default to leg zero, loaded
travel and cost preference. Retain the old vehicle-derived order ID and all
matching holds until delivery. New trips draw one ID from the agency shipment
sequence. No historical cargo is reissued. Write the new fields on the next
normal save. Demand policies also default to cost when `routing` is absent.

The surface order keeps its original source and final destination. A relay
stores two port hexes and their land and water part indices. `leg` points
to the next port or the final receiver. Each remaining receiver holds the
same output manifest. During an empty approach (`collecting`) or a port wait
(no `roverId`), the pickup store holds matching physical inputs exclusively
for this order. Otherwise the named vehicle carries the entire manifest in
the body shard. Serial equipment stays in transit at the last pickup site
with empty resource holds. `retryHour` and `unloadHour` use the agency clock.
Reject inconsistent holds, repeated stops, unknown policies and conflicting
vehicle assignments. Cross-check the vehicle shard and river parts when
binding the simulation. The generation, bake and river identity gates and
the archive policy for v1–v9 are unchanged.

### M8.C0.1 Earth access (additive v10)

The settlement directory ships with Sim. City names, linked cells and terrain
checks are derived from coordinates and the campaign's existing Earth bake.
They add no slot files or new bake requirements. The optional agency flag
`foundingDeliveryUsed` records a completed market delivery at the Earth
primary depot independently of the 100-entry receipt limit. An active order
at that depot blocks the one-off offer until cancellation or receipt.
When loading a v10 root without this field, infer it from retained receipts.
If the history has already rolled over, assume the offer has been used.
Grandfather paid orders even at sites that no longer qualify for new ones.
Write the flag on the next normal save. Earlier versions and incompatible
fingerprints keep their existing rejection path.

### M8.C0.2 Terminal queues (additive v10)

`terminalQueueVersion` is 1 on new roots. Missing or zero denotes the original
all-at-once delivery format. Validate the original full holds first, then
convert paid Earth orders in memory, retaining IDs, list order, quotes,
times and reservations. Use the smallest terminal level that fits each
old manifest and the legacy paid service, with no extra charge or
maintenance dependency. Start handling no earlier than the load hour.
The next normal save writes version 1. Reject unknown queue versions and
mixed representations before replacing any existing root.

Each active Earth order now has `handling` with its service provider,
booked level, last processed hour, fractional work on indivisible units,
pause flag and optional physical `buffer` inventory. The original manifest
and price are immutable. Until admission the full manifest is reserved.
During unloading the destination's output hold exactly matches the
remaining buffer stock. Only the head order for a given hex and terminal
can have a buffer. The list preserves FIFO order across saves. Completed
receipts keep the original manifest and no live buffer. Contracted space
freight retains its existing stages. Existing numeric stages 0–3 are stable.

### M8.C2 Agency cargo (additive v10)

An absent `flight` means the existing contract or market order. The optional
agency flight carries the launcher serial, original target, phase, last
processed ground hour, work, missed windows, diversion reserve, delay and
automation and emergency flags. The shipment records its actual source
site, current target, current departure, ETA, total paid cost and surviving
manifest. `Reserved` appends equipment status 7. Existing launcher records
and earlier equipment status values are unchanged.

- Scheduled flights own one reserved launcher. The planned phase owns
  a single input hold for cargo, packaging and descent chemicals. After
  issue, the hold must be absent. Moving a booking preserves ground work.
- Flying and orbital phases use InTransit. Landed cargo uses AwaitingStorage.
  All three require a flown launcher and a receiving hold matching the
  surviving cargo. Diversion switches the hold and charges once.
- Emergency loss is keyed by shipment ID in the destination body's
  `losses`. A total write-off has an empty manifest and Lost phase in
  the receipt list. Delivered receipts retain no live holds. Neither
  receipt can be advanced again. The runtime binds live pad inspection
  to the loaded region shards when constructing AgencySimulation.

Profiles without `launchSite` retain contracted service. Missing
`minimumFill` defaults to 1 (the full authorized batch). New demand flags
`allowTransport` and `allowFlights` default to true to preserve previous
surface and authorized freight behavior. Flight permission alone grants
no route. An absent `automaticContract` preserves prior paid bookings.
There is no rewrite on load or change to fingerprints or slot ownership.

### M8.C0.3 Equipment (additive v10)

New roots write `equipmentVersion` 1. Each body's `equipment` list records
serial ID, kind, design ID (including custom engine revision), hex, status,
installed parent and ordered history. Launcher and test rocket serials match
the existing vehicle IDs. The three count dictionaries describe available
primary hangar stock only. They must match the stored serials. A part order
records its production hex. Zero follows the founding depot.

An equipment surface trip stores the serial in `equipmentId`. Its empty
resource hold identifies the receiving site and vehicle. The serial remains
in transit until unloading succeeds. Installed parts reference the carrier
vehicle and move with it. Validation rejects duplicate IDs, missing parents,
unmatched transit records, inconsistent counts and unknown equipment versions.

For a missing or zero version, validate the original v10 data and reject
mixed formats. Expand old depot counts into individual imported units in
memory and keep queued orders at the primary depot. Assign existing launchers
to that hangar and register old test rockets when attaching the v7 body
metadata. Preserve vehicle IDs and flight status. Historical component
serials were never recorded. The next normal save persists the assigned IDs.
The body shard format, generation and bake checks are unchanged.

### M8.C0.4 Recovery (additive v10)

Each recovery stores its batch kind, remaining crew hours, optional district
specialist ID and pause flag. A null specialist selects the depot crew.
Zero hours means the whole batch awaits local storage. A new batch is unique
by installation and kind. Earlier v10 jobs have no kind and may contain
two entries per warehouse. Keep both quantities intact and convert the
original deadline to remaining work at the start of the first resumed step.

### M8.C0.5 Material ledger (additive v10)

Each body saves a `ledger` with a FIFO `history` of up to 256 signed
stationary stock changes and cumulative `balances` by resource. A positive
delta is a receipt at the recorded store. A negative delta is an issue or
loss. Hex zero can represent unplaced founding stock. The other endpoint
of a space shipment can belong to a different bake. Reservations, live
shortages and report totals are read from their existing authoritative
records. Inventory references to the ledger are runtime-only.

Roots without a ledger start with empty history and the current physical
stock of the depot, outposts and warehouses as opening quantities. No
historical transactions are inferred. Reconnecting a loaded ledger never
replays movements. Invalid quantities, references to unknown resources and
oversized histories fail validation before the existing slot is replaced.

The following sections document historical layouts and the inherited
hydrology, region and vehicle contracts.

## Historical M7.C15 hydrology

M7.C15 used root v9 when creating agencies with matching Earth river data. The
`state.riverDataset` value is `1:` followed by the SHA-256 of rivers.bin.
Before opening any body for play the game checks Earth tile SHA-256,
timestamp and sidecar checksum. Missing or changed required data stops
loading before simulation writes. Existing v7/v8 roots never opt in.
A root cannot be overwritten with a different dataset or generation.

Earth v6 shards in v9 slots add optional `span` data on bridges, including
the far local cell, bank nodes, wet components and class. The simulation
reconstructs the crossing to validate it. Vehicles store location and
destination component numbers plus route legs, durations and bridge flags
while travelling. Other bodies retain their original rules.

## Legacy agency layout

Before M8, the default agency used v8. Its root `campaign.json` is
authoritative for the shared UTC clock, treasury, research, contracts, events,
per-body physical inventory, produced parts, launchers, satellites, guided
orbital flights and lunar flight outcomes. `AgencyCampaignStore` and
`AgencySlotStore` own this layer. v7 agency roots load in memory with an empty
`lunarFlights` list and are written as v8 only on save; v1–v6 roots stay archived.
Within the agency root, `LauncherAsset` optionally stores `payloadCount` (default 1) and
`phaseSeparationDeg` (default 60). These additive fields let one successful
orbital flight deploy several separately persisted satellite assets. Existing
v7 files lacking the fields retain the single-payload behaviour.
Phase selections that duplicate a slot around 360° are rejected before
inventory is consumed.
Region installations and local factory state remain in v6 `CampaignStore`
shards under `bodies/<generationId>/<bodyKey>/`. `AgencyMetaBridge` copies the
shared and local fields at load/save boundaries. `slot.json` is a rebuildable
summary and view cache, not campaign authority.

Older v1–v6 root slots are listed as archived/incompatible and never
overwritten or migrated in place. The v8 store checks every baked body's
fingerprint and the agency generation ID before replacing an existing root.
The detailed v6 contract below still governs each body shard; it does not
describe the v8 root's JSON shape.
The optional Earth-orbit contract uses the existing shared contract progress
map with counter `orbit:earth:200`; its definition and payout remain static
catalogue data, so it adds no save field.

## Habitat offices in v6 region shards

An installation may carry an `office` object. Missing or null means an
ordinary habitat, so earlier shards load without conversion. An empty object
on a large habitat is a vacant SOM Headquarters. A small habitat office
requires `headquartersId`, the GUID of its large habitat office. M7.C5 adds
optional `headquartersRegion` for a remote parent. Absence means the host
region. Optional `claims` lists directly assigned regions. Both use decimal
H3 strings. Earlier offices start with no claims and acquire unassigned
regions after all developed shards load. Agency simulation startup rejects
missing parents, duplicate office IDs, duplicate claims and claims outside
the host disk. Connected coverage is rebuilt from the fingerprinted bake,
office links, staffing and host status. An outage preserves assignments.
These optional v6 fields migrate in memory on load and persist on next save.

Optional `specialistId` records a filled position. M7.C4 adds `staff` to
that office with matching `id`, role name, host `assignmentId`,
`baseCompetence`, `experienceHours`, `hourlySalary` and `unpaid`. An
ID-only M7.C3 entry retains its original identity and starts with zero
experience, 0.6 competence, the host role's starting salary and no unpaid
flag. Migration is in memory until the next save. A vacancy has neither
field. Dismissal removes both. A transfer changes the assignment and
moves the record to the destination.

Load checks role, host, nonempty matching IDs, competence in [0,1],
nonnegative experience and positive salary. Numeric fields must be finite.
Duplicate personnel are rejected within a shard, across installed regions
and across bodies at agency simulation startup. Current competence,
efficiency, capacity, activity and housing capacity are derived.
No root, fingerprint, or slot cache changes are required.

### Administrative response and spending in v6 shards

M7.C6 adds optional `failure.responseProgress` in [0,1], default zero.
Workload and response hours are derived. Old region claims remain valid
after removal of the capacity gate.

M7.C9 adds two mutually exclusive optional local office fields.
`isolation` stores the last authorized month, limit, supplement and six
service permissions. Only HQ holds the ledger. `delegateId` identifies the
assigned local specialist temporarily representing the parent SOM.
Invalid amounts, months, mismatched delegates and either field on HQ
are rejected. On older shards both fields default to absent. Once all
regions load, permanent coverage is recomputed. Isolated offices without
a snapshot start with the current SOM policy. Restored coverage clears
both fields. The next save persists the result without a version change.

M7.C8 adds optional preventive, upgrades, rebuilds and restock flags to the
HQ budget. Missing flags are false. Optional installation `service` stores
the permanent upgrade, protection expiry in game hours, pending job kind,
fractional response and last blocking reason. Missing means no service.
Repair response and completion still use the failure record. The existing
expense list includes service charges. Optional `completedGameHour` records
completion for new jobs. Older entries have no recorded completion time.
Funding requests count all jobs.

M7.C7 adds an optional `office.budget` on SOM Headquarters only. Absent
means zero authorized spending and both repair permissions off. Local
offices resolve the parent by ID. The budget records the UTC campaign
month as YYYYMM, monthly limit, one-time supplement, spent credits,
technical and environmental permissions, the aggregate request (count,
estimated cost and shortfall), decline status and repair expenses.
Expense entries retain game hour, office and installation GUIDs, cause
and credits across renewals. The YYYYMM key controls renewal after load.
Migration uses defaults in memory and writes on the next normal save.
The agency treasury remains authoritative. Version, fingerprint and
slot cache contracts are unchanged.

## v8 root layout

```
user://saves/<agency-slot>/
├─ campaign.json                   # authoritative v8 agency metadata
├─ campaign.json.bak               # preceding agency metadata
├─ slot.json                       # derived slot summary and UI state
└─ bodies/<generationId>/
   ├─ earth/                       # v6 body metadata + region shards
   ├─ moon/
   └─ mars/
```

Only bodies with an available bake are included. Local inventory starts on
Earth in the 1946 scenario; Moon and Mars begin empty. Body switching uses the
same agency slot and preserves its global clock and economy. The body's v6
metadata is a local implementation detail; its duplicated global fields are
refreshed from the agency root when that body is loaded. A changed bake or an
unknown root version disables the slot rather than replacing it.

Lunar flight records store the requested goal, achieved outcome, window,
closest-approach altitude, required transfer/capture impulse budget, remaining
ideal delta-v and ascent result. A recorded lunar orbit also stores its circular
orbital slot. A satellite payload deployed by a successful capture becomes a
Moon satellite asset. v7 flights remain readable; their absent terminal fuel
fields default to zero and never retroactively create lunar outcomes. The
`ascent.finalPositionM` and `ascent.finalVelocityMps` vectors are additive v8
fields in Earth-centred inertial coordinates; old records deserialize to zero
vectors and remain historical records. New lunar flights use these vectors to
coast from achieved Earth orbit to the transfer burn, and store the resulting
actual TLI requirement in `injectionDeltaVMps`.
New v8 lunar flights also carry optional `injectionBurn`: requested impulse,
consumed rocket propellant, final stage index, propellant and mass after TLI,
and ideal delta-v remaining. The field is absent from earlier v8 records and
loads as `null`; loading never synthesizes a historical burn. A new successful
transfer writes the field, while launch failures and refused transfers leave it
absent. The store rejects non-finite, negative or inconsistent burn data before
replacing a save. This additive change does not alter the v8 root version or
the bake fingerprint gate.

New lunar orbit records include optional `insertion` telemetry with the
achieved periapsis, apoapsis, inclination, node and phase, plus the payload's
consumed and remaining propellant. `transferTelemetry` stores ordered samples
after TLI through insertion or the end of the transfer. The two fields default
to absent when loading earlier v8 files. The appended `NoCaptureFuel` outcome
records a lunar passage with insufficient payload fuel for insertion.

Additional v8 fields are additive. Existing files without these fields retain
their previous outcomes and assets:

- Lunar flights may have an `orbitAim`, a `landingTarget` and a `descent` result.
  The target fine hex uses the Moon fingerprint's resolution. Successful
  landings own their surface payload record. The Moon shard materializes rover
  payloads once using the flight ID as the rover ID.
- A `requestedFlightHours` value on a lunar window records the player's
  requested transfer duration. Its absence means the date was chosen by the
  automatic planner. Orbital slots default to zero eccentricity.
  An unbound ascent omits `finalApoapsisKm`. Older finite apoapsis values
  retain their previous meaning.
- Orbital flights may have a `recovery` result and a `constellationId`.
  Per-body `constellation` and `manager` settings default to absent.
- `engineQualifications` defaults to an empty list. Development units are
  derived from that history and the flown vehicles. Flight program progress uses
  the existing contract counters and reward fields.

### M7.C2 environmental history

The v8 agency event log and v6 body history gain optional `bodyKey` and
`targetRegion` on automatic environmental entries. The agency stores the
region as an unsigned integer and the body DTO uses its usual decimal string.
Older entries omit both fields and remain ordinary history on load. Older
pending dust decisions remain resolvable. No version or fingerprint changes.

The event ID, region, body and start hour restore temporary effects until
the catalogue duration expires. At most three environmental entries and one
decision per day fit within the 50-entry history. Loading never repeats the
impact. Physical damage persists in the existing shard record and travel
delays in the rover arrival hour. The next daily draw follows the saved clock
and seed. Agency loading rejects partial or invalid environmental locations.

### M7.C0 background simulation

Two optional v8 additions are read in memory for v7 and previous v8 roots.
Missing `scheduledPauses` defaults to an empty list. Each entry has a finite
nonnegative `gameHour`, a known `bodyKey`, a numeric H3 `region` at that body's
region resolution, an installation GUID `buildingId` and a boolean `paused`.
The scheduler consumes entries in deadline order at the first step ending at
or after the deadline. Ties follow insertion order. Missing or damaged targets
produce a notice and consume the entry. Pending events gain an optional
`bodyKey`. Old decisions inherit the saved active body before switching views.
Unknown body references fail validation. No offline catch-up or retroactive
production is applied to older saves.

The agency clock and inventory override duplicated body metadata on load.
All developed shards are installed before the first step. Mid-step writes
are suppressed. A normal checkpoint saves all bodies, including factory work,
rover travel and building progress. Files are replaced individually, so a
process crash during a multi-file checkpoint can leave different generations
of progress. The v6 shard schema and fingerprint gate are unchanged.

## Legacy v6 body shard format

## Layout

```
user://saves/                        # save root (settings.json chooses it)
├─ slot1/                            # a slot; one campaign per directory
│  ├─ campaign.json                  # metadata + bake fingerprint (authoritative)
│  ├─ campaign.json.bak              # previous good metadata
│  ├─ slot.json                      # derived summary + last view (cache)
│  ├─ slot.json.bak                  # previous good summary
│  └─ regions/
│     ├─ <region-h3>.json            # sites and installations in one region
│     ├─ <region-h3>.json.bak        # previous good shard
│     └─ <region-h3>.json.corrupt    # quarantined unreadable shard
└─ slot-20261116-183740/             # campaigns started from the menu
```

Default slot id: `slot1`, kept for compatibility with pre-M2 saves. A normal
launch opens the menu instead; `--slot=<id>` or `--save=<dir>` selects a slot
directly for automation. `--fresh` resets the selected slot; `--nosave` disables
persistence.

Hex indices are stored as **decimal strings** (H3 values exceed JavaScript's safe
integer range).

## `campaign.json`

```json
{
  "format": "spm-campaign",
  "version": 6,
  "bodyKey": "moon",
  "fineResolution": 6,
  "regionResolution": 3,
  "regionCount": 41162,
  "generatedUtc": "2026-11-11T21:48:07+00:00",
  "createdUtc": "2026-11-15T10:32:08.9438921+00:00",
  "updatedUtc": "2026-11-17T09:14:00.331109+00:00",
  "gameTimeHours": 32.5,
  "credits": 9750000,
  "sciencePoints": 125.5,
  "rngSeed": 1234567890123456789,
  "rngState": 1234567890123456797,
  "stockpile": { "metals": 220, "oxygen": 487.5 },
  "unlockedTechs": ["basic_metallurgy"],
  "visitedRegions": ["589971619905011711"],
  "activeRegion": "589971619905011711",
  "contracts": {
    "active": [
      {
        "id": "9b6d0f8e-0000-4000-8000-000000000001",
        "defId": "oxygen_delivery",
        "status": "active",
        "acceptedGameHour": 32.5,
        "deadlineGameHour": 80.0,
        "progress": { "oxygen": 120 },
        "rewardClaimed": false
      }
    ],
    "completed": [],
    "failed": []
  },
  "events": {
    "pending": [
      {
        "id": "c14a7d20-0000-4000-8000-000000000002",
        "defId": "dust_storm",
        "raisedGameHour": 40.0,
        "targetRegion": "589971619905011711",
        "choices": ["shelter", "continue"]
      }
    ],
    "cooldownGameHour": 55.0,
    "log": [
      {
        "gameHour": 40.0,
        "defId": "dust_storm",
        "choice": "shelter",
        "summary": "Habitat secured"
      }
    ]
  },
  "rovers": [
    {
      "id": "6f2a1b90-0000-4000-8000-000000000003",
      "name": "Athena",
      "defId": "rover_mk1",
      "status": "enroute",
      "health": 100,
      "speedKmh": 8,
      "locationRegion": "589971619905011711",
      "locationHex": "603482350201864191",
      "destinationRegion": "592315495026958335",
      "destinationHex": "604395630023950335",
      "departureGameHour": 40.0,
      "arrivalGameHour": 46.5,
      "cargo": { "oxygen": 20 }
    }
  ],
  "rockets": [
    {
      "id": "30feccde-8f72-49d5-907b-19f2e7c39cf5",
      "presetId": "aerojet_wac_corporal",
      "structureMassKg": 143,
      "propellantMassKg": 165,
      "diameterM": 0.3
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `format` | Always `spm-campaign` |
| `version` | Schema version; currently `6` (v1–v5 are accepted and migrated) |
| `bodyKey`, `fineResolution`, `regionResolution`, `regionCount`, `generatedUtc` | **Bake fingerprint** — must equal the loaded manifest |
| `createdUtc`, `updatedUtc` | Campaign timestamps (UTC, ISO 8601) |
| `gameTimeHours` | Authoritative in-game clock in hours; advanced in 0.25 h steps by `CampaignState.Tick` |
| `credits`, `stockpile` | Authoritative treasury and global resources; charged at placement, consumed by maintenance and changed by production |
| `sciencePoints` | Accumulated science from operational labs; spent immediately by `CampaignState.TryPurchaseTech` in M5 C1 |
| `rngSeed`, `rngState` | SplitMix64 seed and opaque current state (unsigned JSON numbers); the state advances with each random draw and is restored exactly |
| `unlockedTechs` | Technology ids available to `CampaignState.Preview`; empty at game start, extended by tech purchases |
| `visitedRegions` | Regions opened at least once (decimal H3 strings, sorted) |
| `activeRegion` | Region to reopen on launch, or omitted |
| `contracts` | Accepted/completed/failed contracts; each record carries a stable id, definition id, status, timestamps, progress counters and reward flag |
| `events` | Pending choices, event cooldown and a bounded history (last 50 entries). Event definitions stay in static registries |
| `rovers` | Campaign-wide rover fleet: identity, location, destination, travel times, health, speed and cargo. Stored here because rovers cross region shards |
| `engineFactories` | Non-empty factory queues by installation GUID; each entry is a FIFO array of `presetId` and positive `remainingHours` |
| `factoryTooling` | Optional installed preset and completed-unit experience by factory GUID; absent on older v5 saves |
| `engineInventory` | Campaign-wide count of finished units by catalogue or released `presetId` |
| `rockets` | v6 assembled single-stage rockets with committed engine, masses, diameter and optional one-time flight result |

Null fields are omitted (`JsonIgnoreCondition.WhenWritingNull`). Property names
are camelCase. Hex indices are decimal strings; RNG values are numeric `ulong`s.

### M5 state details

- Contract and event `status` values are lowercase enum strings. An unknown
  value falls back to `active`/`idle`; a record with no definition id is skipped
  rather than guessed. A missing or invalid record id gets a fresh GUID.
- `contracts.progress` keys are resource or counter ids defined by the contract
  registry; the save carries only delivered amounts. An `engine:<presetId>`
  counter counts whole finished engines
  removed from `engineInventory`, never from `stockpile`. A depleted inventory
  key is omitted (the v5 reader rejects nonpositive inventory entries).
- `events.pending[].choices` are the choice ids presented to the player. `log`
  is trimmed to `CampaignDefaults.MaxEventLogEntries` (50) on load and save.
- Rover `speedKmh` defaults to `CampaignDefaults.DefaultRoverSpeedKmh` (8),
  resolving the old 8 vs 10 km/h drift. Travel timestamps are authoritative
  game hours, not wall-clock times. M5 C2 purchases append a rover with no cargo
  at an operational `rover_garage`, and dispatch fills `destination*`,
  `departureGameHour` and `arrivalGameHour`; `Tick` moves the rover on arrival.
  The fine-hex route itself is derived from the save fields and is never persisted.
  Earth adds no rover fields: `defId: "barge"` selects the waterborne definition
  from `RoverCatalogue`, and a barge is purchased at an operational `barge_port`
  instead of a `rover_garage`. Terrain mode and capacity come from static
  definitions, so old saves stay readable.
- Earth water rules add no save fields. Water presence/class stays in the
  authoritative biome byte of `fine.bin`, and `BuildingDef.buildOnWater` is static;
  `data/earth/fluid.bin` and `fluid.json` are presentation-only and are never read
  by the campaign store or included in `BakeFingerprint`.
- An installation's `failure` record is kept after a completed repair with
  `repairCompleteGameHour` set. An open record indicates physical damage even
  when `status` is `Operational` or `Idle`. M7.C1 derives capacity from severity
  and repair state. Legacy `Damaged` records with minor damage can resume at
  reduced capacity on the next step. Untyped damage stays offline. A later
  failure replaces the completed record. The shard schema is unchanged.
  repair duration is derived from the static cause and severity, so no ETA is
  persisted.
- IDs in these blocks are stable strings; definition data, rewards and event
  text live in static registries, not in the save. M5 C3 adds no fields:
  `contracts.progress` is filled by partial deliveries, `rewardClaimed` is set
  when a contract is settled (including at its deadline) and prevents a second
  payout, and `events.pending` is filled from the campaign RNG before choices
  move records into the log. Unknown definition ids remain readable but cannot be
  acted on until the static catalogue knows them.

### M6 engine production and migration to v5

Example fields in `campaign.json`:

```json
{
  "engineFactories": {
    "81831615-f3d8-4346-b406-9f30310590d9": [
      { "presetId": "xlr11_rmi6000c4", "remainingHours": 6.0 }
    ]
  },
  "factoryTooling": {
    "81831615-f3d8-4346-b406-9f30310590d9": {
      "presetId": "xlr11_rmi6000c4", "completed": 1
    }
  },
  "engineInventory": { "aerojet_wac_corporal": 2 }
}
```

Placement and installation identity remain in the region shard. Only operational, powered,
unpaused factories advance their queue. The queue is capped
at eight units per factory. Queueing prepays credits and metals; completion removes
the order and adds one unit to inventory. Costs, queues and finished inventory
are written in the same atomic metadata file. Queues must be explicitly cancelled
without refund before demolition; completed units stay in inventory. An invalid
queue or unsupported preset id refuses metadata loading. Unreleased edits and test
runs remain transient. M7.C13 adds an optional append-only body metadata
array `designs` of normalized snapshots including custom curves. The
one-based position defines the permanent body-local ID `custom-vN`.
Older saves start empty. Load validates revisions before resolving tooling,
queues, inventory and vehicles. First Kilometre uses the existing contract
progress and reward flag with counter `mission:vertical-test`.
before demolition; completed units stay in inventory. An invalid
queue or unsupported preset id refuses metadata loading. Designer edits, TEST
runs and thrust curves remain outside the save.

Tooling is a separate, prepaid action on a finished factory. It costs 25% of
the selected preset's credits (rounded up) and 50% of its metals (rounded up);
changing tooling uses the new preset's cost and requires an empty queue.
Changeover retains half of experience, rounded down. Each completed engine with matching tooling
adds one experience point, capped at 10. At the first positive work step,
duration becomes `preset.hours × (1 − 0.025 × min(completed, 10))` hours.

M7.C11 adds an optional v6 `reservation` object to each waiting order.
Its `credits` and `metals` must match the prepaid catalogue price. Waiting
orders require tooling, form a contiguous queue suffix and carry a positive
estimate in `remainingHours`. Starting work removes the reservation and
replaces that estimate with actual remaining work. Earlier files lack
reservations and retain their committed work with no retroactive refund.
No metadata rewrite occurs on read. Fingerprints and slot caches are unchanged.
Production still needs an operational, powered, unpaused factory. Cancelling
returns reserved credits and metals once. Started work and tooling costs
are sunk. Demolition discards tooling.
Old v5 queues without `factoryTooling` are grandfathered: they finish with
their stored work and costs, but new orders need installed tooling. Missing
tooling means no tooling, not a corrupt save. Invalid tooling or a queue that
disagrees with installed tooling refuses loading. This is an optional additive
v5 field; v1–v4 migrate to empty tooling without a version bump. The fingerprint,
`slot.json` and region shards are unchanged.

### M6 rocket assembly and migration to v6

The `rockets` array stores unique rocket GUIDs. Only the 64 active slots are capped. Entries with a flight form the history. Each rocket commits
one finished engine from `engineInventory` and records its preset id, positive
structure and propellant masses, and diameter from 0.1–10 m. Unflown rockets
may be disassembled to return their engine exactly once. Launch requires a
finished `landing_pad` or `offshore_pad` in the active, loaded region, runs a
deterministic vertical flight and stores its result in `flight` (`liftedOff`,
`apogeeKm`, `flightSeconds`, `burnSeconds`, `initialTwr`,
`idealDeltaVMps`). Even a failed lift-off consumes the rocket; a flown rocket
cannot launch again or return its engine. Refer to
[`hardware-calibration.md`](hardware-calibration.md) for flight-model limits.

v1–v5 files start with no rockets; they keep all existing queues, tooling,
inventory, economy, contracts and rover state. The migration is in memory;
no legacy file is rewritten until saved explicitly. New rockets and inventory
are committed together in the atomic metadata write. Invalid v6 rocket ids,
unknown presets, nonsensical masses or non-finite flight results refuse
loading without touching the file. The region shard layout, `slot.json` and
bake fingerprint do not change; only the campaign/region `version` moves to 6.

Versions 1–4 start with empty factories and inventory. V4 keeps its clock,
economy, contracts, events, rovers and failure records. Existing migration rules
still apply to older saves:

#### Migration from v1

A v1 file has no tech, RNG or per-building pause fields, and its clock/economy
were not simulated. `LoadMeta` accepts it without
changing the file and applies these defaults in memory:

- `credits`: kept when positive; set to `CampaignDefaults.StartingCredits`
  (10,000,000) when zero or negative.
- `stockpile`, `unlockedTechs`: existing entries are kept; missing starting
  resources are filled from `CampaignDefaults`.
- `rngSeed`: derived deterministically from the stored `createdUtc`; `rngState`
  starts equal to the seed. It is **not** derived from the load time, so repeated
  loads replay the same sequence.
- `gameTimeHours`, `visitedRegions`, `activeRegion`, fingerprint: preserved.

The next write (`SaveMeta`) stores v6. A v2 or v3 metadata file has the same
core fields, so it is read unchanged and rewritten as v6 on the next save.
V2/V3 files without M5 blocks start with empty contracts, events and rovers. These paths
are covered by `CampaignStoreTests.Meta_MigratesV1SaveToCurrentDefaults`,
`Meta_MigratesV2AndV3ToCurrentDefaults` and `V4Slot_LoadsWithoutFactoryStateAndKeepsEconomyAndSiteIdentity`.

## `slot.json`

A **derived cache plus UI state**, never authoritative. It exists so the slot list
can show a name, counts, timestamps and the last camera without opening each
campaign. Deleting it is always safe; the next `CampaignSlotStore.List` rebuilds it
from `campaign.json` and `regions/*.json`.

```json
{
  "format": "spm-slot",
  "version": 1,
  "name": "Campaign 2",
  "createdUtc": "2026-11-16T18:30:00+00:00",
  "updatedUtc": "2026-11-16T18:37:41.331109+00:00",
  "lastPlayedUtc": "2026-11-16T18:37:40.8982242+00:00",
  "buildingCount": 3,
  "visitedRegionCount": 1,
  "bodyKey": "moon",
  "credits": 0,
  "view": {
    "mode": "management",
    "globeYawDegrees": -90,
    "globePitchDegrees": -14.3,
    "globeZoom": 1,
    "colonyRotationSteps": 0,
    "overlay": "terrain",
    "selectedHexOrdinal": 0
  }
}
```

| Field | Meaning |
|---|---|
| `format` / `version` | Always `spm-slot` / `1`; any other value makes the cache unreadable (it is rebuilt, not trusted) |
| `name` | Display name; falls back to the directory name (`slot1` → “Slot 1”) |
| `createdUtc`, `updatedUtc` | Mirrors `campaign.json` |
| `lastPlayedUtc` | Drives last-played ordering and Continue |
| `buildingCount`, `visitedRegionCount` | Counts used by the slot list |
| `bodyKey`, `credits` | List details |
| `view` | Camera/mode snapshot restored by Continue; `colonyRotationSteps` is the shared 0–5 isometric yaw used by colony and area views; `selectedHexOrdinal` is the fine hex whose site was open, or null outside site view; `overlay` may be `color` after M4.5 but is UI-only |

**Trust rule.** `slot.json` is used as-is only while its `updatedUtc` equals the
one in `campaign.json`. Otherwise the store recounts the region shards and
rewrites it. A corrupt or missing summary never blocks opening a slot.

The summary is not part of the campaign schema: `campaign.json` is v6 (v1–v5
saves are migrated on load), an older runtime ignores `slot.json`, and a newer
runtime rebuilds it from the campaign. Its own `spm-slot` version stays `1`; site
selection is an optional UI field. The M4.5 `color` overlay value is likewise
additive UI state: when a valid imagery sidecar exists the game defaults to true
colour for every slot, so saved overlay strings do not gate or migrate imagery.

`data/<body>/color.bin`, `imagery.json`, and Earth's `fluid.bin` / `fluid.json`
are **not** part of any slot or bake contract. They are presentation-only
sidecars validated independently of `BakeFingerprint`; a missing or invalid
sidecar never changes a save and never makes a save incompatible. In particular,
the fluid sidecar only supplies river strokes: it cannot allow water placement,
change movement costs or add state to a slot.

## `regions/<h3>.json`

```json
{
  "format": "spm-campaign",
  "version": 6,
  "region": "589971619905011711",
  "sites": [
    {
      "parentHex": "603482350201864191",
      "installations": [
        {
          "id": "81831615-f3d8-4346-b406-9f30310590d9",
          "defId": "air_reclaimer",
          "localCenter": { "q": 0, "r": 0 },
          "progress": 1,
          "health": 100,
          "status": "Operational",
          "paused": false,
          "statusReason": "",
          "storedResources": {},
          "constructionStartTime": 0.5,
          "constructionCompleteTime": 18.5,
          "failure": {
            "cause": "dust_storm",
            "severity": 0.4,
            "startedGameHour": 40.0,
            "repairStartGameHour": 44.0,
            "repairCompleteGameHour": null
          }
        },
        {
          "id": "0f43ceb5-505d-4140-9069-61df1204863a",
          "defId": "solar_array",
          "localCenter": { "q": 1, "r": 0 },
          "progress": 1,
          "health": 100,
          "status": "Operational",
          "paused": false,
          "statusReason": "",
          "storedResources": {},
          "constructionStartTime": 0.5,
          "constructionCompleteTime": 12.5
        }
      ]
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `region` | Must match the file name and the requested region index |
| `sites[]` | One entry per occupied fine hex; sites appear in first-placement order |
| `sites[].parentHex` | H3 index of the fine hex containing the site (decimal string) |
| `installations[]` | Installations inside the site, in placement order |
| `installations[].id` | Stable GUID; regenerated only when missing/invalid |
| `installations[].defId` | Building definition id |
| `installations[].localCenter` | Axial `{ "q": …, "r": … }` cell at the installation's centre |
| `progress`, `health` | 0..1 construction progress, 0..100 health |
| `status` | `Planned`, `UnderConstruction`, `Operational`, `Idle`, `Damaged`, `Destroyed` |
| `paused` | True when the player froze construction/production; wrong values become `false` in v1 shards |
| `statusReason` | Human-readable reason for `Idle`/`Paused` (e.g. `power deficit: needs 5 kW, 0 kW available`); omitted when empty |
| `storedResources` | Per-installation resource buffer |
| `constructionStartTime`, `constructionCompleteTime` | Game hours when construction began and finished; the latter is omitted until complete |
| `state` | Optional flat string/number/bool bag for future per-installation data |
| `failure` | Optional typed M5 failure/repair record: `cause`, `severity` (0..1), `startedGameHour`, optional `repairStartGameHour` and `repairCompleteGameHour`; omitted until the installation has failed |

`statusReason`, `constructionCompleteTime`, `state` and `failure` are omitted when
null/empty. **The local footprint is never stored**: it is rebuilt from the
definition and `localCenter` on load. V3 and newer shards have no `buildings` or
`centerHex` field; those only appear in legacy shards.

### v1–v5 → v6 shard migration

A legacy v1 or v2 shard holds a flat `buildings` array whose records use
`centerHex` instead of `parentHex` / `localCenter`. `LoadRegion` converts each
distinct centre hex into one site with that centre's fine hex as `parentHex` and
`localCenter = { "q": 0, "r": 0 }`. All other stored fields are copied verbatim;
v1 records also receive the M1 defaults (`paused = false`, empty `statusReason`).
The old no-overlap rule guarantees distinct centre hexes, so no conflict
resolution is needed. Conversion is read-only until the next save, which writes
v6. A v3 shard already has the current site shape and simply has no `failure`
records. A v4 shard keeps the same fields, including failure records, when
rewritten as v6. V5 has the same shard shape. Tests cover legacy conversion,
the v4 upgrade and refusal of unknown versions.

## Invariants

1. **Local footprints are derived, never trusted.** On load,
   `CampaignState.InstallRegion` rebuilds each footprint from its definition and
   local centre, then drops records whose parent hex is outside the region, whose
   definition is unknown, whose footprint leaves the 37-cell disk, or which
   overlaps another installation **in the same site**. Each drop is reported as a
   warning. Different sites are independent even when they use the same local
   cell.
2. **GUIDs are stable.** A valid stored id is preserved across saves; invalid or
   missing ids get a new GUID and the installation is kept.
3. **Unknown definition ids stay readable but do not enter live state.**
   `LoadRegion` keeps the record with a warning; `InstallRegion` drops it, so the
   next save of that region omits it. This is the same behaviour as v2.
4. **Only primitive `state` values survive.** Strings, numbers and booleans are
   kept; objects/arrays are dropped with a warning.
5. **Failure/repair is typed.** M5 gameplay writes `failure`, not gameplay keys
   inside the primitive `state` bag. Old shards without the field are healthy.
6. **Region index must match the file name**, otherwise the shard is rejected.
7. **`slot.json` is never authoritative.** It only mirrors campaign metadata and
   view state; deleting it must not lose an installation, a credit, a contract, a
   rover or a visited region.
8. **Water state is never sidecar state.** Earth installations and barges are
   validated from the bake's biome byte plus static `BuildingDef`/`RoverDefinition`
   data; adding, removing or corrupting `fluid.bin` cannot change a valid save.

## Atomic writes and backups

Every write goes through `WriteAtomic`:

1. Serialize UTF-8 **without BOM**.
2. Write `<path>.tmp`.
3. If `<path>` exists, copy it to `<path>.bak` (overwrite).
4. `File.Move(tmp, path, overwrite: true)`.

Deleting a region removes both the shard and its `.bak`. `CampaignService` deletes
a shard when its last installation is removed, so empty regions are not stored as
an empty file.

## Load policy

| Situation | Behaviour |
|---|---|
| Slot has no `campaign.json` | Not listed as a playable slot |
| Slot has no `slot.json` | Rebuilt from `campaign.json` + region shards on the next list |
| `slot.json` has a stale `updatedUtc` | Rebuilt; its cached counts are ignored |
| `slot.json` is corrupt or has another format/version | Ignored and overwritten when the slot is listed |
| Metadata invalid JSON / wrong format / version outside 1–6 | Listed as **unreadable**; opening is refused and the file is never overwritten |
| Metadata version 1 | Migrated in memory with starting defaults; the file is unchanged until the next save |
| Metadata version 2, 3 or 4 | Same core fields; missing M5 blocks start empty, factory and rocket state start empty, and the next save writes v6 |
| Metadata version 5 | Factory queues, tooling and engine inventory load unchanged; rocket hangar starts empty until the next save writes v6 |
| Region shard version 1 or 2 | Converted to one site per legacy `centerHex` at local `(0,0)`; v1 also gets `paused = false` and empty `statusReason`; file unchanged until the next save |
| Region shard version 3 | Read directly; site shape is unchanged, `failure` is absent, footprints rebuilt from definitions |
| Region shard version 4, 5 or 6 | Read directly; typed failure records restored when present |
| Region shard unknown format or unsupported version | Saving is disabled when the shard is opened; the original is kept in place |
| Fingerprint mismatch | Listed as **incompatible** with both fingerprints; opening is refused and the files are kept |
| Opening a readable slot | Load metadata, then `slot.json` (or a recount), then shards on demand |
| Missing region shard | Empty region (not an error) |
| Corrupt region shard | Move to `.corrupt`, install an empty region, warn |
| Shard region index mismatch | Treated as corrupt (quarantined) |
| `--fresh` | Validate the existing slot before resetting its shards, metadata and summary; unreadable or incompatible slots are kept untouched |

Metadata and the summary are saved on: campaign creation, active-region change,
every region mutation, pausing the clock, the 5-second autosave, manual save
(`F5`), and `Flush()` on exit. Region shards are saved immediately on mutation.
`slot.json` also records the view snapshot taken when the scene closes or the
player returns to the menu, including the shared isometric yaw in the existing
`colonyRotationSteps` field (no schema change). All developed regions advance together while the
campaign clock runs. Pausing stops every body.

## Compatibility policy

- `version` is bounded: the runtime accepts `1` through `6`; older versions are
  migrated in memory and rewritten only on an explicit save. Unknown or future
  versions are refused, not guessed, and the file is never overwritten.
- Any schema change requires: bump `Version`, add a migration path from every
  still-supported older version, add a `CampaignStoreTests` fixture for each
  migration, and update this document. The v6 path keeps the legacy shard
  conversions working, including the bake fingerprint gate.
- A v6 save is deliberately unreadable by the v5 runtime: it refuses the future
  version and never overwrites the file. Assembled engines and flight history
  must not be silently dropped by an older build.
- Unknown **fields** are tolerated by `System.Text.Json` (ignored), which allows
  additive changes in a future version only if old runtimes can safely ignore
  them. Do not rely on that for semantic changes.
- The bake fingerprint is part of the contract: `bodyKey`, `generatedUtc`, region
  count and resolutions must all match the loaded manifest. Regenerating
  `data/<body>` with different values, or opening a save under another body,
  invalidates it by design. A future migration may remap buildings by H3 index if
  the bake is compatible; that does not exist yet.

`slot.json` has its own `format`/`version` (`spm-slot` / `1`). Bumping it does not
touch `campaign.json`: an older runtime ignores the file and a newer runtime
rebuilds it. Only changes to the **campaign** schema require a migration.
