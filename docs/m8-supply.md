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
   store. For a [river transfer](#surface-deliveries), choose the two ports
   before selecting the first vehicle.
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
   ore into 8 kg of metals and 2 kg of minerals. Use a Component Workshop to process 2 kg of metals
   into a component, then produce two spare parts. Repairs use local parts
   when they cover the material bill. Credits remain payable.

The supply window pauses the clock. A successful command closes the window
and requests a save. Use F4 again to check the result.

## Agency space freight

For the first depot on a body use a contract and a module. Once two sites
have storage and operational pads, a fleet flight can connect them in either
direction. Earth, the Moon and Mars support all six routes.

1. Research Lunar Launchers for Earth–Moon and Deep Space Comms for Mars
   routes. Each engine also requires its own technology.
2. Supply the launch site's depot through normal surface logistics. Build
   and power a launch hangar and a pad there. In **Flight Control → Vehicle
   assembly**, the five-stage cargo template uses four RD-107, one RD-108,
   five RD-0105, eight large, four medium and two small tanks. Assembly
   consumes local parts and stage fuel. Leave the payload bay empty.
3. At the destination open **F4 → Freight**. Select the resource and
   quantity. Check the launcher, wet mass, propellant, work hours, date,
   price and blockers before booking. The bay holds at most 2,000 kg and
   4,000 L. The actual limit can be lower. The game checks the vehicle's
   lift-off thrust and staged ideal delta-v with a 100 kg cargo bus, descent
   consumables and 300 m/s of diversion reserve against the route budget.
   The pad must support the loaded mass and diameter.
4. Booking reserves a serial-numbered launcher, local goods, two kg of
   metals for packaging and one unit of chemicals per ten kg of bus and
   cargo, rounded up. It also reserves receiving space. The cost in credits
   is 20,000 plus 500 per hour of ground work and five times loaded payload
   kg times route delta-v in km/s. Cancellation refunds the booking until
   the first ground step issues the materials.
5. The local move to the pad takes one hour, handling takes two and vehicle
   preparation takes three. Loading needs one hour per 250 kg or 500 L,
   whichever takes longer, rounded up to a quarter hour. Ground access and
   pad outages can delay work or block launch. The next viable ephemeris
   window retains completed work, issued cargo and payment. Each launcher
   flies once. The existing guided Moon missions use their own flight model.

### Managing flights and risk

Open **M** or **Flight Control → Space freight**. Arrow keys move between
bodies and flights. Select a route row for its window, manifest, cost,
destination, work, delay and SOM forecast. Return arrows run on the other
side of the route. Completed routes are dashed. Amber flags a blockage or
a projected shortfall based on free stock, consumption and delivery deadlines.

Abort in the final hour or wait for automatic approach. If the pad goes
offline, the flight holds in orbit until you choose an action. Retry at the
original pad, confirm another site on that body or accept emergency losses.
A diversion reserves the new space before releasing the old one. Distance
determines the manoeuvre budget, time and price. Emergency landing applies
the material recovery fractions, rounding surviving whole units down.
**Dispatch**, the flight details and the body ledger show losses. A landed
vehicle waits with its surviving load until storage can accept it.

### SOM flight programs

In **Dispatch** set the receiving target, reserve, deadline and separate
permissions for rail purchases, surface transport and flights. In **Freight**
authorize the source, service (contract or a particular launch site), resource,
quantity, minimum percentage of that quantity, protected source stock,
maximum cost and interval. The staffed district compares that option with
local production and surface routes. It counts incoming reservations,
estimates lead time from the transfer window and reserves available hardware
against its budget. A profile needing a player decision shows the reason
under **Freight**. SOM does not choose an unauthorized route or divert a load.

Revoking a profile blocks further automatic launches. A prepared agency
flight waits for authorization or manual control. A scheduled automatic
contract without permission is cancelled and refunded at the departure gate.
A flight already underway retains its receiving reservation.

## Logistics centre

Open **F4 → Logistics** at any site to review surface traffic on this body.
Filter the list by cargo, receiving SOM district and status. Select a row to
see its carrier, load, stops, next action and time until that step. A blocked
trip can have an unknown ETA. **Open blockage** takes you to the affected
store, transfer point or stopped vehicle. Close the window to resume time.

The north-up map fits all matching routes. Arrows mark direction, squares
mark transfers and amber highlights the selected leg. The selected moving
vehicle follows its planned track. Other legs connect the booked stops.
Choose an idle vehicle, destination, resource and quantity to send a direct
load. Use **Dispatch** for equipment, relay routes, rescues and SOM policies.

P0 has first choice of the next available transfer vehicle. Cycling an
order's priority affects that shipment. Cycling a queued SOM request changes
the policy. Cancelling an empty approach or a pending transfer releases the
reservations and leaves stock at the pickup. Loaded vehicles finish the
current leg. Remove the SOM target to prevent a new request for the same
shortage.

## Surface deliveries

Open **F4 → Dispatch** at the destination. Leave both selectors on direct
for one trip. On Earth with hydrology enabled, build two operational barge
ports on navigable river banks. Choose **Load barge at** and **Unload barge at**,
then select a land vehicle at the source. The origin, ports and receiver
must be distinct. Park a barge on the first port's water part and a second
rover on the second port's land part to avoid empty approaches. The route
uses the actual banks, river classes, bridge openings and clearance.

The order reserves space at both ports and the receiver before the first
vehicle moves. Every leg takes 15 game minutes each for loading and unloading,
plus travel. Each port takes another 15 minutes to prepare the transfer.
If the store loses capacity, the vehicle holds its cargo. After unloading,
the port holds the goods for this shipment alone until the next vehicle is
available. Restore port service or send an empty carrier to continue. The
simulation retries a blocked pickup hourly. The same order number follows
the shipment across vehicles and saves. F4 shows the current leg, cargo,
carrier and arrival or waiting point.

For automatic replenishment, set the target and select **Lowest fleet cost
per unit** or **Shortest delivery time**. Use **Compare surface supply with
current stock** to preview a trip before saving the policy. SOM compares
direct and two-port options, including empty approaches, terrain, current
travel penalties, available capacity, mass and volume. Cost scores vehicle
kilometres plus handling time, with up to twice the weight for worn vehicles.
It is a comparison score with no additional credit charge. Time ranks the
estimated trips to cover the shortfall. Conditions and vehicle availability
can change before the handoff, so each port checks the next leg again.

SOM processes ready requests in priority order, protects the source reserve
and packs compatible goods for the same destination into remaining space.
For non-urgent requests it can fill an otherwise empty approach with a ready
reverse delivery of equal priority. P0 skips this extra handling. A vehicle
collecting an order is busy and its source stock is reserved. A port's
transient cargo never counts towards its own replenishment target.

## SOM forecasts

In **F4 → Dispatch**, choose any surface source or restrict pickups to one
site. This also applies to combined and return loads. Rail and space freight
require separate permission. Quantity sets the replenishment target.
Add materials for planned construction before placing buildings. Placement
deducts the paid bill from this allowance. The cap limits the combined
target and allowance. Source exports protect both the reserve and the build
allowance.

The forecast uses withdrawals from the site's receiving store over the last
72 hours available in the ledger. Two distinct consumption times establish
a rate. Processing, maintenance, manufacturing, fuel and events count.
Exports and one-time construction bills do not. Hours left assumes no new
deliveries and excludes committed stock and planned construction.

Each hour SOM compares free and inbound quantities with the larger of the
minimum and reserve, plus construction and expected consumption during
office response and delivery. Delivery time uses the available surface quote,
a matching freight window or the rail queue and unloading rate. The estimate
can change with fleet availability. A funding notice gives the credit gap
once per blockage. Raise the district limit or replenish agency funds.
An isolated office keeps its existing policy and capped budget until
reconnection or temporary delegation.

## Surface rescue

A nearby impact on the Moon or Mars can disable a carrier. One quarter of
impact target draws represent direct hits at full severity before shielding.
A vehicle at zero health is destroyed. The last completed route node, including
the bank or water part, is the rescue point. Closed crossings still trigger
rerouting and hourly retries. Open **F4 → Dispatch** to act.

- Repair a disabled carrier in two hours using one depot spare part.
- Send an idle vehicle with the same terrain mode. Cargo stays on the
  stranded vehicle until the replacement reaches it. An empty pickup can
  be reassigned without visiting the wreck. After unloading, a damaged
  carrier retains its reduced health. Wrecks leave the fleet.
- Abort the rescue to release the replacement or stop work. The spare part
  is spent when work starts. The shipment and reservations remain intact.
- At an existing storage site, end a material shipment and recover its
  survivors locally instead. This releases all onward holds. The crew needs
  one hour and compatible storage. Manage the job in **F4 → Inventory**.

A destroyed carrier retains the catalogue recovery fraction of each resource,
rounded down for indivisible items. Sealed serial equipment moves intact.
Dispatch lists recent losses by shipment or facility. A transit loss shrinks
all outstanding holds together. SOM can replace the missing quantity even
when surviving cargo still covers the reorder minimum.

## Equipment and local hangars

Open a site to select its hangar. Outside site view the equipment panels
default to the primary depot. A factory needs a receiving store at its hex.
Send a surface delivery to open one. Engine factories can still draw materials
over production links. Tank and payload orders use local materials and advance
in FIFO order at each hex while a factory there has power. The agency allows
eight outstanding part orders per body.

**F4 → Inventory** lists available equipment by design and short serial number.
To move one item, park an empty rover or barge at the origin and open
**F4 → Dispatch** at the destination. Select the vehicle and serial number.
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

## Starting orders and terminal choices

A new Earth agency has 10,000,000 credits, 250 kg of metals, 50 kg each of
electronics and composites, 20 kg of chemicals, 500 L of oxygen, 200 L of
water and 100 kg of food. These take 612.5 L of the depot's 10,000 L.
Warehouse capacity adds 2,500 L of dry storage or 600 L of cryogenic storage
per installation. Market deliveries reserve space at the receiving depot.
Move existing stock into compatible warehouses before booking a large load.

For a reproducible start, found a depot on suitable land and order 50 kg
of metals by rail for 950 credits. Build an engine factory at the same hex
for 350,000 credits, 20 kg of metals and 4 kg of electronics. After 24.25 h
the factory and delivery are ready. Tool and queue the first XLR11 for a
combined 150,000 credits and 18 kg of metals. Twelve hours at 5 kW fit in
the founding charge with no competing loads. The agency now has one engine,
9,499,050 credits and 262 kg of metals. Install generation for repeat runs.

At a city with all three civilian services, these orders fit together.
Times start from hour zero with clear docks and include quarter-hour rounding.

| Purpose | Load | Mass | Volume | Price | Available by |
|---|---|---:|---:|---:|---:|
| Emergency air | Electronics | 10 kg | 20 L | 450 cr | 6.25 h |
| Full rail batch | Metals | 8,000 kg | 1,600 L | 136,100 cr | 32 h |
| Bulk by sea | Metals | 30,000 kg | 6,000 L | 390,100 cr | 201.75 h |

Rail would cost 270 credits for the emergency load and arrive at hour 24.
Air cannot take the rail batch. Four civilian trains could bring the bulk
order earlier for 510,400 credits. Food fills the volume limit first at
6,000 kg by rail or 40,000 kg by sea, before checking depot space.

Level 1 rail cuts an 8,000 kg bill to 108,000 credits. Nine such loads save
252,900 credits against the 250,000-credit construction fee, before pricing
the 20 kg of metals. Continued service costs 5,000 credits every 720 hours.
A single small order saves little. Keep civilian access for occasional use.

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

Open **Build** in Region, Colony or Site. The tabs cover Power, Life &
housing, Science & radio, Extraction, Water & fuel, Factories, Storage,
Transport and Launch sites. Hover a tab for the list. Site also supports
bridge placement. Press **B** to toggle regional placement. Site keeps
**B** for the office budget.

The **Layout** picker on all six C4 installations selects one, two or three
equipment lines on the same connection deck. Medium is the default.
Production rules, construction costs and power draw are shared across layouts.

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
Miners and reclaimers can deposit output in reachable stores, specialist plants can
combine inputs and reserve output space, and factories can source metals.
If a reserved destination becomes disconnected, the batch waits for
reconnection. F4 in Site View shows connections under Power and storage
access under Industry. Removing a module cuts its automatic links.
Only the underlying installations and existing inventory records are saved.

## Recovery crews

**F4 → Inventory** lists local recovery jobs. A body has one mobile crew
based at its primary depot. It works in queue order while the depot is
accessible. Assign the district specialist to handle a second job. A change
of specialist, loss of jurisdiction or unpaid staff stops that job until
coverage returns or you assign another crew. Choose a crew to resume a
paused job. Completed batches wait for a compatible store on the work hex
and release the crew immediately. Free space or deliver a local store there.

Warehouse damage applies the catalogue loss once. Dismantling moves the
survivors into a separate one-hour job. Finish or cancel outstanding storage
reservations first. Structural recovery takes a quarter of construction time
with a minimum of one hour. Multiply the original bill by each resource's
recovery fraction and the remaining condition (15% for wrecks). Environmental
damage reduces this yield by another quarter. Round whole items down.
An upgrade displaces at most the original quantity of each resource in its
replacement bill and takes one crew hour to salvage. The new parts remain
installed. Credits have no salvage value.

## Material ledger

Open **F4 → Ledger**, choose a resource and select the site, its SOM district,
the whole body or a local installation. District totals use the headquarters
that owns the region. An unclaimed region has no district total. A warehouse
shows its own stock. A production installation shows its batch buffer and
related movements, including issues from connected stores.

**Stored** includes inaccessible and reserved stock. **Free** excludes both.
An incoming capacity hold is a promise of space, even before departure.
Transit counts actual surface cargo, inbound space manifests after issue
and uncleared dock contents at the destination. Production and recovery
buffers are separate. Adding reservations to physical quantities would
double-count material.

The body balance starts with founding stock or the stationary contents of
an earlier v10 save. Receipts increase it. Issues and warehouse losses
decrease it. A transfer records the two sides at their respective stores.
A production order issues inputs when work starts and posts a receipt on
putaway or cancellation. The last 256 movements per body include game time,
reason, route, amount and an order or installation ID when applicable.
The balance includes older movements after they leave the list.

A shortage appears when free stock falls below an SOM minimum or a batch
lacks an input. The ledger shows the largest current shortfall per resource
and destination, with a blocking hold or incoming order when available.
Open its delivery site to arrange transport. Match the short order ID to the
terminal queue. Reopening the ledger refreshes the same shortage until the
material is available.

## Atmospheric CO₂ on Mars

Build the **Atmospheric CO₂ Collector** on Mars for 150,000 credits, 15 kg
of metals and 3 kg of electronics. Construction takes 24 hours. An undamaged
unit draws 5 kW and supplies 250 standard litres per hour of `co2_scrubbed`.
Each operating hour costs 12 credits and 0.05 kg of local filter chemicals.
The normal damage, preventive service and repair rules apply.

A full quarter-hour of output needs 0.3125 L of compressed storage. Use a
gas-compatible depot, outpost or module-connected store. Dry warehouses
and cryogenic-only tanks cannot accept this gas. An offline or full store,
reserved space, unpaid upkeep or a power shortage can stop collection.
The collector checks storage again on delivery and resumes automatically
when conditions permit. Check **F4 → Industry** for the reason.

**Ledger** labels receipts as Atmosphere. They leave ore, ice and regolith
untouched. Four operating hours supply the 1,000 L of CO₂ needed for a
methane batch. Ship it by rover or consume it locally with 4,000 L of
hydrogen. The Methane Reactor recipe takes two hours and produces
1,000 L of methane and 1.61 L of water.

## Industry and production planning

Open **F4 → Industry** at a site. Choose a resource and quantity to see
a production estimate. Each batch needs one installation and the listed
research. Idle plants draw no process power. The energy figures assume
undamaged equipment. Outputs include all usable co-products. Gas densities
are rounded, so electrolysis and synthesis report the residual mass as loss.

| Plant | Research | Batch | Hours | kWh |
|---|---|---|---:|---:|
| Regolith Sorter | Smelting | 10 kg regolith → 2 kg glass + 8 kg minerals | 1 | 10 |
| Smelter | Smelting | 10 kg ore → 8 kg metals + 2 kg minerals | 2 | 200 |
| Component Workshop | Precision Fabrication | 2 kg metals → 1 component, or 1 component → 2 parts | 1 | 20 |
| Water Treatment | Ice Extraction | 10 kg ice → 10 L water | 1 | 12 |
| Electrolyzer | Industrial Electrochemistry | 1 L water → 620 L oxygen + 1,240 L hydrogen | 2 | 60 |
| Methane Reactor | Industrial Electrochemistry | 1,000 L CO₂ + 4,000 L hydrogen → 1,000 L methane + 1.61 L water | 2 | 80 |

In **Dispatch**, set the final stock target, routing preference and optional
deadline in hours from now. The deadline stays fixed for that policy. SOM
compares local production, surface deliveries, authorized freight profiles
and permitted rail purchases. It minimizes estimated lateness first, then
unit cost or time. Surface cost is a fleet score. Times are estimates and
partial deliveries are compared by their next arrival. Materials in reachable
stores count toward intermediate requirements. Each hour the planner checks
for cycles and rebuilds the remaining chain. Starting local production keeps the stock target active
even after one batch crosses the reorder threshold. It books one plant or transport
operation at a time, previews the next grid allocation and commits power
per tick. It never locks the entire future power supply. Actual departures
and starts retain their normal inventory and capacity checks.

Use **Inspect shortage** to find the active batch, see its blocker and
change dispatch order within the installation's power tier. A damaged
plant keeps issued materials. The remaining time changes with capacity.
A stopped batch waits for repair or cancellation. The report shows current
plant assignments and estimates depletion from recent extraction and
survey bounds.

The report covers up to 72 game hours, limited by the last 256 ledger
entries. Import share divides inbound receipts by all local and inbound
receipts. Local coverage divides local production and recovery by recorded
use, capped at 100%. A dash means no denominator. These are flow ratios,
not provenance tracking of opening stock.

Standard costs use 1 cr/kg of feedstock, 0.1 cr/kWh, 4 cr/h labour and
1 cr/h upkeep. Co-products share costs by recovered mass. Imported inputs
replace their share of upstream production. Transport uses retained freight
charges by mass, terminal charges excluding the 10 cr/unit goods price,
and a surface allowance of 0.25 cr/kg. Estimates do not debit the treasury.
For example, one locally made spare part uses half a component and one
mass-allocated tenth of a smelting batch. Before transport it costs
1 + 4 + 4.8 + 1.2 = 11 cr.

## Regional survey map

Before founding a depot, open any site and choose **F4 → Industry**.
Select a cell on the region map, compare estimates and use **Open selected
site** to visit it. Survey coverage shows orbital observations in blue,
surface surveys in teal and laboratory analyses in gold. Other layers
compare the lower bounds of ore, ice, regolith, ore grade and mining effort
within this region. A low ice estimate can still include zero.

An idle or docked rover with positive health, or an operating lab, can
survey its own hex. Only an operating lab there can complete the second
study. Each surface interval is one fifth as wide as its orbital interval.
Laboratory results show remaining quantities. Browsing creates no deposits.
Mining and surveys share one persistent record per fine hex.

These are modeled gameplay estimates. The regional ore proxy uses relief,
impact coverage and biome. Model 2 adjusts grade, mass and work per kilogram
using elevation, crater class and local terrain. The real bakes derive lunar
mare and Martian volcanic and canyon biomes from USGS geology maps. Synthetic
bakes use their own terrain. The model assumes higher enrichment in basaltic
terrain and more work in rugged terrain. Polar biomes and latitude inform
ice availability, with a higher potential in lunar polar craters. No input
map measures local ore tonnage. At 100% effort a miner handles 10 kg/h of
ore and regolith combined and an ice extractor handles 5 kg/h. At 150%
effort each rate falls to two thirds.

## Power network map

Open **F4 → Power** from any site on the body. The diagram covers all
developed regions, including settlements running in the background. Select
a numbered site or a line on the map or use the two lists. **Local** fits
the selected site and its neighbours when distant sites crowd the map.

- G marks generators, L marks loads and B marks batteries. An amber ring
  means the site has no online path to the depot. A separate circuit may
  still supply itself. Red lettering indicates unmet demand.
- Arrows follow power delivery. Dashed lines are offline. A red line
  blocked at least one whole load. Select it to see the rating, committed
  flow, loss rate, lost kW and the installations supplied or blocked.
  A rejected draw can leave actual flow at zero.
- Select a store to build to a neighbour or expand battery capacity.
  Select a manual line for switching, repair, service and upgrades.
  At any site, cycle a load's priority or restore its automatic priority,
  inspect solar output, change district permissions or forecast its circuit.
- The current balance projects a 15-minute dispatch at the current sun
  angle on a private copy. It reflects completed work and switch changes
  immediately. The charts below show past mean generation, demand and
  delivery in kW and stored energy in kWh. A partial interval can include
  time before a repair. Close F4 to resume the simulation.

## SOM power reserves

At a claimed site in **F4 → Power**, enable reserve control, choose a
minimum and a higher restart percentage, and set the last priority allowed
to draw emergency power. The permission applies to the SOM district.
An isolated local office keeps its last instructions. Suspended offices
cannot restrict batteries. Manual pause always wins.

The default settings protect P0 and P1. As charge falls, P4 loses battery
access at 33⅓%, P3 at 26⅔% and P2 at 20%. The thresholds divide the gap
between reserve and restart evenly across unprotected priorities. Each
source enforces its own floor even across transmission lines. A restricted
battery gets first claim on local surplus up to its charge rate and restart
level (40% by default). Excess generation and other sources remain usable.
The forecast applies the same rules. Recent SOM decisions show the site,
charge and reason for each change.

Without power a production batch keeps its buffer and hours worked. A
warehouse closes to transfers and a failed radio link delays surface cargo.
These operations resume when supplied. SOM never toggles the player's
pause switch.

## Power history and forecast

After founding a depot, open **F4 → Power**. Use **intervals back** to move
from the latest reading through up to 720 samples for the whole body.
Each sample covers at most one game hour. Mean generation, demand and
served power use kW. Energy totals use kWh and include line input at each
hop, line losses, battery conversion losses and charge left at the end.
The gap between demand and delivery measures unmet demand.

Select **Forecast power for this circuit** to project the selected site's
network through the first generating step after darkness. If solar
generation never stops or never resumes, the forecast ends after one
local solar day rounded up to a 15-minute step. The result shows demand,
unserved energy, initial and final charge, and the first shortage for
each priority with a load. P0 receives power first.

The forecast uses a private copy of batteries and lines. It includes
committed work, service expiry, local sun angles, terrain shadows and
the expiry of current weather. Manual switches and unrepaired faults
isolate sites. Present loads and other generation remain constant.
Future orders, new incidents and new SOM decisions can change the result.

## Transmission lines

Open **F4 → Power** at a store and connect an adjacent store. The first
endpoint supplies the materials for the entire life of the line. Costs are
paid once, before work begins. Insufficient unreserved local stock or credits
blocks the whole transaction.

| Work | Hours | Credits | Metals | Electronics |
|---|---:|---:|---:|---:|
| Build | 4 | 10,000 | 5 | 1 |
| Service | 1 | 500 | 1 | 0 |
| Repair | 2 | 2,000 | 2 | 1 |
| Upgrade | 6 | 15,000 | 8 | 2 |

New lines carry 50 kW with 4% loss. Each upgrade through L3 doubles the
rating and halves the loss. Work disconnects the line for its full duration.
A completed line can carry power in the next simulation interval. Opening
the switch keeps it disconnected even after work ends. The grid searches
available routes again on each draw. A manual line takes precedence over
an automatic module cable between the same endpoints.

Service falls due after 720 connected hours. Overdue lines trip. Nearby
impacts and unshielded solar storms can trip one online line touching the
affected region. The SOM responsible for the first endpoint can service
a line in the last 24 operating hours or repair a fault. Enable preventive
work, technical repairs for wear or environmental repairs for storm and
impact damage. Office response time, isolation permissions, remaining
district budget, local materials and agency credits apply. The SOM leaves
manually isolated lines alone.

## Solar generation

At an array site, **F4 → Power** shows the Sun's elevation and bearing,
the terrain angle in that direction and the array's current output. Check
the operation state first. Night gives zero clear-sky power. During daylight,
the terrain, weather and damage rows show successive losses in kW. A shaded
array recovers automatically once the Sun clears the ridge. An eastern ridge
can block morning production while leaving the afternoon clear.

[Live generation](architecture.md#live-solar-generation) uses heights within
two fine-cell rings on all three bodies, including across region boundaries.
The annual placement score remains a separate estimate.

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
on the shared clock. A loaded vehicle carries goods in RoverState.Cargo.
Goods awaiting pickup are reserved in the source or port inventory.
The receiving hold records expected quantities. Contracted freight remains
reserved until departure. Agency freight issues at the start of pad work.
The active manifest represents the load after issue.
The last 100 completed deliveries are historical records. Inventory totals
include stationary inventory only. They exclude transit, work in progress
and recovery jobs.

The power allocator serves whole loads in priority and installation ID
order. It tries generation before batteries, calculates losses along
breadth-first paths and commits a draw only if the entire load fits.
Batteries charge from unused local generation. Mining uses a deterministic
gameplay estimate. New bakes write
oreGradeV1 as a percentage based on relief, crater coverage and biome.
Existing bakes default to 20%. Depletion and surveys persist in the root.

## Scope still open

- C0 covers the founding supply loop. Individual equipment transfers
  currently use surface routes only. Long campaign balance belongs to C5.
- C2 uses a strategic transfer estimate. Detailed guidance, insertion and
  telemetry remain in the dedicated orbital and lunar flight simulators.
  Diversions are between equipped sites on the arrival body.
- C5 needs campaign playthroughs and scaling tests with active fleets,
  thousands of simultaneous orders and multiple staffed jurisdictions.
