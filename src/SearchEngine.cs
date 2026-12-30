using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ShortcutLauncher
{
    public static class SearchEngine
    {
        /// <summary>大文字/小文字、全角/半角、ひらがな/カタカナの違いを吸収する。</summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s;
            try { s = text.Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { s = text; } // 不正なサロゲートを含むファイル名
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.ToLowerInvariant())
                sb.Append(c >= 'ァ' && c <= 'ヶ' ? (char)(c - 0x60) : c);
            return sb.ToString();
        }

        /// <summary>空白区切りの AND 検索。空なら全件をよく使う順で返す。</summary>
        public static List<ShortcutItem> Search(IEnumerable<ShortcutItem> items, string query)
        {
            var tokens = Normalize(query).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return items
                .Select(i => new { Item = i, Score = Score(i, tokens) })
                .Where(x => x.Score >= 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Item.LaunchCount)
                .ThenBy(x => x.Item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => x.Item)
                .ToList();
        }

        private static int Score(ShortcutItem item, string[] tokens)
        {
            int total = 0;
            foreach (var t in tokens)
            {
                int s = ScoreToken(item, t);
                if (s < 0) return -1;
                total += s;
            }
            return total;
        }

        private static int ScoreToken(ShortcutItem item, string token)
        {
            int name = Match(item.NameKey, token, 100, 80, 60);
            int keyword = Match(item.KeywordsKey, token, 70, 70, 40);
            int best = Math.Max(name, keyword);
            if (best >= 0) return best;
            if (item.GroupKey.IndexOf(token, StringComparison.Ordinal) >= 0) return 30;
            if (item.TargetKey.IndexOf(token, StringComparison.Ordinal) >= 0 ||
                item.TextKey.IndexOf(token, StringComparison.Ordinal) >= 0) return 20;
            return token.Length >= 2 && IsSubsequence(item.NameKey, token) ? 10 : -1;
        }

        private static int Match(string text, string token, int prefix, int wordStart, int contains)
        {
            int i = text.IndexOf(token, StringComparison.Ordinal);
            if (i < 0) return -1;
            if (i == 0) return prefix;
            for (; i > 0; i = text.IndexOf(token, i + 1, StringComparison.Ordinal))
                if (!char.IsLetterOrDigit(text[i - 1])) return wordStart;
            return contains;
        }

        private static bool IsSubsequence(string text, string token)
        {
            int n = 0;
            foreach (char c in text)
                if (c == token[n] && ++n == token.Length) return true;
            return false;
        }
    }
}
