using System;
using System.Linq;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Deploying and retrieving equipment.
    ///
    /// Milestone 1's exit criterion is that two players can deploy, place a
    /// sensor, observe synchronised data and extract. This is the first half of
    /// it, and it holds to the same rule as every other interaction: the server
    /// decides, and a client's claim about what it is carrying is a claim, not
    /// a fact.
    /// </summary>
    [TestFixture]
    public class DeploymentTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;

        static WorldState WorldWithPlayer()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            return world;
        }

        [Test]
        public void DeployingRemovesTheItemFromInventoryAndPutsItInTheWorld()
        {
            var world = WorldWithPlayer();
            Assert.That(world.GiveItem(Player, ItemCatalog.MotionSensor), Is.True);

            var result = world.Deploy(Player, ItemCatalog.MotionSensor);

            Assert.That(result.Ok, Is.True);
            Assert.That(world.Deployed, Has.Count.EqualTo(1));

            var carried = world.Snapshot().Inventories[Player];
            Assert.That(carried, Does.Not.Contain(ItemCatalog.MotionSensor),
                "the item was duplicated rather than moved");
        }

        [Test]
        public void CannotDeployWhatYouAreNotCarrying()
        {
            var world = WorldWithPlayer();

            var result = world.Deploy(Player, ItemCatalog.MotionSensor);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("not carrying that"));
            Assert.That(world.Deployed, Is.Empty);
        }

        [Test]
        public void CannotDeployAnItemThatIsNotDeployable()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.TraumaKit);

            var result = world.Deploy(Player, ItemCatalog.TraumaKit);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("item is not deployable"));
            Assert.That(world.Snapshot().Inventories[Player], Contains.Item(ItemCatalog.TraumaKit),
                "a refused deployment consumed the item anyway");
        }

        [Test]
        public void CannotDeployAnItemThatDoesNotExist()
        {
            var world = WorldWithPlayer();

            var result = world.Deploy(Player, "not-a-real-item");

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("unknown item"));
        }

        [Test]
        public void DeployedItemLandsInFrontOfTheOperative()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);

            // Face +X so the offset direction is unambiguous.
            world.SetInput(Player, new InputCommand(1, 0f, 0f, MathF.PI / 2f));
            world.Step(Dt);

            world.Deploy(Player, ItemCatalog.MotionSensor);

            var item = world.Deployed.Values.Single();
            Assert.That(item.Position.X, Is.GreaterThan(0.5f), "not placed ahead of the player");
            Assert.That(item.Position.Y, Is.EqualTo(0f), "placed off the floor");
        }

        [Test]
        public void RetrievingReturnsItToInventory()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);

            string id = world.Deploy(Player, ItemCatalog.MotionSensor).Reason;
            var result = world.Retrieve(Player, id);

            Assert.That(result.Ok, Is.True);
            Assert.That(world.Deployed, Is.Empty);
            Assert.That(world.Snapshot().Inventories[Player], Contains.Item(ItemCatalog.MotionSensor));
        }

        [Test]
        public void RetrievingIsRangeCheckedAgainstTheServersPosition()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            string id = world.Deploy(Player, ItemCatalog.MotionSensor).Reason;

            // Walk away. 30 ticks covers 4.2m, well past the 1.8m reach.
            for (int seq = 1; seq <= 30; seq++)
            {
                world.SetInput(Player, new InputCommand(seq, 0f, -1f, MathF.PI));
                world.Step(Dt);
            }

            var result = world.Retrieve(Player, id);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("out of range"));
            Assert.That(world.Deployed, Has.Count.EqualTo(1), "it was retrieved from across the room");
        }

        [Test]
        public void RetrievingFailsWhenThereIsNoRoom()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            string id = world.Deploy(Player, ItemCatalog.MotionSensor).Reason;

            // Fill every slot a compact item could use.
            for (int i = 0; i < Inventory.BeltSlots + Inventory.GeneralSlots; i++)
                world.GiveItem(Player, ItemCatalog.RemoteCamera);

            var result = world.Retrieve(Player, id);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("no room"));
            Assert.That(world.Deployed, Has.Count.EqualTo(1), "it vanished instead of staying put");
        }

        [Test]
        public void RetrievingSomethingThatIsNotThereIsRefused()
        {
            var world = WorldWithPlayer();

            var result = world.Retrieve(Player, "deployed-999");

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("no such deployment"));
        }

        [Test]
        public void AnyoneCanRetrieveAnyonesEquipment()
        {
            // GDD 11.7 wants mission-critical tools ownership-free, so a
            // disconnect or a griefer cannot strand them.
            var world = WorldWithPlayer();
            world.AddPlayer("player-2", "op2");
            world.GiveItem(Player, ItemCatalog.MotionSensor);

            string id = world.Deploy(Player, ItemCatalog.MotionSensor).Reason;
            var result = world.Retrieve("player-2", id);

            Assert.That(result.Ok, Is.True);
            Assert.That(world.Snapshot().Inventories["player-2"], Contains.Item(ItemCatalog.MotionSensor));
        }

        [Test]
        public void DeployedItemsSurviveTheOwnerDisconnecting()
        {
            // Equipment left in the field stays in the field. Deleting it with
            // its owner would make a disconnect destroy the squad's kit.
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            world.Deploy(Player, ItemCatalog.MotionSensor);

            world.RemovePlayer(Player);

            Assert.That(world.Deployed, Has.Count.EqualTo(1));
        }

        [Test]
        public void EachDeploymentGetsItsOwnIdentity()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            world.GiveItem(Player, ItemCatalog.RemoteCamera);

            string first = world.Deploy(Player, ItemCatalog.MotionSensor).Reason;
            string second = world.Deploy(Player, ItemCatalog.RemoteCamera).Reason;

            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(world.Deployed, Has.Count.EqualTo(2));
        }

        [Test]
        public void NearestDeployedRespectsReach()
        {
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            world.Deploy(Player, ItemCatalog.MotionSensor);

            Assert.That(world.NearestDeployed(Player), Is.Not.Null);

            for (int seq = 1; seq <= 30; seq++)
            {
                world.SetInput(Player, new InputCommand(seq, 0f, -1f, MathF.PI));
                world.Step(Dt);
            }

            Assert.That(world.NearestDeployed(Player), Is.Null, "reported something out of reach");
        }

        [Test]
        public void SnapshotInventoriesCannotMutateTheSimulation()
        {
            // PlayerState.Copy does not clone the Inventory, so the snapshot
            // copies contents out separately. If it ever handed over the live
            // list, a consumer could equip itself.
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);

            var carried = world.Snapshot().Inventories[Player];
            Assert.That(carried, Has.Count.EqualTo(1));

            ((System.Collections.Generic.List<string>)carried).Add(ItemCatalog.ThermalImager);

            Assert.That(world.Snapshot().Inventories[Player], Has.Count.EqualTo(1),
                "mutating a snapshot changed the world");
        }
    }
}
