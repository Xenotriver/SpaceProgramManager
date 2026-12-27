using System.Text.Json.Nodes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.World;

namespace Sim.Tests;

public class TerminalQueueTests : IDisposable
{
    private static readonly ulong Warsaw = (ulong)HexGrid.FromLatLon(52.230872, 21.005347, 6);
    private readonly DirectoryInfo _slot = Directory.CreateTempSubdirectory();
    public void Dispose() => _slot.Delete(true);

    private static AgencyCampaign Create()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = new("earth", 6, 3, 41162, "earth") });
        var depot = agency.Body("earth").Depot;
        depot.Hex = Warsaw;
        depot.Stock.Clear();
        return agency;
    }

    private static void At(AgencyCampaign agency, double hour)
    {
        agency.GameTimeHours = hour;
        agency.AdvanceSupply();
    }

    [Fact]
    public void FullPortLoadKeepsExactlyReservedDepotSaveableOnEveryTick()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
        if (world.RiverData is { } rivers) state.EnableHydrology(rivers.Id);
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var port = SettlementDirectory.ForResolution(world.FineResolution).Cities
            .Where(c => c.Services.Contains(Terminal.Port)).Select(state.SettlementSite)
            .First(id => id is { } h && state.TerminalSite(h).Waterfront)!.Value;
        var depot = agency.Body("earth").Depot;
        depot.Hex = port;
        depot.Stock.Clear();
        Assert.True(agency.Purchase(port, Terminal.Port, "metals", 50000));
        Assert.False(agency.Purchase(port, Terminal.Port, "metals", 1));
        var store = new AgencyCampaignStore(_slot.FullName);
        At(agency, 168);
        for (var tick = 1; tick <= 224; tick++)
        {
            At(agency, 168 + tick * .25);
            Assert.True(depot.Valid(), $"Capacity mismatch at tick {tick}");
            Assert.Equal(10000, depot.Occupied + depot.Reserved, 7);
            if (tick == 112)
            {
                store.Save(agency);
                agency = store.Load(agency.Fingerprints);
                depot = agency.Body("earth").Depot;
            }
        }
        Assert.Empty(agency.Shipments);
        Assert.Empty(depot.Holds);
        Assert.Equal(50000, depot.Available("metals"), 7);
        Assert.Single(agency.Delivered);
    }

    [Fact]
    public void DestinationMassAndStorageClassAreCheckedBeforeCharging()
    {
        var agency = Create();
        var hex = (ulong)HexGrid.Neighbors(new H3.H3Index(Warsaw))[0];
        var depot = new Inventory { Hex = hex, MaxKg = 10, MaxLitres = 100, Storage = StorageKind.General };
        agency.Body("earth").Outposts[hex] = depot;
        var credits = agency.Credits;
        Assert.False(agency.Purchase(hex, Terminal.Rail, "water", 1));
        Assert.False(agency.Purchase(hex, Terminal.Air, "metals", 11));
        Assert.Empty(depot.Holds);
        Assert.Equal(credits, agency.Credits);
        Assert.True(agency.Purchase(hex, Terminal.Air, "metals", 10));
        At(agency, 6);
        Assert.False(agency.Purchase(hex, Terminal.Rail, "metals", 1));
        At(agency, 6.25);
        Assert.Equal(10, depot.Available("metals"));
    }

    [Fact]
    public void FullDockHoldsBackTheNextBatchAndResumesWithoutChargingTwice()
    {
        var agency = Create();
        var depot = agency.Body("earth").Depot;
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "metals", 8000));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "metals", 2000));
        var paid = agency.Credits;
        var first = agency.Shipments[0];
        var second = agency.Shipments[1];
        depot.Accessible = false;
        At(agency, 48);
        Assert.Equal(ShipmentStage.AwaitingStorage, first.Stage);
        var buffer = first.Handling!.Buffer!;
        Assert.Equal(buffer.MaxKg, Inventory.Mass(buffer.Stock));
        Assert.Equal(ShipmentStage.WaitingForBuffer, second.Stage);
        Assert.Null(second.Handling!.Buffer);
        Assert.Empty(depot.Stock);
        Assert.False(agency.CancelShipment(first.Id));
        depot.Accessible = true;
        At(agency, 48.5);
        Assert.Equal(500, depot.Available("metals"));
        Assert.Equal(7500, buffer.Stock["metals"]);
        Assert.Equal(7500, depot.Holds[first.Id].Outputs["metals"]);
        Assert.Equal(2000, depot.Holds[second.Id].Outputs["metals"]);
        At(agency, 48.5);
        Assert.Equal(500, depot.Available("metals"));
        At(agency, 56.75);
        Assert.Equal(8750, depot.Available("metals"));
        Assert.Equal(1250, second.Handling.Buffer!.Stock["metals"]);
        At(agency, 58);
        Assert.Equal(10000, depot.Available("metals"));
        Assert.Empty(depot.Holds);
        Assert.Empty(agency.Shipments);
        Assert.Equal(new[] { first.Id, second.Id }, agency.Delivered.Select(s => s.Id));
        Assert.All(agency.Delivered, s => Assert.Null(s.Handling));
        Assert.Equal(paid, agency.Credits);
    }

    [Fact]
    public void PartialUnloadingSurvivesCapacityLossAndFreeingSpaceUnblocksTheQueue()
    {
        var agency = Create();
        var depot = agency.Body("earth").Depot;
        depot.Stock["water"] = 200;
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "water", 600));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "water", 200));
        depot.CapacityFraction = .05; // 500 L usable. Holds for 800 L survive.
        At(agency, 48);
        Assert.Equal(500, depot.Occupied);
        Assert.Equal(500, depot.Reserved);
        Assert.Equal(300, agency.Shipments[0].Handling!.Buffer!.Occupied);
        Assert.Equal(ShipmentStage.WaitingForBuffer, agency.Shipments[1].Stage);
        var store = new AgencyCampaignStore(_slot.FullName);
        store.Save(agency);
        var loaded = store.Load(agency.Fingerprints);
        var restored = loaded.Body("earth").Depot;
        Assert.True(restored.TryChange([new("water", -200)]));
        At(loaded, 49);
        Assert.Equal(500, restored.Occupied);
        Assert.Equal(300, restored.Reserved);
        Assert.True(restored.TryChange([new("water", -300)]));
        At(loaded, 50);
        Assert.Equal(500, restored.Occupied);
        Assert.Empty(restored.Holds);
        Assert.Equal(2, loaded.Delivered.Count);
        Assert.Equal(agency.Credits, loaded.Credits);
    }

    [Fact]
    public void ResumeRestoresPartialUnitWorkPauseQueueOrderAndRemainingHold()
    {
        var agency = Create();
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "module", 3));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "food", 300));
        var orders = agency.Shipments.Select(s => s.Id).ToArray();
        At(agency, 24.75); // 1,125 L of work at 1,500 L/h, one complete 800 L module.
        var first = agency.Shipments[0];
        Assert.Equal(1, agency.Body("earth").Depot.Available("module"));
        Assert.Equal(2, first.Handling!.Buffer!.Stock["module"]);
        Assert.Equal(.40625, first.Handling.Fraction);
        Assert.True(agency.SetShipmentPaused(first.Id, true));
        At(agency, 49);
        var store = new AgencyCampaignStore(_slot.FullName);
        store.Save(agency);
        var loaded = store.Load(agency.Fingerprints);
        Assert.Equal(orders, loaded.Shipments.Select(s => s.Id));
        Assert.Equal(3, loaded.Shipments[0].Manifest["module"]);
        Assert.True(loaded.Shipments[0].Handling!.Paused);
        Assert.Equal(2, loaded.Body("earth").Depot.Holds[first.Id].Outputs["module"]);
        foreach (var run in new[] { agency, loaded })
        {
            At(run, 72);
            Assert.Equal(1, run.Body("earth").Depot.Available("module"));
            Assert.True(run.SetShipmentPaused(first.Id, false));
            At(run, 72.375);
            Assert.Equal(2, run.Body("earth").Depot.Available("module"));
            Assert.Equal(1, run.Shipments[0].Handling!.Buffer!.Stock["module"]);
            At(run, 74);
            Assert.Equal(3, run.Body("earth").Depot.Available("module"));
            Assert.Equal(300, run.Body("earth").Depot.Available("food"));
            Assert.Empty(run.Body("earth").Depot.Holds);
            Assert.Equal(orders, run.Delivered.Select(s => s.Id));
        }
        Assert.Equal(agency.Credits, loaded.Credits);
    }

    [Fact]
    public void CancelWaitingBatchRefundsOnlyThatOrderAndReleasesOnlyItsReservation()
    {
        var agency = Create();
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "ore", 100));
        var paid = agency.Credits;
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "ice", 100));
        var first = agency.Shipments[0];
        var last = agency.Shipments[1];
        Assert.True(agency.SetShipmentPaused(first.Id, true));
        At(agency, 48);
        Assert.False(agency.CancelShipment(first.Id));
        Assert.True(agency.CancelShipment(last.Id));
        Assert.False(agency.CancelShipment(last.Id));
        Assert.Equal(paid, agency.Credits);
        Assert.Equal(first.Id, Assert.Single(agency.Body("earth").Depot.Holds).Key);
    }

    [Fact]
    public void ServiceExpiryStopsOwnedHandlingUntilRenewalWhileCivilianAirContinues()
    {
        var agency = Create();
        var depot = agency.Body("earth").Depot;
        depot.Stock["metals"] = 20;
        Assert.True(agency.UpgradeTerminal(Warsaw, Terminal.Rail));
        At(agency, 719);
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "ore", 1000));
        Assert.True(agency.Purchase(Warsaw, Terminal.Air, "water", 500));
        var paid = agency.Credits;
        At(agency, 735);
        var waiting = Assert.Single(agency.Shipments);
        Assert.Equal(ShipmentStage.AwaitingService, waiting.Stage);
        Assert.Equal(1000, waiting.Handling!.Buffer!.Stock["ore"]);
        Assert.Equal(500, depot.Available("water"));
        Assert.True(agency.ServiceTerminal(Warsaw, Terminal.Rail));
        At(agency, 735.125);
        Assert.Equal(500, depot.Available("ore"));
        At(agency, 735.25);
        Assert.Equal(1000, depot.Available("ore"));
        Assert.Empty(agency.Shipments);
        Assert.Equal(paid - 5000, agency.Credits);
    }

    [Fact]
    public void BatchLimitsAndUnloadingRespectMassVolumeAndCompatibility()
    {
        var agency = Create();
        Assert.False(agency.Purchase(Warsaw, Terminal.Air, "oxygen", 10));
        Assert.False(agency.Purchase(Warsaw, Terminal.Air, "ore", 501));
        Assert.False(agency.Purchase(Warsaw, Terminal.Air, "module", 2)); // 500 kg, 1,600 L
        Assert.False(agency.Purchase(Warsaw, Terminal.Rail, "food", 6001));
        Assert.Empty(agency.Shipments);
        Assert.True(agency.Purchase(Warsaw, Terminal.Air, "ore", 500));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "food", 4000));
        At(agency, 7);
        Assert.Equal(250, agency.Body("earth").Depot.Available("ore"));
        At(agency, 25);
        Assert.Equal(750, agency.Body("earth").Depot.Available("food"));
        Assert.Equal(3250, agency.Shipments[0].Handling!.Buffer!.Stock["food"]);
    }

    [Fact]
    public void UpgradesPreserveEarlierQuotesAndEachOrderUsesItsOwnSchedule()
    {
        var agency = Create();
        var depot = agency.Body("earth").Depot;
        depot.Stock["metals"] = 20;
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "ore", 2000));
        Assert.True(agency.UpgradeTerminal(Warsaw, Terminal.Rail));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "ore", 2000));
        Assert.Equal(new double[] { 24, 36 }, agency.Shipments.Select(s => s.Arrival));
        At(agency, 25);
        Assert.Equal(1000, depot.Available("ore"));
        At(agency, 36.25);
        Assert.Equal(3000, depot.Available("ore"));
        At(agency, 36.5);
        Assert.Equal(4000, depot.Available("ore"));
    }

    [Fact]
    public void LegacyPaidOrderIsUpgradedOnLoadWithoutOverwritingOrCharging()
    {
        var agency = Create();
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "metals", 1000));
        var store = new AgencyCampaignStore(_slot.FullName);
        store.Save(agency);
        var root = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        var state = root["state"]!.AsObject();
        state.Remove("terminalQueueVersion");
        state.Remove("foundingDeliveryUsed");
        state["gameTimeHours"] = 30;
        var old = state["shipments"]![0]!.AsObject();
        old.Remove("handling");
        old["stage"] = (int)ShipmentStage.AwaitingStorage;
        var legacy = root.ToJsonString();
        File.WriteAllText(store.MetaPath, legacy);
        var loaded = store.Load(agency.Fingerprints);
        Assert.Equal(legacy, File.ReadAllText(store.MetaPath));
        Assert.Equal(1, loaded.TerminalQueueVersion);
        var shipment = Assert.Single(loaded.Shipments);
        Assert.Equal(TerminalAccess.Legacy, shipment.Handling!.Access);
        Assert.Equal(agency.Shipments[0].Id, shipment.Id);
        At(loaded, 30);
        Assert.Equal(0, loaded.Body("earth").Depot.Available("metals"));
        At(loaded, 30.5);
        Assert.Equal(500, loaded.Body("earth").Depot.Available("metals"));
        store.Save(loaded);
        loaded = store.Load(agency.Fingerprints);
        At(loaded, 31);
        Assert.Equal(1000, loaded.Body("earth").Depot.Available("metals"));
        Assert.Equal(agency.Credits, loaded.Credits);
    }

    [Fact]
    public void InvalidBufferOrOrderCannotReplaceTheLastValidSave()
    {
        var agency = Create();
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "metals", 2000));
        Assert.True(agency.Purchase(Warsaw, Terminal.Rail, "metals", 1000));
        At(agency, 25);
        var store = new AgencyCampaignStore(_slot.FullName);
        store.Save(agency);
        var committed = File.ReadAllText(store.MetaPath);
        var first = agency.Shipments[0].Handling!;
        first.Buffer!.Stock["metals"]++;
        Assert.Throws<InvalidDataException>(() => store.Save(agency));
        first.Buffer.Stock["metals"]--;
        agency.Shipments.Reverse();
        Assert.Throws<InvalidDataException>(() => store.Save(agency));
        agency.Shipments.Reverse();
        first.Fraction = double.NaN;
        Assert.Throws<InvalidDataException>(() => store.Save(agency));
        Assert.Equal(committed, File.ReadAllText(store.MetaPath));
        var root = JsonNode.Parse(committed)!;
        root["state"]!["terminalQueueVersion"] = 99;
        File.WriteAllText(store.MetaPath, root.ToJsonString());
        first.Fraction = 0;
        Assert.Throws<InvalidDataException>(() => store.Save(agency));
        Assert.Equal(root.ToJsonString(), File.ReadAllText(store.MetaPath));
    }
}
