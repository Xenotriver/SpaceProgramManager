using H3;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.Site;
using Sim.World;

namespace Sim.Tests;

public class SupplyRiverTransferTests
{
    [Fact]
    public void TwoPortsKeepOneShipmentThroughMissingBargeCapacityLossAndReload()
    {
        var data = TestBakes.Find("earth");
        if (data == null) return;
        using var world = BodyWorld.Open("earth", data);
        if (world.RiverData is not { } rivers) return;

        // Adjacent class-5 ports on opposite banks, each next to an unsplit land hex.
        var synthetic = world.Manifest.Sources["dem"].Contains("Synthetic");
        var (source, first, second, target) = synthetic
            ? (604026890583277567UL, 604026938230571007UL, 604026938096353279UL, 604026938364788735UL)
            : (604026497056899071UL, 604026497593769983UL, 604026503902003199UL, 604026501351866367UL);
        var region = (ulong)HexGrid.Region(new H3Index(first), world.RegionResolution);
        var tile = world.GetRegion(region);
        var registry = BuildingCatalogue.RegistryFor("earth");
        var state = new CampaignState(world, registry);
        state.EnableHydrology(rivers.Id);
        Ground Port(ulong hex, int bank)
        {
            var ordinal = tile.Cells.ToList().FindIndex(h => (ulong)h == hex);
            Ground At(LocalCell c) => rivers.At(tile.Cells[ordinal], tile.Biome(ordinal, world.Biomes), c);
            var shore = LocalGrid.Cells.First(c => At(c).Bank && At(c).Land == bank);
            var port = registry.All[RoverCatalogue.PortDefId] with { BuildTimeHours = 0 };
            var result = state.TryPlace(port, tile, ordinal, shore);
            Assert.True(result.Success, result.Error);
            return At(shore);
        }

        var inlet = Port(first, synthetic ? 0 : 1);
        var outlet = Port(second, 0);
        var firstRover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationRegion = region, LocationHex = source };
        var barge = new RoverState { DefId = RoverCatalogue.BargeId, LocationRegion = region,
            LocationHex = first, LocationPart = inlet.Water };
        var lastRover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationRegion = region,
            LocationHex = second, LocationPart = outlet.Land };
        state.Meta.Rovers.AddRange([firstRover, barge, lastRover]);

        var fingerprint = BakeFingerprint.From(world.Manifest);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = fingerprint });
        agency.RiverDataset = rivers.Id;
        agency.RngState = agency.RngSeed = 42;
        var body = agency.Body("earth");
        body.Depot.Hex = source;
        body.Outposts.Add(target, new Inventory { Hex = target });
        foreach (var hex in new[] { first, second })
        {
            body.Outposts[hex] = new Inventory { Hex = hex };
            body.Grid.Batteries[hex] = new Battery { MaxKw = 100, EnergyKwh = 500, CapacityKwh = 500 };
        }

        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var root = new AgencyCampaignStore(dir.FullName);
            var shard = new CampaignStore(Path.Combine(dir.FullName, "earth"));
            // Bind the new port stores to the agency ledger as on campaign startup.
            root.Save(agency);
            agency = root.Load(agency.Fingerprints);
            body = agency.Body("earth");
            var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
            body.At(second)!.CapacityFraction = 0;
            Assert.False(state.ShipVia(firstRover.Id, region, target, "metals", 30, first, second).Success);
            Assert.All(body.Inventories(), store => Assert.Empty(store.Holds));
            Assert.Empty(body.Surface);
            Assert.Empty(firstRover.Cargo);
            body.At(second)!.CapacityFraction = 1;
            var quote = state.QuoteSurface(new Demand(target, "metals", 15, 30, 30, 0, 1));
            Assert.NotNull(quote);
            Assert.Equal(new[] { first, second }, quote.Ports.Select(p => p.Hex));
            Assert.Equal(firstRover.Id, quote.RoverId);
            Assert.Equal(0, quote.EmptyKm);
            Assert.Empty(body.Surface);
            var sent = state.ShipVia(firstRover.Id, region, target, "metals", 30, first, second);
            Assert.True(sent.Success, sent.Message);
            var id = Assert.Single(body.Surface).Id;
            foreach (var hex in new[] { first, second, target })
                Assert.Equal(30, body.At(hex)!.Holds[id].Outputs["metals"]);
            Assert.Equal(30, firstRover.Cargo["metals"]);
            Assert.Equal(.25, firstRover.DepartureGameHour);
            Assert.Equal(inlet.Land, firstRover.DestinationPart);
            barge.Health = 0;
            sim.Advance(4);
            Assert.Null(Assert.Single(body.Surface).RoverId);
            Assert.Empty(firstRover.Cargo);
            Assert.Equal(30, body.At(first)!.Holds[id].Inputs["metals"]);
            Assert.Equal(30, body.At(first)!.Stock["metals"]);
            Assert.Equal(0, body.At(first)!.Available("metals"));

            shard.SaveRegion(region, state.Buildings(region));
            shard.SaveMeta(state.Meta, fingerprint);
            root.Save(agency);
            var committed = File.ReadAllBytes(root.MetaPath);
            var capacity = body.At(second)!.Holds[id].Outputs;
            capacity["metals"]--;
            Assert.Throws<InvalidDataException>(() => root.Save(agency));
            Assert.Equal(committed, File.ReadAllBytes(root.MetaPath));
            capacity["metals"]++;
            Finish(state, sim, body);

            var cancelled = root.Load(agency.Fingerprints);
            var cancelState = new CampaignState(world, registry);
            cancelState.EnableHydrology(cancelled.RiverDataset!);
            cancelState.RestoreMeta(shard.LoadMeta(fingerprint));
            new AgencySimulation(cancelled, new Dictionary<string, CampaignState> { ["earth"] = cancelState });
            Assert.True(cancelState.CancelSurface(id));
            Assert.Equal(30, cancelled.Body("earth").At(first)!.Available("metals"));
            Assert.All(cancelled.Body("earth").Inventories(), store => Assert.Empty(store.Holds));

            var loaded = root.Load(agency.Fingerprints);
            var restored = new CampaignState(world, registry);
            restored.EnableHydrology(loaded.RiverDataset!);
            restored.RestoreMeta(shard.LoadMeta(fingerprint));
            Assert.Equal(2, restored.InstallRegion(shard.LoadRegion(region), tile).Loaded);
            restored.ValidateWaterways();
            var resumed = new AgencySimulation(loaded, new Dictionary<string, CampaignState> { ["earth"] = restored });
            Finish(restored, resumed, loaded.Body("earth"));
            Assert.Equal(agency.GameTimeHours, loaded.GameTimeHours);
            Assert.Equal(agency.RngState, loaded.RngState);
            Assert.Equal(agency.Credits, loaded.Credits);
            Assert.Equal(body.Ledger.History.ToArray(), loaded.Body("earth").Ledger.History.ToArray());

            // A wreck on the reloaded return trip shrinks the two remaining
            // capacity holds. No stock or reservation reappears upstream.
            var remote = loaded.Body("earth");
            Assert.True(restored.ShipVia(lastRover.Id, region, source, "metals", 30, second, first).Success);
            var returning = Assert.Single(remote.Surface);
            for (int i = 0; i < 20 && returning.RoverId != barge.Id; i++) resumed.Advance(.25);
            Assert.Equal(barge.Id, returning.RoverId);
            Assert.True(restored.DamageCarrier(returning.Id, 100));
            Assert.False(remote.At(second)!.Holds.ContainsKey(returning.Id));
            Assert.Equal(24, remote.At(first)!.Holds[returning.Id].Outputs["metals"]);
            Assert.Equal(24, remote.Depot.Holds[returning.Id].Outputs["metals"]);
            Assert.False(restored.SendReplacement(returning.Id, firstRover.Id));
            var relief = new RoverState { DefId = RoverCatalogue.BargeId, LocationRegion = region,
                LocationHex = second, LocationPart = outlet.Water };
            restored.Meta.Rovers.Add(relief);
            Assert.True(restored.SendReplacement(returning.Id, relief.Id));
            restored.ValidateSurfaceCargo();
            root.Save(loaded);
            resumed.Advance(10);
            Assert.Empty(remote.Surface);
            Assert.All(remote.Inventories(), store => Assert.Empty(store.Holds));
            Assert.Equal(250, remote.Total("metals") + remote.Losses[returning.Id]["metals"]);

            // Return a serialised unit over the same banks in reverse. The
            // hangar at the transfer point cannot issue it during the wait.
            var tank = new EquipmentUnit(Guid.NewGuid(), EquipmentKind.Tank, "small_tank")
                { Hex = target, History = [new("Produced", target)] };
            body.Equipment.Add(tank);
            barge.Health = 0;
            var reverse = state.ShipEquipment(lastRover.Id, region, source, tank.Id, second, first);
            Assert.True(reverse.Success, reverse.Message);
            sim.Advance(3);
            Assert.Equal(second, tank.Hex);
            Assert.Equal(EquipmentStatus.InTransit, tank.Status);
            Assert.Empty(body.StoredAt(second));
            root.Save(agency);
            barge.Health = 100;
            sim.Advance(8);
            Assert.Equal(tank.Id, Assert.Single(body.StoredAt(source)).Id);
            Assert.Empty(body.Surface);
            Assert.Equal(2, tank.History.Count(e => e.Action == "Transferred"));
            root.Save(agency);

            void Finish(CampaignState current, AgencySimulation clock, AgencyBodyState local)
            {
                var boat = current.Rovers.Single(r => r.Id == barge.Id);
                var destination = current.Rovers.Single(r => r.Id == lastRover.Id);
                Assert.Equal(id, Assert.Single(local.Surface).Id);
                boat.Health = 100;
                for (int i = 0; i < 12 && boat.Cargo.Count == 0; i++) clock.Advance(.25);
                Assert.Equal(boat.Id, Assert.Single(local.Surface).RoverId);
                Assert.Equal(30, boat.Cargo["metals"]);
                var port = local.At(second)!;
                port.CapacityFraction = 0;
                clock.Advance(3);
                Assert.Equal(second, boat.LocationHex);
                Assert.Equal(30, boat.Cargo["metals"]);
                Assert.Equal(30, port.Holds[id].Outputs["metals"]);
                port.CapacityFraction = 1;
                for (int i = 0; i < 12 && destination.Cargo.Count == 0; i++) clock.Advance(.25);
                Assert.Equal(destination.Id, Assert.Single(local.Surface).RoverId);
                Assert.Equal(30, destination.Cargo["metals"]);
                Assert.Equal(id, Assert.Single(local.Surface).Id);
                clock.Advance(4);
                Assert.Empty(local.Surface);
                Assert.All(current.Rovers, r => Assert.Empty(r.Cargo));
                Assert.All(local.Inventories(), store => Assert.Empty(store.Holds));
                Assert.Equal(30, local.At(target)!.Available("metals"));
                Assert.Equal(250, local.Total("metals"));
                Assert.Equal(local.Total("metals"), local.Ledger.Balances["metals"].Expected);
            }
        }
        finally { dir.Delete(true); }
    }
}
