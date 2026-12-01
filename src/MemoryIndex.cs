using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class MemoryIndex
{
    internal sealed record Fragment(string Id, string Source, string Heading, string Text)
    {
        internal readonly HashSet<string> BodyTerms = Terms(Text);
        internal readonly HashSet<string> TitleTerms = Terms(Heading);
    }

    private sealed record Cached(string Original, string Added, MemoryIndex Index);
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, Cached> Cache = new Dictionary<string, Cached>();
    private static readonly Regex HeadingLine = new Regex(@"^\s{0,3}#{1,6}\s+(.*?)\s*#*\s*$");
    private static readonly Regex ListLine = new Regex(@"^\s{0,3}(?:[-*+]|\d+[.)])\s+");
    private static readonly Regex Words = new Regex(@"[\p{IsCJKUnifiedIdeographs}]+|[a-z0-9]{3,}");
    private static readonly Regex FollowUp = new Regex(@"(?:^那|^它|^她|^他|^还有|^然后|^也|^再|呢[？?。！!]?$)");
    private static readonly HashSet<string> Stop = new HashSet<string>((
        "什么 怎么 哪个 哪些 哪里 这个 那个 还有 一下 请问 谢谢 知道 是不是 是什 么是 吗你 你的 我的 的生 " +
        "时候 的话 一点 是的 你有 可不 能不 不能 告诉 诉我 喜欢 hear what tell about you the and are how").Split(' '));
    private static readonly (string Canonical, string[] Aliases)[] Synonyms = {
        ("生日", new[] { "生辰", "诞辰", "出生日期", "出生那天", "哪天出生", "何时出生" }),
        ("偏好", new[] { "喜好", "最爱", "爱吃", "爱喝", "有啥爱好" }),
        ("好友", new[] { "好朋友", "挚友", "最好的朋友", "要好的朋友" }),
        ("昵称", new[] { "外号", "怎么叫你", "怎么称呼" })
    };
    private readonly Fragment[] fragments;

    private MemoryIndex(Fragment[] fragments) { this.fragments = fragments; }

    internal static MemoryIndex For(string scope, PrivateRoleDocument original, PrivateRoleDocument added)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(scope, out var item) && item.Original == original?.Utf8 && item.Added == added?.Utf8)
                return item.Index;
            var index = new MemoryIndex(Parse("原有记忆", original?.Text).Concat(Parse("新增记忆", added?.Text)).ToArray());
            Cache[scope] = new Cached(original?.Utf8, added?.Utf8, index);
            if (Cache.Count > 32) Cache.Remove(Cache.Keys.First(key => key != scope));
            return index;
        }
    }

    internal Fragment[] Search(string message, IReadOnlyList<PrivateModelTurn> recent)
    {
        var current = Terms(message);
        var followUp = message.Length <= 24 && FollowUp.IsMatch(message.Trim());
        var previous = followUp ? Terms(String.Join(" ", recent.TakeLast(2).Select(turn => turn.User + " " + turn.Assistant))) : null;
        var ranked = fragments.Select(fragment => {
            var direct = Score(fragment, current);
            var context = previous == null ? 0 : Score(fragment, previous);
            return (Fragment: fragment, Score: direct * 3 + context, Match: direct >= 3 || context >= 4);
        }).Where(hit => hit.Match).OrderByDescending(hit => hit.Score);
        var results = new List<Fragment>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int remaining = 2600;
        foreach (var hit in ranked)
        {
            var fragment = hit.Fragment;
            int size = fragment.Text.Length + fragment.Heading.Length + 32;
            if (size > remaining || !seen.Add(ListLine.Replace(fragment.Text, "").Trim())) continue;
            results.Add(fragment);
            remaining -= size;
            if (results.Count == 5) break;
        }
        return results.ToArray();
    }

    private static int Score(Fragment fragment, HashSet<string> terms) =>
        terms.Sum(term => fragment.TitleTerms.Contains(term) ? 5 : fragment.BodyTerms.Contains(term) ? 3 : 0);

    private static HashSet<string> Terms(string text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Words.Matches((text ?? "").ToLowerInvariant()))
        {
            var word = match.Value;
            if (word[0] < 128) result.Add(word);
            else for (int i = 0; i + 1 < word.Length; i++) result.Add(word.Substring(i, 2));
        }
        foreach (var synonym in Synonyms)
            if (text != null && synonym.Aliases.Any(alias => text.Contains(alias, StringComparison.Ordinal)))
                result.Add(synonym.Canonical);
        result.ExceptWith(Stop);
        return result;
    }

    private static IEnumerable<Fragment> Parse(string source, string text)
    {
        if (String.IsNullOrWhiteSpace(text)) yield break;
        var titles = new SortedDictionary<int, string>();
        var paragraph = new List<string>();
        bool fenced = false;
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Append(null))
        {
            var heading = fenced || line == null ? Match.Empty : HeadingLine.Match(line);
            if (line == null || (!fenced && (heading.Success || ListLine.IsMatch(line) || String.IsNullOrWhiteSpace(line))))
            {
                if (paragraph.Count > 0)
                {
                    var body = String.Join("\n", paragraph).Trim();
                    var title = String.Join(" / ", titles.Values);
                    if (body.Length != 0)
                        yield return new Fragment(MessageSnapshot.Hash(source + "\n" + title + "\n" + body).Substring(0, 12),
                            source, title, body);
                    paragraph.Clear();
                }
                if (heading.Success)
                {
                    int level = line.TrimStart().TakeWhile(ch => ch == '#').Count();
                    foreach (var key in titles.Keys.Where(key => key >= level).ToArray()) titles.Remove(key);
                    titles[level] = heading.Groups[1].Value;
                    continue;
                }
                if (String.IsNullOrWhiteSpace(line)) continue;
            }
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith(new string((char)96, 3), StringComparison.Ordinal) ||
                trimmed.StartsWith("~~~", StringComparison.Ordinal)) fenced = !fenced;
            paragraph.Add(line);
        }
    }
}
