# M8 supply and industrial operations

This is an incremental implementation of [the inventory specification](https://github.com/Xenotriver/SpaceProgramManager/issues/37).
It changes the agency save format. Use a new campaign. Keep previous slots for
older versions of the game.

## Playing the current build

1. Open a land site on Earth. Press **F4** and found the depot, or place the
   first installation to anchor the founding inventory. Each new headquarters
   depot and expedition module includes 100 kWh of startup charge.
2. Open **Logistics**, choose a resource and quantity, and book delivery.
   The game debits the treasury and reserves space. A rail batch arrives at
   the next daily boundary. Additional orders on that lane wait for later
   batches. Port, rail and air have different limits. A player terminal
   increases throughput until its service expires after 720 game hours.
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

## Scope still open

- C0 needs civilian settlement services, separate unloading buffers,
  crew assignments for salvage, modernization recovery and unified cargo
  handling for individually
  tracked equipment. Existing hardware inventories are tied to the primary
  depot. Terminal service and recipe balancing are provisional.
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
  The open M7 integration issue has not been closed by this work.
