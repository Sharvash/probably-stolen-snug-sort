using System;

namespace SnugSort.Core
{
    /// <summary>Words a menu row like the game's own: "Top · Largest First" and "Compact" make "Top · Compact".</summary>
    public static class MenuLabel
    {
        private static readonly string[] Separators = { "·", "•", " – ", " — ", " - ", "：", ":", "，", "," };

        /// <summary>Returns the word alone when the game's row has no part that could be replaced.</summary>
        public static string Like(string? vanilla, string word)
        {
            if (string.IsNullOrWhiteSpace(vanilla) || word.Length == 0) return word;
            string row = vanilla!.Trim();
            int open = row.LastIndexOfAny(new[] { '(', '（' });
            if (open > 0 && (row.EndsWith(")") || row.EndsWith("）")) && open + 1 < row.Length - 1)
                return row.Substring(0, open + 1) + SameCase(row[open + 1], word) + row[row.Length - 1];
            foreach (string separator in Separators)
            {
                int at = row.LastIndexOf(separator, StringComparison.Ordinal);
                if (at <= 0) continue;
                int tail = at + separator.Length;
                while (tail < row.Length && char.IsWhiteSpace(row[tail])) tail++;
                if (tail < row.Length) return row.Substring(0, tail) + SameCase(row[tail], word);
            }
            return word;
        }

        private static string SameCase(char like, string word) =>
            char.IsLower(like) ? char.ToLowerInvariant(word[0]) + word.Substring(1) :
            char.IsUpper(like) ? char.ToUpperInvariant(word[0]) + word.Substring(1) : word;
    }
}
