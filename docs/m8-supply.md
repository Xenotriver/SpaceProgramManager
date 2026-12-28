# M8 supply and industrial operations

This is an incremental implementation of [the inventory specification](https://github.com/Xenotriver/SpaceProgramManager/issues/37).
Existing v10 campaigns can resume with their paid orders. Agency slots
from v1 through v9 remain archived for use with earlier versions.

## Playing the current build

1. Open a land site on Earth. Press **F4** and found the depot, or place the
   first installation to anchor the founding inventory. Each new headquarters
   depot and expedition module includes 100 kWh of startup charge.
2. Open **Terminals**, choose a resource and quantity, and book delivery.
   The game debits the treasury and reserves space at the receiving store.
   The order button shows the total charge and arrival time or the reason
   an order cannot be placed. **Queue** shows pending orders and dock contents.
3. Build a garage or barge port and purchase a vehicle. At a destination
   site, select a delivery from a vehicle carrying no cargo. The vehicle
   must be at the source depot. Its first delivery opens a local receiving
   store. The existing surface planner handles terrain, bridge clearance,
   travel delays and access. Loading and unloading take 15 game minutes each.
4. Set an SOM target for a supplied site. Staff its district and set a
   monthly budget for spending. Enable rail purchases explicitly to allow buying.
   By default the planner requests replenishment below
   half the target, protecting a quarter at exporting sites. It counts
   reserved incoming stock. A supervisor's response delay depends on workload.
5. For a first landing, buy a module and supplies at the departure body's
   primary depot. Open F4 at the destination, choose **Freight**, select
   supplies and book from the origin. The manifest includes one extra
   module unless the selected cargo already includes it. Deployment consumes
   one module. A return trip needs cargo at the new primary depot.
6. In **Power**, expand batteries or connect adjacent depots. Priorities
   cycle between P0 and P4. A lower number receives power first.
7. In **Industry**, survey with a rover and analyze with a science lab.
   A regolith miner collects ore and regolith. A smelter can turn 10 kg of
   ore into 8 kg of metals and 2 kg of minerals. Process 2 kg of metals
   into a component, then produce two spare parts. Repairs use local parts
   when they cover the material bill. Credits remain payable.

The supply window pauses the clock. A successful command closes the window
and requests a save. Use F4 again to check the result.

## Equipment and local hangars

Open a site to select its hangar. Outside site view the equipment panels
default to the primary depot. A factory needs a receiving store at its hex.
Send a surface delivery to open one. Engine factories can still draw materials
over production links. Tank and payload orders use local materials and advance
in FIFO order at each hex while a factory there has power. The agency allows
eight outstanding part orders per body.

**F4 → Inventory** lists available equipment by design and short serial number.
To move one item, park an empty rover or barge at the origin and open
**F4 → Logistics** at the destination. Select the vehicle and serial number.
This uses the normal surface route, travel and handling times. The packed
volume estimate is one litre per kg. A rover can carry 500 kg and a barge
10,000 kg. Oversized vehicles must be assembled at the launch site.
Equipment uses the site's hangar separately from bulk resource capacity.
Industrial components remain interchangeable units in local resource stores.

During transit the item is unavailable at both ends. Qualification, contract
delivery, assembly and payload integration use available local stock. A
launcher with external tanks takes one unit of chemicals per 100 kg of tank
capacity, rounded up at assembly. Existing vehicles and unplaced scenarios
are pre-fuelled. Test rockets use their selected propellant load. Installed
parts follow their vehicle, and disassembling a test rocket returns the
original engine at the current site. A launch requires a pad at that site.

## Earth market access

On the Earth globe, press **/** and enter a city name. Try `Gdańsk`,
`Gdansk` or `Warsaw`. Add a country code to distinguish names such as
`London, CAN`. A shorter match defaults to the largest city with that name.
The search opens the city site, preferring a waterfront for a port.
Decimal H3 searches still focus the globe.

The [Natural Earth catalogue](development.md#earth-terminal-directory)
maps 4,539 settlements to the current bake. Civilian service is local to
the city hex and the immediate ring of land hexes. A port also needs an
adjacent ocean or lake, a navigable river within the hex, or an adjacent
river cell on bakes without river geometry. Build a local receiving store
through surface delivery to use another city. Distant outposts must arrange
transport or build their own infrastructure.

| Service | Interval | Maximum mass | Maximum volume | Freight per kg |
|---|---:|---:|---:|---:|
| Rail | 24 h | 8,000 kg | 12,000 L | 7 cr |
| Port | 168 h | 50,000 kg | 80,000 L | 3 cr |
| Air | 6 h | 500 kg | 1,500 L | 25 cr |

Civilian orders cost 100 credits for access plus 10 per resource unit and
the freight charge. Air excludes gases. The primary depot can receive a
single paid founding batch at rail rates outside civilian rail coverage.
Cancellation keeps this option open. Receiving a market delivery at the
depot uses it up. SOM rail purchases follow the same rules.

Each agency terminal level costs 250,000 credits and 20 kg of metals times
the new level (1–3). While serviced, it waives the access fee, multiplies
both limits by level + 1 and divides the interval and freight rate by
the same factor. Service lasts 720 game hours and renewal costs 5,000
credits. On expiry, only locally available civilian service remains.

## Unloading and queues

Each Earth site has one dock per transport mode. Orders on a dock use
the next available interval boundary, in booking order. Each booking
retains its provider, limits and price through subsequent upgrades.
At arrival the entire batch enters the dock buffer if it is free.
A blocked dock holds up later arrivals on that service only.

Unloading uses the slower of the mass and volume rates. Each rate is
three times the booked batch limit divided by the booking interval.
For example, civilian rail unloads up to 1,000 kg and 1,500 L per hour.
The simulation runs in 15-minute steps. Indivisible units accumulate
handling time and enter stock only when complete. Each transfer reduces
the corresponding space reservation by the same quantity.

Use **F4 → Queue** to pause or resume a batch. Cancellation refunds the
order until its cargo enters the buffer. After that, restore storage
access, make room or renew an expired agency terminal in **Terminals**.
Unloading resumes without another purchase. Saving preserves partially
handled units, buffer stock, reservations and the rest of the queue.
Space freight remains under **Freight**.

## Region construction

Press **B** in Region View or its isometric Colony view (**G**), select a building and click an empty hex.
Green and red outlines indicate placement validity. The panel shows cost,
construction time and rejection reasons. A regional placement uses the
centre of the local site. It checks technology, terrain and available
materials before charging the treasury. It draws available stock locally
first, then from adjacent H3 hexes in ascending index order, including
across region boundaries. This construction allowance stops after one hop.
Site View keeps its local payment rules, multi-building layouts and
two-bank bridge placement. Use Site View for precise shoreline placement.

Each pair of adjacent central modules gets a connector, except at the
open south berth of a barge port. Connections appear immediately. Both
ends must finish building, have positive capacity and be unpaused to carry
power or supplies. Idle modules can receive power and restart. Each
automatic power line carries 50 kW with 4% loss. A manually installed
line between the same endpoints controls that power path, including
when switched off. It does not interrupt access to production inventory.

Production searches the connected network breadth first, starting locally.
Miners and reclaimers can deposit output in reachable stores, smelters can
combine inputs and reserve output space, and factories can source metals.
If a reserved destination becomes disconnected, the batch waits for
reconnection. F4 in Site View shows connections under Power and storage
access under Industry. Removing a module cuts its automatic links.
Only the underlying installations and existing inventory records are saved.

## Accounting and simulation

The agency owns a primary depot, secondary receiving stores, installation
warehouses, batch orders and power infrastructure per body. The stockpile
property is a reference to the primary depot. The bridge shares it directly
with the active body. The treasury is shared by reference so advancing the
clock cannot undo a booking. A standalone CampaignState without a bound agency
continues to support earlier isolated simulation fixtures.

Resource quantities use kg, litres or whole units. Gas litres are referenced
to 0 °C and 101.325 kPa. Catalog volumes represent occupied storage. Stock
holds reduce availability while retaining occupied volume. Output holds
reserve future capacity. The production buffer holds issued inputs until a
recipe finishes. Completed output waits there if receipt fails. Warehouse
damage can reduce capacity below current fill. Surviving material stays
there until recovery. Dismantling queues a local recovery job.

AgencySimulation advances supply after surface work and part production
on the shared clock. A surface shipment's goods are in RoverState.Cargo.
The receiving hold records expected quantities. Space freight remains
reserved until departure, then the active manifest represents the load.
The last 100 completed deliveries are historical records. Inventory totals
include stationary inventory only. They exclude transit, work in progress
and recovery jobs.

The power allocator serves whole loads in priority and installation ID
order. It tries generation before batteries, calculates losses along
breadth-first paths and commits a draw only if the entire load fits.
Batteries charge from unused local generation. Solar output follows a
circular seasonal model and local hour angle, with weather and damage
modifiers. Mining uses a deterministic gameplay estimate. New bakes write
oreGradeV1 as a percentage based on relief, crater coverage and biome.
Existing bakes default to 20%. Depletion and surveys persist in the root.

## Recovery

Open **F4 → Inventory** at a depot to see remaining materials and work hours.
Each depot dispatches one technician. Use **Assign technician here** to change
priority or **Stand down recovery technician** to pause all unfinished work
at that site. Reassigning preserves completed hours. An offline depot pauses
work and collection. Completed lots wait for compatible local space while
the technician moves on. Freeing part of a store allows a partial receipt.

Warehouse contents, replaced parts from modernization and structural salvage
are separate lots. A wreck and a planned dismantling share one structural
receipt. Removing a destroyed smelter releases its reservations and queues
the materials in its buffer. Damage reduces yield and environmental damage
also increases losses from stored goods.

A smelter can reserve inputs across connected stores before it draws power.
An outage after issue leaves the batch interrupted with its buffer intact.
An Earth purchase reserves one compatible store at the destination, trying
the depot first. Cancellation releases that same reservation.

## Material history

Open **F4 → Materials** and select a resource at the bottom of the window.
The default scope is the current hex. Choose a local installation, its district
or the active body. A district uses current headquarters assignments. A history
line appears if either endpoint matches. Use **Older** and **Newer** to page
through the last 512 entries per body. The body balance covers the full campaign,
including the opening inventory of a migrated save.

Physical quantities include inaccessible stock, production buffers, recovery
lots, terminal buffers and loaded cargo. Reserved inputs remain in storage.
Only unreserved stock in accessible stores is free. Future output capacity and
scheduled deliveries add nothing. A surface shipment counts at its receiving
hex once loaded. Space freight leaves the source balance at departure and
enters the destination body in transit. An Earth purchase enters the balance
when it reaches a dock. Conversions consume inputs and create outputs in each
resource's native unit.

**Inspect local shortages** in Inventory opens the report. Expand a warning
to see reservations, order IDs and delivery locations. The report shows the
largest current gap per hex and resource across SOM minimums and batches
waiting for inputs. Warnings cover all resources in scope, even when the
history filter selects another item. A pending delivery does not close a
physical shortfall until the stock is available.

## Scope still open

- C0 terminal service and recipe balancing are provisional. Individual equipment
  transfers currently use surface routes only.
- C1 supports direct rover or barge trips. Multi-leg transshipment,
  cost-ranked route selection, dedicated flow overlays and forecast-based
  scheduling remain open. SOM thresholds are percentages of each target.
- C2 uses contracted freight with fixed mass and volume ceilings, estimated
  delta-v and automatic arrival. Physical vehicle assignment, technology
  gates, failed landings, diversion, and strategic map integration remain
  open. Existing guided flights are a separate simulation.
- C3 needs terrain horizons in live generation, fault and maintenance jobs
  for links, network history, load forecasts and network map controls.
- C4 needs atmospheric collection, research gates, geology calibration,
  region survey maps, industrial cost reports and longer autonomy tests.
  The current smelter hosts multiple processes.
- C5 needs campaign playthroughs and scaling tests with active fleets,
  thousands of simultaneous orders and multiple staffed jurisdictions.
