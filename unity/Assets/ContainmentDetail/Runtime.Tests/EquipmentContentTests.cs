using System;
using System.IO;
using System.Linq;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Runtime.Content;
using NUnit.Framework;
using UnityEngine;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The equipment content pipeline: the repo JSON is the authored source,
    /// the compiled-in catalog is the runtime fallback, and this fixture is the
    /// gate that stops them drifting apart — the failure mode hard-coded
    /// content invites.
    /// </summary>
    [TestFixture]
    public class EquipmentContentTests
    {
        static string RepoContentPath =>
            Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "content", "equipment", "items.json"));

        [TearDown]
        public void RestoreCatalog() => ItemCatalog.ResetToBuiltIns();

        [Test]
        public void TheRepoContentFileParses()
        {
            Assert.That(File.Exists(RepoContentPath), Is.True,
                $"content file missing at {RepoContentPath}");

            var definitions = EquipmentContent.Parse(File.ReadAllText(RepoContentPath));
            Assert.That(definitions, Is.Not.Empty);
        }

        [Test]
        public void TheRepoContentMatchesTheBuiltInsExactly()
        {
            // Until the JSON is what ships, the built-ins are what runs. This
            // is the parity gate: edit one without the other and it goes red.
            var authored = EquipmentContent.Parse(File.ReadAllText(RepoContentPath))
                .OrderBy(d => d.Id).ToList();
            var builtIn = ItemCatalog.All.OrderBy(d => d.Id).ToList();

            Assert.That(authored.Select(d => d.Id), Is.EqualTo(builtIn.Select(d => d.Id)),
                "roster ids differ between items.json and the compiled catalog");

            for (int i = 0; i < authored.Count; i++)
            {
                Assert.That(authored[i].DisplayName, Is.EqualTo(builtIn[i].DisplayName), authored[i].Id);
                Assert.That(authored[i].Bulk, Is.EqualTo(builtIn[i].Bulk), authored[i].Id);
                Assert.That(authored[i].Role, Is.EqualTo(builtIn[i].Role), authored[i].Id);
                Assert.That(authored[i].Deployable, Is.EqualTo(builtIn[i].Deployable), authored[i].Id);
                Assert.That(authored[i].HeatOutputCelsius, Is.EqualTo(builtIn[i].HeatOutputCelsius),
                    $"{authored[i].Id}: heat output diverged — the fence threshold cares about this number");
            }
        }

        [Test]
        public void TheFloodlightIsHotEnoughToFence()
        {
            // 40C is the graybox gradient threshold and 37C is body heat. The
            // floodlight must clear the bar or the entire containment
            // procedure silently stops existing.
            var authored = EquipmentContent.Parse(File.ReadAllText(RepoContentPath));
            var floodlight = authored.Single(d => d.Id == "floodlight-tripod");
            Assert.That(floodlight.HeatOutputCelsius, Is.GreaterThan(40f));
        }

        [Test]
        public void NegativeHeatOutputIsRefused()
        {
            var ex = Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""cold-lamp"", ""displayName"": ""Cold lamp"",
                               ""bulk"": ""compact"", ""role"": ""support"",
                               ""heatOutputCelsius"": -5 } ] }"));
            Assert.That(ex.Message, Does.Contain("heatOutputCelsius"));
        }

        [Test]
        public void ApplyInstallsTheRosterAndResetRestoresIt()
        {
            EquipmentContent.Apply(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""test-probe"", ""displayName"": ""Test probe"",
                               ""bulk"": ""compact"", ""role"": ""detection"" } ] }");

            Assert.That(ItemCatalog.Get("test-probe"), Is.Not.Null);
            Assert.That(ItemCatalog.Get(ItemCatalog.MotionSensor), Is.Null,
                "ReplaceAll merged instead of replacing");

            ItemCatalog.ResetToBuiltIns();
            Assert.That(ItemCatalog.Get(ItemCatalog.MotionSensor), Is.Not.Null);
        }

        [Test]
        public void UnknownBulkIsRefusedLoudly()
        {
            var ex = Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""bad"", ""displayName"": ""Bad"",
                               ""bulk"": ""enormous"", ""role"": ""detection"" } ] }"));
            Assert.That(ex.Message, Does.Contain("enormous"));
        }

        [Test]
        public void UppercaseEnumSpellingsAreNotQuietlyBlessed()
        {
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""bad"", ""displayName"": ""Bad"",
                               ""bulk"": ""Compact"", ""role"": ""detection"" } ] }"),
                "the schema says lowercase; a second blessed spelling is drift waiting to happen");
        }

        [Test]
        public void NumericEnumSpellingsAreRefused()
        {
            // Enum.TryParse accepts numeric strings — "2" would parse as the
            // third member and "99" as an undefined value, and JSON numbers
            // stringify into exactly these. The load gate's whole contract is
            // refusing content that is not what the schema says.
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""bad"", ""displayName"": ""Bad"",
                               ""bulk"": ""2"", ""role"": ""detection"" } ] }"),
                "a numeric string parsed as an enum member");

            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""bad"", ""displayName"": ""Bad"",
                               ""bulk"": 99, ""role"": ""detection"" } ] }"),
                "a JSON number parsed as an undefined enum value");
        }

        [Test]
        public void DuplicateIdsAreRefused()
        {
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [
                    { ""id"": ""twin"", ""displayName"": ""One"", ""bulk"": ""compact"", ""role"": ""support"" },
                    { ""id"": ""twin"", ""displayName"": ""Two"", ""bulk"": ""compact"", ""role"": ""support"" } ] }"));
        }

        [Test]
        public void AnIdTooLongForTheWireIsRefused()
        {
            // 32+ bytes would truncate inside FixedString32Bytes and two
            // distinct ids could collide after the cut.
            string longId = new string('a', 40);
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse($@"{{
                ""contentRevision"": ""test"",
                ""items"": [ {{ ""id"": ""{longId}"", ""displayName"": ""Long"",
                               ""bulk"": ""compact"", ""role"": ""support"" }} ] }}"));
        }

        [Test]
        public void NonKebabIdsAreRefused()
        {
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""contentRevision"": ""test"",
                ""items"": [ { ""id"": ""Motion_Sensor"", ""displayName"": ""Bad"",
                               ""bulk"": ""compact"", ""role"": ""detection"" } ] }"));
        }

        [Test]
        public void AnEmptyRosterIsRefusedBeforeItBricksInventories()
        {
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(
                @"{ ""contentRevision"": ""test"", ""items"": [] }"));
        }

        [Test]
        public void MissingRevisionIsRefused()
        {
            Assert.Throws<ArgumentException>(() => EquipmentContent.Parse(@"{
                ""items"": [ { ""id"": ""x"", ""displayName"": ""X"",
                               ""bulk"": ""compact"", ""role"": ""support"" } ] }"));
        }
    }
}
