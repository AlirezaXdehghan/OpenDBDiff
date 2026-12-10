using System.Text;

namespace OpenDBDiff.SqlServer.Schema.Model.Util
{
    /// <summary>
    /// Removes T-SQL comments from code so that two objects which differ only in their comments
    /// can be compared as equal. Used for the equality decision only, never for generated scripts.
    /// </summary>
    /// <remarks>
    /// Handles <c>-- line</c> comments and <c>/* block */</c> comments, including nested block comments.
    /// Comment markers inside string literals (<c>'...'</c>, <c>N'...'</c>), bracketed identifiers
    /// (<c>[...]</c>) and double-quoted identifiers (<c>"..."</c>) are preserved, as is everything inside them.
    /// After stripping, trailing whitespace on each line is trimmed and blank lines are dropped, so
    /// the whitespace a removed comment leaves behind does not cause a difference. Leading
    /// indentation is kept. Unterminated comments, literals and identifiers run to the end of the text.
    /// A hand-written scanner is used instead of TSQL.Parser's tokenizer so that nested block comments
    /// and unterminated constructs have well-defined behaviour.
    /// </remarks>
    internal static class SqlCommentStripper
    {
        public static string StripComments(string sql)
        {
            if (string.IsNullOrEmpty(sql))
                return sql;

            var output = new StringBuilder(sql.Length);
            var n = sql.Length;
            // Index in output where the current line starts.
            var lineStart = 0;
            // Output before this index belongs to a literal or delimited identifier and must not be trimmed.
            var protectedEnd = 0;
            var i = 0;

            while (i < n)
            {
                var c = sql[i];
                var next = i + 1 < n ? sql[i + 1] : '\0';

                if (c == '\r' || c == '\n')
                {
                    var newlineLength = c == '\r' && next == '\n' ? 2 : 1;
                    EndLine(output, ref lineStart, protectedEnd, sql, i, newlineLength);
                    i += newlineLength;
                }
                else if (c == '-' && next == '-')
                {
                    i = SkipLineComment(sql, i);
                    AppendSeparator(output, lineStart, sql, i);
                }
                else if (c == '/' && next == '*')
                {
                    i = SkipBlockComment(sql, i);
                    AppendSeparator(output, lineStart, sql, i);
                }
                else if (c == '\'' || c == '"' || c == '[')
                {
                    var end = SkipDelimited(sql, i, c == '[' ? ']' : c);
                    output.Append(sql, i, end - i);
                    protectedEnd = output.Length;
                    i = end;
                }
                else
                {
                    output.Append(c);
                    i++;
                }
            }

            // Trailing blank lines (e.g. left by a removed final comment) are dropped as well.
            var length = output.Length;
            while (length > protectedEnd && char.IsWhiteSpace(output[length - 1]))
                length--;
            output.Length = length;
            return output.ToString();
        }

        /// <summary>
        /// Trims trailing whitespace of the current line and either drops the line (when blank)
        /// or appends the original newline sequence.
        /// </summary>
        private static void EndLine(StringBuilder output, ref int lineStart, int protectedEnd, string sql, int newlineIndex, int newlineLength)
        {
            var floor = protectedEnd > lineStart ? protectedEnd : lineStart;
            var length = output.Length;
            while (length > floor && char.IsWhiteSpace(output[length - 1]))
                length--;
            output.Length = length;

            if (newlineLength == 0 || length == lineStart)
                return;

            output.Append(sql, newlineIndex, newlineLength);
            lineStart = output.Length;
        }

        /// <summary>
        /// A removed comment is replaced by one space so that adjacent tokens stay separated,
        /// unless whitespace (or the start/end of a line) already separates them.
        /// </summary>
        private static void AppendSeparator(StringBuilder output, int lineStart, string sql, int nextIndex)
        {
            if (output.Length == lineStart || char.IsWhiteSpace(output[output.Length - 1]))
                return;
            if (nextIndex >= sql.Length || char.IsWhiteSpace(sql[nextIndex]))
                return;
            output.Append(' ');
        }

        /// <summary>Returns the index of the newline ending the comment (or the end of text).</summary>
        private static int SkipLineComment(string sql, int start)
        {
            var i = start + 2;
            while (i < sql.Length && sql[i] != '\r' && sql[i] != '\n')
                i++;
            return i;
        }

        /// <summary>Returns the index just past the closing marker of a (possibly nested) block comment.</summary>
        private static int SkipBlockComment(string sql, int start)
        {
            var depth = 1;
            var i = start + 2;
            while (i < sql.Length)
            {
                if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    depth++;
                    i += 2;
                }
                else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
                {
                    i += 2;
                    if (--depth == 0)
                        return i;
                }
                else
                {
                    i++;
                }
            }
            return sql.Length;
        }

        /// <summary>
        /// Returns the index just past the closing delimiter of a literal or identifier whose
        /// closing delimiter is escaped by doubling it ('', ]], "").
        /// </summary>
        private static int SkipDelimited(string sql, int start, char close)
        {
            var i = start + 1;
            while (i < sql.Length)
            {
                if (sql[i] == close)
                {
                    if (i + 1 < sql.Length && sql[i + 1] == close)
                    {
                        i += 2;
                        continue;
                    }
                    return i + 1;
                }
                i++;
            }
            return sql.Length;
        }
    }
}
