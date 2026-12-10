using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenDBDiff.SqlServer.Schema.Model;
using OpenDBDiff.SqlServer.Schema.Model.Util;

namespace OpenDBDiff.Tests.Model.Tests
{
    [TestClass]
    public class SqlCommentStripperTests
    {
        [TestMethod]
        public void StripComments_NullOrEmpty_ReturnsInput()
        {
            Assert.IsNull(SqlCommentStripper.StripComments(null));
            Assert.AreEqual("", SqlCommentStripper.StripComments(""));
        }

        [TestMethod]
        public void StripComments_NoComments_Unchanged()
        {
            const string sql = "CREATE PROCEDURE [dbo].[p]\r\nAS\r\n    SELECT 1";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_LineComment_RemovedUpToNewline()
        {
            Assert.AreEqual("SELECT 1\r\nFROM t", SqlCommentStripper.StripComments("SELECT 1 -- one\r\nFROM t"));
        }

        [TestMethod]
        public void StripComments_LineCommentAtEndOfText_Removed()
        {
            Assert.AreEqual("SELECT 1", SqlCommentStripper.StripComments("SELECT 1 -- trailing"));
        }

        [TestMethod]
        public void StripComments_BlockComment_ReplacedBySpace()
        {
            Assert.AreEqual("a b", SqlCommentStripper.StripComments("a/**/b"));
            Assert.AreEqual("SELECT a FROM t", SqlCommentStripper.StripComments("SELECT/* x */a FROM t"));
        }

        [TestMethod]
        public void StripComments_BlockCommentSurroundedBySpaces_NoExtraSpace()
        {
            Assert.AreEqual("a  b", SqlCommentStripper.StripComments("a /* x */ b"));
        }

        [TestMethod]
        public void StripComments_MultilineBlockComment_Removed()
        {
            Assert.AreEqual("SELECT 1\r\nFROM t", SqlCommentStripper.StripComments("SELECT 1 /* line1\r\nline2 */\r\nFROM t"));
        }

        [TestMethod]
        public void StripComments_NestedBlockComment_RemovedEntirely()
        {
            Assert.AreEqual("a b", SqlCommentStripper.StripComments("a/* outer /* inner */ still comment */b"));
        }

        [TestMethod]
        public void StripComments_LineCommentMarkerInsideBlockComment_Ignored()
        {
            Assert.AreEqual("a\r\nb", SqlCommentStripper.StripComments("a /* -- */\r\nb"));
        }

        [TestMethod]
        public void StripComments_BlockMarkerInsideLineComment_Ignored()
        {
            Assert.AreEqual("a\r\nb */", SqlCommentStripper.StripComments("a -- /*\r\nb */"));
        }

        [TestMethod]
        public void StripComments_MarkersInsideStringLiteral_Preserved()
        {
            const string sql = "SELECT '-- not a comment /* nor this */' AS x";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_MarkersInsideUnicodeStringLiteral_Preserved()
        {
            const string sql = "SELECT N'/* keep */ -- keep' AS x";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_EscapedQuoteInStringLiteral_HandledAsLiteral()
        {
            Assert.AreEqual("SELECT 'it''s -- here'", SqlCommentStripper.StripComments("SELECT 'it''s -- here' -- real comment"));
        }

        [TestMethod]
        public void StripComments_MarkersInsideBracketIdentifier_Preserved()
        {
            Assert.AreEqual("SELECT [a--b], [c]]/*d]", SqlCommentStripper.StripComments("SELECT [a--b], [c]]/*d] -- x"));
        }

        [TestMethod]
        public void StripComments_MarkersInsideQuotedIdentifier_Preserved()
        {
            Assert.AreEqual("SELECT \"a--b\", \"c\"\"/*d\"", SqlCommentStripper.StripComments("SELECT \"a--b\", \"c\"\"/*d\" /* x */"));
        }

        [TestMethod]
        public void StripComments_WhitespaceInsideStringLiteral_Preserved()
        {
            const string sql = "SELECT 'line1   \r\n\r\n   line2'";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_UnterminatedBlockComment_ConsumesToEnd()
        {
            Assert.AreEqual("SELECT 1", SqlCommentStripper.StripComments("SELECT 1 /* never closed\r\nSELECT 2"));
        }

        [TestMethod]
        public void StripComments_UnterminatedNestedBlockComment_ConsumesToEnd()
        {
            Assert.AreEqual("a", SqlCommentStripper.StripComments("a /* /* inner */ outer not closed"));
        }

        [TestMethod]
        public void StripComments_UnterminatedStringLiteral_ConsumesToEnd()
        {
            const string sql = "SELECT 'never closed -- /* ";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_UnterminatedBracketIdentifier_ConsumesToEnd()
        {
            const string sql = "SELECT [never closed -- ";
            Assert.AreEqual(sql, SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_CommentOnlyLines_LeaveNoBlankLines()
        {
            const string sql = "CREATE PROCEDURE p\r\nAS\r\n-- step 1\r\n    /* block\r\n       comment */\r\n    SELECT 1\r\n";
            Assert.AreEqual("CREATE PROCEDURE p\r\nAS\r\n    SELECT 1", SqlCommentStripper.StripComments(sql));
        }

        [TestMethod]
        public void StripComments_PreservesLeadingIndentation()
        {
            Assert.AreEqual("AS\n    SELECT 1", SqlCommentStripper.StripComments("AS\n    SELECT 1 -- x"));
        }

        [TestMethod]
        public void PrepareForComparison_CommentOnlyDifference_Equal()
        {
            const string left = "CREATE PROCEDURE [dbo].[p]\r\nAS\r\n-- added comment\r\n    SELECT 1 /* inline */\r\n    FROM t";
            const string right = "CREATE PROCEDURE [dbo].[p]\r\nAS\r\n    SELECT 1\r\n    FROM t -- other comment";

            Assert.AreEqual(
                Code.PrepareForComparison(left, true, false),
                Code.PrepareForComparison(right, true, false));
        }

        [TestMethod]
        public void PrepareForComparison_CommentOnlyDifference_NotEqualWhenOptionOff()
        {
            const string left = "SELECT 1 -- a";
            const string right = "SELECT 1 -- b";

            Assert.AreNotEqual(
                Code.PrepareForComparison(left, false, false),
                Code.PrepareForComparison(right, false, false));
        }

        [TestMethod]
        public void PrepareForComparison_RealDifference_NotEqual()
        {
            const string left = "SELECT 1 -- same\r\nFROM t";
            const string right = "SELECT 2 -- same\r\nFROM t";

            Assert.AreNotEqual(
                Code.PrepareForComparison(left, true, false),
                Code.PrepareForComparison(right, true, false));
        }

        [TestMethod]
        public void PrepareForComparison_ChangeInsideStringLiteral_NotEqual()
        {
            const string left = "SELECT '-- a'";
            const string right = "SELECT '-- b'";

            Assert.AreNotEqual(
                Code.PrepareForComparison(left, true, false),
                Code.PrepareForComparison(right, true, false));
        }

        [TestMethod]
        public void PrepareForComparison_IndentationChange_NotEqualWithoutWhitespaceOption()
        {
            const string left = "AS\r\n    SELECT 1 -- x";
            const string right = "AS\r\n  SELECT 1";

            Assert.AreNotEqual(
                Code.PrepareForComparison(left, true, false),
                Code.PrepareForComparison(right, true, false));
            Assert.AreEqual(
                Code.PrepareForComparison(left, true, true),
                Code.PrepareForComparison(right, true, true));
        }

        [TestMethod]
        public void PrepareForComparison_LineCommentWithWhitespaceOption_StrippedBeforeWhitespace()
        {
            // Without stripping comments first, removing whitespace would merge the comment with the next line.
            Assert.AreEqual("SELECT1FROMt", Code.PrepareForComparison("SELECT 1 -- c\r\nFROM t", true, true));
        }
    }
}
