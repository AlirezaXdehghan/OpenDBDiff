using System.Collections.Generic;
using System.Text;

namespace OpenDBDiff.SqlServer.Schema.Model.Util
{
    /// <summary>
    /// One line of an object's script, with the text the diff view should compare it by.
    /// </summary>
    public class SqlDiffLine
    {
        public SqlDiffLine(string text, string key, bool isSignificant)
        {
            Text = text;
            Key = key;
            IsSignificant = isSignificant;
        }

        /// <summary>The line as it appears in the script.</summary>
        public string Text { get; private set; }

        /// <summary>The line with everything the comparison options ignore taken out.</summary>
        public string Key { get; private set; }

        /// <summary>False when nothing is left of the line once the ignored parts are removed.</summary>
        public bool IsSignificant { get; private set; }
    }

    /// <summary>
    /// Splits a script into lines for the diff view, so that it can leave out the differences
    /// the comparison options already ignore (comments, whitespace, letter case).
    /// </summary>
    public static class SqlDiffLines
    {
        private enum State
        {
            Code,
            BlockComment,
            Delimited
        }

        public static IList<SqlDiffLine> Split(string sql, bool ignoreComments, bool ignoreWhitespace, bool ignoreCase)
        {
            var lines = new List<SqlDiffLine>();
            if (string.IsNullOrEmpty(sql))
                return lines;

            // With no option set, every line counts and is compared as written.
            var anyOption = ignoreComments || ignoreWhitespace;
            var n = sql.Length;
            var key = new StringBuilder();
            var lineStart = 0;
            var state = State.Code;
            var depth = 0;
            var close = '\0';
            var i = 0;

            while (i <= n)
            {
                var c = i < n ? sql[i] : '\n';
                var next = i + 1 < n ? sql[i + 1] : '\0';

                if (i == n || c == '\r' || c == '\n')
                {
                    // A script ending in a newline has no extra empty last line.
                    if (i < n || i > lineStart)
                        lines.Add(CreateLine(sql.Substring(lineStart, i - lineStart), key, ignoreComments, ignoreWhitespace, ignoreCase, anyOption));
                    key.Length = 0;
                    i += i < n && c == '\r' && next == '\n' ? 2 : 1;
                    lineStart = i;
                    continue;
                }

                if (!ignoreComments)
                {
                    key.Append(c);
                    i++;
                    continue;
                }

                switch (state)
                {
                    case State.BlockComment:
                        if (c == '/' && next == '*')
                        {
                            depth++;
                            i += 2;
                        }
                        else if (c == '*' && next == '/')
                        {
                            i += 2;
                            if (--depth == 0)
                            {
                                state = State.Code;
                                // Keep the tokens on either side of the removed comment apart.
                                if (key.Length > 0 && !char.IsWhiteSpace(key[key.Length - 1]) && i < n && !char.IsWhiteSpace(sql[i]))
                                    key.Append(' ');
                            }
                        }
                        else
                            i++;
                        break;

                    case State.Delimited:
                        key.Append(c);
                        i++;
                        if (c == close)
                        {
                            if (next == close)
                            {
                                key.Append(next);
                                i++;
                            }
                            else
                                state = State.Code;
                        }
                        break;

                    default:
                        if (c == '-' && next == '-')
                        {
                            // A line comment runs to the end of the line.
                            while (i < n && sql[i] != '\r' && sql[i] != '\n')
                                i++;
                        }
                        else if (c == '/' && next == '*')
                        {
                            state = State.BlockComment;
                            depth = 1;
                            i += 2;
                        }
                        else
                        {
                            if (c == '\'' || c == '"' || c == '[')
                            {
                                state = State.Delimited;
                                close = c == '[' ? ']' : c;
                            }
                            key.Append(c);
                            i++;
                        }
                        break;
                }
            }

            return lines;
        }

        private static SqlDiffLine CreateLine(string text, StringBuilder keyBuilder, bool ignoreComments, bool ignoreWhitespace, bool ignoreCase, bool anyOption)
        {
            if (!anyOption)
                return new SqlDiffLine(text, text, true);

            string key;
            if (ignoreWhitespace)
            {
                var compact = new StringBuilder(keyBuilder.Length);
                for (var j = 0; j < keyBuilder.Length; j++)
                    if (!char.IsWhiteSpace(keyBuilder[j]))
                        compact.Append(keyBuilder[j]);
                key = compact.ToString();
            }
            else
            {
                // Removing a comment leaves trailing blanks behind; indentation still counts.
                key = keyBuilder.ToString().TrimEnd();
            }

            if (ignoreCase)
                key = key.ToUpperInvariant();

            return new SqlDiffLine(text, key, key.Length > 0);
        }
    }
}
