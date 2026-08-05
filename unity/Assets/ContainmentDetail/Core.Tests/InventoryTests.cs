using ContainmentDetail.Core.Items;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Slot rules from GDD 9.2. The point of the layout is pressure — a squad
    /// that cannot carry every answer has to decide together what to bring —
    /// so the capacity limits are the behaviour under test, not an
    /// implementation detail.
    /// </summary>
    [TestFixture]
    public class InventoryTests
    {
        [Test]
        public void StartsEmpty()
        {
            var inventory = new Inventory();
            Assert.That(inventory.Count, Is.Zero);
            Assert.That(inventory.Contains(ItemCatalog.MotionSensor), Is.False);
        }

        [Test]
        public void RejectsAnItemThatDoesNotExist()
        {
            var inventory = new Inventory();
            Assert.That(inventory.TryAdd("not-a-real-item"), Is.False);
            Assert.That(inventory.CanAdd("not-a-real-item"), Is.False);
            Assert.That(inventory.Count, Is.Zero);
        }

        [Test]
        public void CompactItemsFillTheBeltFirst()
        {
            // Belt before general, so the scarcer general slots stay free for
            // things that can only go there.
            var inventory = new Inventory();
            Assert.That(inventory.TryAdd(ItemCatalog.MotionSensor), Is.True);

            Assert.That(inventory.Belt, Has.Count.EqualTo(1));
            Assert.That(inventory.General, Is.Empty);
        }

        [Test]
        public void CompactItemsSpillIntoGeneralWhenTheBeltIsFull()
        {
            var inventory = new Inventory();
            for (int i = 0; i < Inventory.BeltSlots; i++)
                Assert.That(inventory.TryAdd(ItemCatalog.MotionSensor), Is.True);

            Assert.That(inventory.TryAdd(ItemCatalog.RemoteCamera), Is.True);

            Assert.That(inventory.Belt, Has.Count.EqualTo(Inventory.BeltSlots));
            Assert.That(inventory.General, Has.Count.EqualTo(1));
        }

        [Test]
        public void CompactItemsRunOutWhenBeltAndGeneralAreBothFull()
        {
            var inventory = new Inventory();
            for (int i = 0; i < Inventory.BeltSlots + Inventory.GeneralSlots; i++)
                Assert.That(inventory.TryAdd(ItemCatalog.MotionSensor), Is.True);

            Assert.That(inventory.CanAdd(ItemCatalog.MotionSensor), Is.False);
            Assert.That(inventory.TryAdd(ItemCatalog.MotionSensor), Is.False);
            Assert.That(inventory.Count, Is.EqualTo(Inventory.BeltSlots + Inventory.GeneralSlots));
        }

        [Test]
        public void GeneralItemsNeverGoOnTheBelt()
        {
            var inventory = new Inventory();
            Assert.That(inventory.TryAdd(ItemCatalog.ThermalImager), Is.True);

            Assert.That(inventory.Belt, Is.Empty, "a general item took a belt slot");
            Assert.That(inventory.General, Has.Count.EqualTo(1));
        }

        [Test]
        public void GeneralSlotsAreExhaustedByGeneralItems()
        {
            var inventory = new Inventory();
            for (int i = 0; i < Inventory.GeneralSlots; i++)
                Assert.That(inventory.TryAdd(ItemCatalog.ThermalImager), Is.True);

            Assert.That(inventory.TryAdd(ItemCatalog.PortableBarrier), Is.False);

            // But a compact item still fits, because the belt is untouched.
            Assert.That(inventory.TryAdd(ItemCatalog.MotionSensor), Is.True);
        }

        [Test]
        public void OnlyOneLongToolFits()
        {
            var inventory = new Inventory();
            Assert.That(inventory.TryAdd(ItemCatalog.FloodlightTripod), Is.True);
            Assert.That(inventory.TryAdd(ItemCatalog.FloodlightTripod), Is.False);
            Assert.That(inventory.LongTool, Is.EqualTo(ItemCatalog.FloodlightTripod));
        }

        [Test]
        public void ALongToolDoesNotConsumeGeneralCapacity()
        {
            var inventory = new Inventory();
            inventory.TryAdd(ItemCatalog.FloodlightTripod);

            for (int i = 0; i < Inventory.GeneralSlots; i++)
                Assert.That(inventory.TryAdd(ItemCatalog.ThermalImager), Is.True,
                    "the long tool ate a general slot");
        }

        [Test]
        public void RemovingFreesTheSlot()
        {
            var inventory = new Inventory();
            for (int i = 0; i < Inventory.BeltSlots + Inventory.GeneralSlots; i++)
                inventory.TryAdd(ItemCatalog.MotionSensor);

            Assert.That(inventory.CanAdd(ItemCatalog.MotionSensor), Is.False);
            Assert.That(inventory.Remove(ItemCatalog.MotionSensor), Is.True);
            Assert.That(inventory.CanAdd(ItemCatalog.MotionSensor), Is.True);
        }

        [Test]
        public void RemovingSomethingNotCarriedChangesNothing()
        {
            var inventory = new Inventory();
            inventory.TryAdd(ItemCatalog.MotionSensor);

            Assert.That(inventory.Remove(ItemCatalog.TraumaKit), Is.False);
            Assert.That(inventory.Count, Is.EqualTo(1));
        }

        [Test]
        public void SnapshotListsEverythingCarried()
        {
            var inventory = new Inventory();
            inventory.TryAdd(ItemCatalog.MotionSensor);
            inventory.TryAdd(ItemCatalog.ThermalImager);
            inventory.TryAdd(ItemCatalog.FloodlightTripod);

            var carried = inventory.Snapshot();

            Assert.That(carried, Has.Count.EqualTo(3));
            Assert.That(carried, Contains.Item(ItemCatalog.MotionSensor));
            Assert.That(carried, Contains.Item(ItemCatalog.ThermalImager));
            Assert.That(carried, Contains.Item(ItemCatalog.FloodlightTripod));
        }

        [Test]
        public void EveryCatalogItemCanActuallyBeCarried()
        {
            // Guards against adding an item with a bulk the slot rules cannot
            // place — it would be silently unusable rather than obviously wrong.
            foreach (var definition in ItemCatalog.All)
            {
                var inventory = new Inventory();
                Assert.That(inventory.TryAdd(definition.Id), Is.True,
                    $"{definition.Id} ({definition.Bulk}) does not fit an empty inventory");
            }
        }
    }
}
