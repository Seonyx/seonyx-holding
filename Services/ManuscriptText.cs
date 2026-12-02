using System.Collections.Generic;
using System.Linq;
using System.Text;
using Seonyx.Web.Models;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// Paragraph text for the plain manuscript exports (Manuscript Only .md
    /// files and the chapter review ODT), built from the formatting runs.
    ///
    /// These exports used to write Paragraph.ParagraphText, a deprecated
    /// mirror kept for search, which leaves overlay text out on purpose and
    /// drops line breaks -- so overlay sentences vanished from the
    /// manuscript. Here every run's text is kept:
    ///   - overlay text is wrapped in single quotes, unless quotes already
    ///     enclose it (inside the overlay, or in the prose either side);
    ///   - Markdown mode writes bold as **x**, italic as *x*, both as
    ///     **_x_** (as RunsToMarkdownSerializer does), escapes * _ and \,
    ///     and writes a line break as a Markdown hard break; plain mode
    ///     writes the bare text with "\n" for a line break;
    ///   - small caps and emphasis types have no plain form and are dropped.
    /// </summary>
    public static class ManuscriptText
    {
        public const string OverlayQuote = "'";

        private const string MarkdownBreak = "  \n";

        private static readonly char[] Quotes =
            { '\'', '"', '\u2018', '\u2019', '\u201C', '\u201D', '\u00AB', '\u00BB' };

        /// <summary>Text per ParagraphID for the given paragraphs (one query for their runs).</summary>
        public static Dictionary<int, string> ForParagraphs(SeonyxContext db, IList<Paragraph> paragraphs, bool markdown)
        {
            return RunsForParagraphs(db, paragraphs)
                .ToDictionary(kv => kv.Key, kv => Render(kv.Value, markdown));
        }

        /// <summary>The runs a reader should use, per ParagraphID (one query for all of them).</summary>
        public static Dictionary<int, IList<InlineRun>> RunsForParagraphs(SeonyxContext db, IList<Paragraph> paragraphs)
        {
            var ids = paragraphs.Select(p => p.ParagraphID).ToList();
            var runsById = db.ParagraphRuns
                .Where(r => ids.Contains(r.ParagraphID))
                .ToList()
                .GroupBy(r => r.ParagraphID)
                .ToDictionary(g => g.Key, g => ParagraphRunService.ToInlineRuns(g.OrderBy(r => r.Seq)));

            var result = new Dictionary<int, IList<InlineRun>>();
            foreach (var p in paragraphs)
            {
                IList<InlineRun> stored;
                if (!runsById.TryGetValue(p.ParagraphID, out stored)) stored = new List<InlineRun>();
                string warning;
                result[p.ParagraphID] = PlainTextRunBuilder.EffectiveRuns(p.ParagraphText, p.UniqueID, stored, out warning);
            }
            return result;
        }

        public static string Render(IList<InlineRun> runs, bool markdown)
        {
            var sb = new StringBuilder();
            int i = 0;
            while (i < runs.Count)
            {
                var type = runs[i].OverlayType;
                int start = i;
                i++;
                while (i < runs.Count && SameGroup(runs, i, type)) i++;

                var piece = RenderStyled(runs, start, i, markdown);
                if (type == null)
                {
                    sb.Append(piece);
                }
                else
                {
                    var after = i < runs.Count ? RenderStyled(runs, i, runs.Count, markdown) : "";
                    sb.Append(QuoteOverlay(piece, sb.ToString(), after));
                }
            }
            return sb.ToString();
        }

        // Run i continues the current group when it has the group's overlay
        // type. A line break saved without a type (editor saves before the
        // 2026-11-29 fix dropped it) also continues an overlay group when the
        // next text run is in the same overlay, so the overlay stays whole.
        private static bool SameGroup(IList<InlineRun> runs, int i, string type)
        {
            return SameGroup(runs, i, type, t => t);
        }

        /// <summary>
        /// The same rule with overlay types compared by key (the review ODT
        /// passes the character-style name, so "HUD" next to "hud" stays one
        /// overlay). key(null) must be null.
        /// </summary>
        internal static bool SameGroup(IList<InlineRun> runs, int i, string type, System.Func<string, string> key)
        {
            var k = type == null ? null : key(type);
            if (Key(runs[i].OverlayType, key) == k) return true;
            if (type == null || !runs[i].IsBreak || runs[i].OverlayType != null) return false;
            for (int j = i + 1; j < runs.Count; j++)
            {
                if (runs[j].IsBreak && runs[j].OverlayType == null) continue;
                return Key(runs[j].OverlayType, key) == k;
            }
            return false;
        }

        private static string Key(string type, System.Func<string, string> key)
        {
            return type == null ? null : key(type);
        }

        private static string QuoteOverlay(string piece, string before, string after)
        {
            var core = piece.Trim();
            if (core.Length == 0) return piece;

            int leadLen = piece.Length - piece.TrimStart().Length;
            var lead = piece.Substring(0, leadLen);
            var trail = piece.Substring(leadLen + core.Length);

            // Quotes already inside the overlay at both ends ...
            var bare = core.Trim('*', '_');
            bool quotedInside = bare.Length > 0 && IsQuote(bare[0]) && IsQuote(bare[bare.Length - 1]);
            // ... or in the prose either side of it.
            var left = (before + lead).TrimEnd();
            var right = (trail + after).TrimStart();
            bool quotedOutside = left.Length > 0 && IsQuote(left[left.Length - 1])
                              && right.Length > 0 && IsQuote(right[0]);

            if (quotedInside || quotedOutside) return piece;
            return lead + OverlayQuote + core + OverlayQuote + trail;
        }

        private static bool IsQuote(char c)
        {
            return System.Array.IndexOf(Quotes, c) >= 0;
        }

        private static string RenderStyled(IList<InlineRun> runs, int from, int to, bool markdown)
        {
            var sb = new StringBuilder();
            if (!markdown)
            {
                for (int k = from; k < to; k++)
                    sb.Append(runs[k].IsBreak ? "\n" : (runs[k].Text ?? ""));
                return sb.ToString();
            }

            // Markers go round the words only, never round leading or
            // trailing spaces ("** word**" is not bold in Markdown).
            int open = 0;   // 0 none, 1 bold, 2 italic, 3 both
            for (int k = from; k < to; k++)
            {
                var run = runs[k];
                if (run.IsBreak)
                {
                    Close(sb, ref open);
                    sb.Append(MarkdownBreak);
                    continue;
                }

                var text = Escape(run.Text ?? "");
                if (text.Length == 0) continue;
                var core = text.Trim();
                if (core.Length == 0)
                {
                    Close(sb, ref open);
                    sb.Append(text);
                    continue;
                }
                int leadLen = text.Length - text.TrimStart().Length;
                var lead = text.Substring(0, leadLen);
                var trail = text.Substring(leadLen + core.Length);

                int want = (run.IsStrong ? 1 : 0) + (run.IsEmph ? 2 : 0);
                if (want != open)
                {
                    Close(sb, ref open);
                    sb.Append(lead);
                    open = want;
                    sb.Append(open == 1 ? "**" : open == 2 ? "*" : open == 3 ? "**_" : "");
                }
                else
                {
                    sb.Append(lead);
                }
                sb.Append(core);
                if (trail.Length > 0)
                {
                    Close(sb, ref open);
                    sb.Append(trail);
                }
            }
            Close(sb, ref open);
            return sb.ToString();
        }

        private static void Close(StringBuilder sb, ref int open)
        {
            sb.Append(open == 1 ? "**" : open == 2 ? "*" : open == 3 ? "_**" : "");
            open = 0;
        }

        private static string Escape(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == '*' || c == '_' || c == '\\') sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
