using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OpenDBDiff.Abstractions.Schema.Model;
using OpenDBDiff.SqlServer.Schema.Options;
using System.Collections.Generic;

namespace OpenDBDiff.Tests.Model.Tests
{
    [TestClass]
    public class SqlOptionComparisonTests
    {
        [TestMethod]
        public void IgnoreCommentsInCode_DefaultsToFalse()
        {
            Assert.IsFalse(new SqlOptionComparison().IgnoreCommentsInCode);
        }

        [TestMethod]
        public void IgnoreCommentsInCode_RoundTripsThroughOptions()
        {
            var original = new SqlOptionComparison { IgnoreCommentsInCode = true };

            Assert.AreEqual("True", original.GetOptions()["IgnoreCommentsInCode"]);
            Assert.IsTrue(new SqlOptionComparison(original).IgnoreCommentsInCode);
        }

        [TestMethod]
        public void IgnoreCommentsInCode_MissingKeyFromOlderSettings_TreatedAsFalse()
        {
            var options = new Dictionary<string, string>
            {
                { "IgnoreWhiteSpacesInCode", "True" },
                { "ReloadComparisonOnUpdate", "False" },
                { "CaseSensityInCode", "CaseInsensity" },
                { "CaseSensityType", "CaseInsensity" }
            };
            var oldSettings = new Mock<IOptionComparison>();
            oldSettings.Setup(x => x.GetOptions()).Returns(options);

            var comparison = new SqlOptionComparison(oldSettings.Object);

            Assert.IsFalse(comparison.IgnoreCommentsInCode);
            Assert.IsTrue(comparison.IgnoreWhiteSpacesInCode);
        }
    }
}
