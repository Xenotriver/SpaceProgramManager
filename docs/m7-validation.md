# M7.C14 on the M8 supply preview

Local Windows verification of [#21](https://github.com/Xenotriver/SpaceProgramManager/issues/21)
on 2026-12-16, base `0fe9e50`. [CI run 53](https://github.com/Xenotriver/SpaceProgramManager/actions/runs/49817869231)
passed on the base commit. The new tests ran locally. Debug solution build
passed with two NU1900 warnings (NuGet vulnerability feed unavailable).
All 450 xUnit cases passed. The separate opt-in industrial stress workloads
return early by default. All 33 Python tests passed with SPM_REAL_EARTH
pointing to data/earth.

## Scenario evidence

| Scenario | Automated evidence in Sim.Tests |
|---|---|
| Direct settlement, habitat upgrade and SOM hire | SimulationTests, AdministrationTests and the staffed site in SupplyTests exercise placement, retained residence, hiring and budgeted supply. |
| Local offices, chained expansion, overlap and manual transfer | JurisdictionTests checks district and local ownership, including irregular chains and persisted claims. |
| Overload and delegation | DistrictOperationsTests checks infrastructure moves once, headquarters retains one coordination unit and manual repair remains available. |
| Budget exhaustion and supplement | Two 30,000 bills share one limit. One supplement covers the second bill. The next month clears the supplement. |
| Repairs and upgrades | DistrictOperationsTests checks technical and environmental permissions, rebuilding, research, service persistence and manual intervention without duplicate charges. |
| Broken relay, isolation, delegate and rejected expansion | JurisdictionTests checks reconnection by a member, refusal of new claims and upgrades, reload and recovery. DistrictOperationsTests checks frozen permissions and limits. |
| Body switches and ongoing work | AgencySimulationTests compares observed and remote production, scheduled pauses, factory orders and events. MissionTests and SimulationTests check single payouts across expiry and reload. |
| Save during operations | AdministrationScaleTests reloads the v10 agency and v7 local state after four hours. AgencyCampaignStoreTests checks v7–v9 agency archival and refuses changed fingerprints without overwrite. Earlier agency campaigns have no automatic upgrade to v10. |

These are component and integration checks. They do not constitute a single
continuous UI playthrough or prove every possible ordering of events.

## District simulation

Run the following command twice to compare local variability.

```powershell
dotnet test Sim.Tests/Sim.Tests.csproj -c Release --filter "FullyQualifiedName~AdministrationScaleTests|FullyQualifiedName~ThreeDevelopedBodies" --logger "console;verbosity=detailed"
```

One Release run, synthetic Moon settlement with one powered headquarters,
one SOM and small arrays, eight simultaneous failures, random failures off.
Each path advances 24 hours in 96 quarter-hour steps. The second alternates
tiers hourly and reloads at hour four. Timing includes Advance only, excludes
disk I/O and includes first-use costs. Differences between columns do not
establish a speed advantage.

| Buildings | Initial AC load / capacity | Initial response estimate (h) | Observed ms/step | Switching ms/step |
|---:|---:|---:|---:|---:|
| 10 | 14.5 / 12 | 5.17 | 0.410 | 0.112 |
| 100 | 149.5 / 12 | 230.17 | 0.384 | 0.351 |
| 1000 | 1499.5 / 12 | 2480.17 | 3.845 | 3.629 |

Both paths agreed on final workload, credits, spending, funding request and
local parts. Payroll was 960 per day for the SOM (40/h versus 20/h for a
local administrator). At ten buildings one repair consumed the entire
30,000 allowance and three parts. Neither larger settlement reached its
first repair within a day. Initial delays change as experience accrues.
Splitting work across regions matters because a region has one owner.
An extra office cannot divide the load inside one dense region.

Three synthetic producing bodies shared 10,000 steps in 695.90 ms
(2,500 game hours). This measures one plant per body. A provisional local
investigation threshold is 5 ms per average step at 1000 buildings, one
quarter of the existing 20 ms frame budget. Four steps at that threshold
would consume the entire frame before drawing. Repeat measurements before
attributing a regression. No machine-dependent timing assertions run in CI.

## Area and diorama

Use the [district commands](planetary-navigation.md#administrative-area-checks-m7c10).
Godot 4.7.2 .NET headless, local Earth, terrain, 12 warmup and 180 measured
frames. Load measures first district geometry after the geographic view.

| Regions | Offices | Flat / iso p95 ms | Flat / iso load ms |
|---:|---:|---:|---:|
| 19 | 1 | 6.94 / 6.94 | 196 / 193 |
| 37 | 13 | 6.90 / 6.94 | 433 / 392 |
| 61 | 31 | 6.94 / 6.94 | 640 / 601 |
| 127 | 85 | 8.33 / 17.13 | 1315 / 1270 |
| 28 after outage | 4 | — / 6.94 | — / 302 |

All nine runs passed the 20 ms p95 gate. Pause/resume took 4.25–11.05 ms
without rebuilding geometry. The largest initial load exceeded a second.
Headless measurements exclude interactive GPU presentation.

## Remaining acceptance work

Keep #21 open. Compare manual interventions and unresolved requests over
the same month in a distributed settlement before and after delegation.
Include the extra payroll and coordination load. Check visible stalls on
entry and during boundary changes with 127 regions on a rendered client.
These results establish accounting and timing baselines. They leave the
player effort and acceptable response-time balance open.
