using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenDBDiff.Abstractions.Schema;
using OpenDBDiff.SqlServer.Schema.Options;
using System.Linq;

namespace OpenDBDiff.Tests.Model.Tests
{
    [TestClass]
    public class SqlOptionSerializationTests
    {
        [TestMethod]
        public void Serialize_EverySectionChanged_RoundTrips()
        {
            var original = new SqlOption();
            original.Defaults.DefaultIntegerValue = "42";
            original.Defaults.DefaultTextValue = "'n/a'";
            original.Defaults.DefaultXml = "<root a=\"1\" />";
            original.Defaults.UseDefaultValueIfExists = false;
            original.Ignore.FilterIndexFillFactor = false;
            original.Ignore.FilterIndexRowLock = false;
            original.Ignore.FilterFullTextPath = true;
            original.Script.AlterObjectOnSchemaBinding = false;
            original.Comparison.IgnoreCommentsInCode = true;
            original.Comparison.IgnoreWhiteSpacesInCode = true;
            original.Comparison.ReloadComparisonOnUpdate = true;
            original.Comparison.CaseSensityInCode = SqlOptionComparison.CaseSensityOptions.CaseSensity;
            original.Comparison.CaseSensityType = SqlOptionComparison.CaseSensityOptions.CaseInsensity;
            original.Filters.Items.RemoveAt(0);
            original.Filters.Items.Add(new SqlOptionFilterItem(ObjectType.StoredProcedure, "tmp_*"));

            var restored = SqlOption.Deserialize(original.Serialize());

            CollectionAssert.AreEquivalent(original.Defaults.GetOptions().ToList(), restored.Defaults.GetOptions().ToList());
            CollectionAssert.AreEquivalent(original.Ignore.GetOptions().ToList(), restored.Ignore.GetOptions().ToList());
            CollectionAssert.AreEquivalent(original.Script.GetOptions().ToList(), restored.Script.GetOptions().ToList());
            CollectionAssert.AreEquivalent(original.Comparison.GetOptions().ToList(), restored.Comparison.GetOptions().ToList());
            CollectionAssert.AreEqual(original.Filters.Items.ToList(), restored.Filters.Items.ToList());

            Assert.IsTrue(restored.Comparison.IgnoreCommentsInCode);
            Assert.IsTrue(restored.Comparison.ReloadComparisonOnUpdate);
            Assert.IsFalse(restored.Ignore.FilterIndexFillFactor);
            Assert.IsFalse(restored.Defaults.UseDefaultValueIfExists);
            Assert.AreEqual("<root a=\"1\" />", restored.Defaults.DefaultXml);
            Assert.IsTrue(restored.Filters.Items.Contains(new SqlOptionFilterItem(ObjectType.StoredProcedure, "tmp_*")));
            Assert.IsFalse(restored.Filters.Items.Contains(new SqlOptionFilterItem(ObjectType.Table, "dbo.dtproperties")));
        }

        [TestMethod]
        public void Deserialize_RestoredOptions_CanBeCopiedByTheOptionsDialog()
        {
            // The Options dialog copies its input through the SqlOption(IOption) constructor, which indexes keys directly.
            var restored = SqlOption.Deserialize("<SqlOption version=\"1\"><Ignore><Option name=\"FilterIndex\" value=\"False\" /></Ignore></SqlOption>");

            var copy = new SqlOption(restored);

            Assert.IsFalse(copy.Ignore.FilterIndex);
        }

        [TestMethod]
        public void Deserialize_EmptyFilterList_RestoresNoFilters()
        {
            var original = new SqlOption();
            original.Filters.Items.Clear();

            Assert.AreEqual(0, SqlOption.Deserialize(original.Serialize()).Filters.Items.Count);
        }

        [TestMethod]
        [DataRow((string)null)]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("not xml at all")]
        [DataRow("<SqlOption><Ignore>")]
        [DataRow("<SomethingElse><Ignore><Option name=\"FilterIndex\" value=\"False\" /></Ignore></SomethingElse>")]
        [DataRow("SqlOption: OpenDBDiff.SqlServer.Schema.Options.SqlOption")]
        public void Deserialize_NullEmptyOrGarbage_ReturnsDefaults(string serialized)
        {
            AssertDefaults(SqlOption.Deserialize(serialized));
        }

        [TestMethod]
        public void Deserialize_MissingKeysAndSections_UseDefaults()
        {
            // Written by an older version: only a couple of keys, no Script/Comparison/Filters sections.
            var restored = SqlOption.Deserialize(
                "<SqlOption version=\"1\">" +
                "<Ignore><Option name=\"FilterIndexFillFactor\" value=\"False\" /></Ignore>" +
                "<Defaults><Option name=\"defaultIntegerValue\" value=\"7\" /></Defaults>" +
                "</SqlOption>");

            var defaults = new SqlOption();
            Assert.IsFalse(restored.Ignore.FilterIndexFillFactor);
            Assert.AreEqual("7", restored.Defaults.DefaultIntegerValue);
            Assert.AreEqual(defaults.Ignore.FilterIndexRowLock, restored.Ignore.FilterIndexRowLock);
            Assert.AreEqual(defaults.Defaults.DefaultTextValue, restored.Defaults.DefaultTextValue);
            CollectionAssert.AreEquivalent(defaults.Script.GetOptions().ToList(), restored.Script.GetOptions().ToList());
            CollectionAssert.AreEquivalent(defaults.Comparison.GetOptions().ToList(), restored.Comparison.GetOptions().ToList());
            CollectionAssert.AreEqual(defaults.Filters.Items.ToList(), restored.Filters.Items.ToList());
        }

        [TestMethod]
        public void Deserialize_UnknownKeysSectionsAndFilterTypes_AreIgnored()
        {
            // Written by a newer version.
            var restored = SqlOption.Deserialize(
                "<SqlOption version=\"99\">" +
                "<Ignore><Option name=\"FilterSomethingNew\" value=\"False\" /><Option name=\"FilterView\" value=\"False\" /></Ignore>" +
                "<Comparison><Option name=\"IgnoreCommentsInCode\" value=\"True\" /><Option name=\"BrandNewSetting\" value=\"x\" /></Comparison>" +
                "<FutureSection><Option name=\"A\" value=\"B\" /></FutureSection>" +
                "<Filters><Item type=\"Table\" pattern=\"audit_*\" /><Item type=\"NotAnObjectType\" pattern=\"x\" /></Filters>" +
                "</SqlOption>");

            Assert.IsFalse(restored.Ignore.FilterView);
            Assert.IsTrue(restored.Comparison.IgnoreCommentsInCode);
            Assert.AreEqual(1, restored.Filters.Items.Count);
            Assert.AreEqual(new SqlOptionFilterItem(ObjectType.Table, "audit_*"), restored.Filters.Items[0]);
        }

        [TestMethod]
        public void Deserialize_UnparsableValues_FallBackToDefaults()
        {
            var restored = SqlOption.Deserialize(
                "<SqlOption version=\"1\">" +
                "<Ignore><Option name=\"FilterIndexFillFactor\" value=\"maybe\" /><Option name=\"FilterIndex\" /></Ignore>" +
                "<Comparison><Option name=\"CaseSensityInCode\" value=\"Sometimes\" /><Option name=\"CaseSensityType\" value=\"42\" /></Comparison>" +
                "<Filters><Item type=\"Table\" pattern=\"\" /><Item pattern=\"x\" /><Item type=\"View\" pattern=\"v1\" /><Item type=\"Table\" pattern=\"v1\" /></Filters>" +
                "</SqlOption>");

            var defaults = new SqlOption();
            Assert.AreEqual(defaults.Ignore.FilterIndexFillFactor, restored.Ignore.FilterIndexFillFactor);
            Assert.AreEqual(defaults.Ignore.FilterIndex, restored.Ignore.FilterIndex);
            Assert.AreEqual(defaults.Comparison.CaseSensityInCode, restored.Comparison.CaseSensityInCode);
            Assert.AreEqual(defaults.Comparison.CaseSensityType, restored.Comparison.CaseSensityType);
            // Blank/typeless entries are skipped and a repeated pattern is kept once.
            Assert.AreEqual(1, restored.Filters.Items.Count);
            Assert.AreEqual(new SqlOptionFilterItem(ObjectType.View, "v1"), restored.Filters.Items[0]);
        }

        private static void AssertDefaults(SqlOption option)
        {
            var defaults = new SqlOption();
            Assert.IsNotNull(option);
            CollectionAssert.AreEquivalent(defaults.Defaults.GetOptions().ToList(), option.Defaults.GetOptions().ToList());
            CollectionAssert.AreEquivalent(defaults.Ignore.GetOptions().ToList(), option.Ignore.GetOptions().ToList());
            CollectionAssert.AreEquivalent(defaults.Script.GetOptions().ToList(), option.Script.GetOptions().ToList());
            CollectionAssert.AreEquivalent(defaults.Comparison.GetOptions().ToList(), option.Comparison.GetOptions().ToList());
            CollectionAssert.AreEqual(defaults.Filters.Items.ToList(), option.Filters.Items.ToList());
        }
    }
}
