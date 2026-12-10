using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenDBDiff.SqlServer.Schema.Model.Util;
using System.Linq;

namespace OpenDBDiff.Tests.Model
{
    [TestClass]
    public class SqlDiffLinesTests
    {
        private static string[] Keys(string sql, bool comments, bool whitespace, bool ignoreCase = false)
        {
            return SqlDiffLines.Split(sql, comments, whitespace, ignoreCase).Where(l => l.IsSignificant).Select(l => l.Key).ToArray();
        }

        [TestMethod]
        public void Split_NoOptions_KeepsEveryLineAsWritten()
        {
            var lines = SqlDiffLines.Split("a\r\n\r\n  -- c\r\nb\r\n", false, false, false);

            CollectionAssert.AreEqual(new[] { "a", "", "  -- c", "b" }, lines.Select(l => l.Text).ToArray());
            CollectionAssert.AreEqual(new[] { "a", "", "  -- c", "b" }, lines.Select(l => l.Key).ToArray());
            Assert.IsTrue(lines.All(l => l.IsSignificant));
        }

        [TestMethod]
        public void Split_IgnoreComments_CommentOnlyAndBlankLinesAreNotSignificant()
        {
            var lines = SqlDiffLines.Split("SELECT a,\n    --t.x + 1 AS y,\n\n    b\n", true, false, false);

            CollectionAssert.AreEqual(new[] { true, false, false, true }, lines.Select(l => l.IsSignificant).ToArray());
            Assert.AreEqual("    --t.x + 1 AS y,", lines[1].Text);
        }

        [TestMethod]
        public void Split_IgnoreComments_TrailingCommentDoesNotChangeTheKey()
        {
            CollectionAssert.AreEqual(Keys("SELECT a", true, false), Keys("SELECT a   -- note", true, false));
            CollectionAssert.AreEqual(Keys("SELECT a b", true, false), Keys("SELECT a/* x */b", true, false));
            CollectionAssert.AreEqual(Keys("SELECT a b", true, false), Keys("SELECT a /* x */b", true, false));
        }

        [TestMethod]
        public void Split_IgnoreComments_BlockCommentSpanningLinesHidesEveryLineOfIt()
        {
            var lines = SqlDiffLines.Split("a\n/* one\n   /* nested */\n two */\nb", true, false, false);

            CollectionAssert.AreEqual(new[] { true, false, false, false, true }, lines.Select(l => l.IsSignificant).ToArray());
        }

        [TestMethod]
        public void Split_IgnoreComments_MarkersInsideLiteralsAndIdentifiersAreKept()
        {
            CollectionAssert.AreEqual(new[] { "SELECT '--x', [a--b], \"c/*d*/\", 'it''s --'" },
                Keys("SELECT '--x', [a--b], \"c/*d*/\", 'it''s --' -- real", true, false));
        }

        [TestMethod]
        public void Split_IgnoreComments_IndentationStillCounts()
        {
            CollectionAssert.AreNotEqual(Keys("  a", true, false), Keys("    a", true, false));
        }

        [TestMethod]
        public void Split_IgnoreWhitespace_SpacingAndBlankLinesDoNotCount()
        {
            CollectionAssert.AreEqual(Keys("SELECT a,b\nFROM t", false, true), Keys("  SELECT  a , b\n\n\tFROM   t  \n", false, true));
        }

        [TestMethod]
        public void Split_IgnoreWhitespace_CommentsStillCount()
        {
            CollectionAssert.AreNotEqual(Keys("a", false, true), Keys("a -- x", false, true));
        }

        [TestMethod]
        public void Split_IgnoreCase_FoldsLetterCase()
        {
            CollectionAssert.AreEqual(Keys("select A", true, false, true), Keys("SELECT a", true, false, true));
            CollectionAssert.AreNotEqual(Keys("select A", true, false, false), Keys("SELECT a", true, false, false));
        }

        [TestMethod]
        public void Split_EmptyOrUnterminated_DoesNotThrow()
        {
            Assert.AreEqual(0, SqlDiffLines.Split(null, true, true, true).Count);
            Assert.AreEqual(0, SqlDiffLines.Split("", true, true, true).Count);
            Assert.AreEqual(2, SqlDiffLines.Split("a /* open\nb", true, false, false).Count);
            Assert.AreEqual(2, SqlDiffLines.Split("a 'open\nb", true, false, false).Count);
        }
    }
}
