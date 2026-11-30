using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Seonyx.Web.Services
{
    public class BookFileParser
    {
        // Regex for [[ID]] bracket format (spec format)
        private static readonly Regex BracketPattern = new Regex(
            @"\[\[([A-Za-z0-9\-]+)\]\]\s*(.*?)(?=\[\[|$)",
            RegexOptions.Singleline);

        // Regex for pipe-delimited format: ID|text (one per line)
        private static readonly Regex PipePattern = new Regex(
            @"^([A-Za-z0-9]{6,})\|(.+)$",
            RegexOptions.Multiline);

        private static readonly Regex ChapterNumberFromFilename = new Regex(
            @"[Cc]h(\d{2})_",
            RegexOptions.IgnoreCase);

        private static readonly Regex ChapterHeading = new Regex(
            @"^#\s+Chapter\s+\d+\s*[-\u2013\u2014]\s*(.+)$",
            RegexOptions.Multiline);

        public ParsedChapter ParseChapterFile(string content, string fileName)
        {
            var result = new ParsedChapter();
            result.SourceFileName = fileName;

            // Extract chapter number from filename
            var chNumMatch = ChapterNumberFromFilename.Match(fileName);
            if (chNumMatch.Success)
            {
                result.ChapterNumber = int.Parse(chNumMatch.Groups[1].Value);
            }

            // Extract chapter title from heading, or fall back to filename
            var titleMatch = ChapterHeading.Match(content);
            if (titleMatch.Success)
            {
                result.ChapterTitle = titleMatch.Groups[1].Value.Trim();
            }
            else
            {
                result.ChapterTitle = ExtractTitleFromFilename(fileName);
            }

            // Extract POV, Setting, Chapter purpose (only in bracket/markdown format)
            result.POV = ExtractSection(content, "## POV");
            result.Setting = ExtractSection(content, "## Setting");
            result.ChapterPurpose = ExtractSection(content, "## Chapter purpose");

            // Try bracket format first: [[ID]] text
            var bracketMatches = BracketPattern.Matches(content);
            if (bracketMatches.Count > 0)
            {
                int ordinal = 1;
                foreach (Match match in bracketMatches)
                {
                    result.Paragraphs.Add(new ParsedParagraph
                    {
                        UniqueID = match.Groups[1].Value.Trim(),
                        Text = match.Groups[2].Value.Trim(),
                        OrdinalPosition = ordinal++
                    });
                }
            }
            else
            {
                // Fall back to pipe-delimited format: ID|text
                var pipeMatches = PipePattern.Matches(content);
                int ordinal = 1;
                foreach (Match match in pipeMatches)
                {
                    result.Paragraphs.Add(new ParsedParagraph
                    {
                        UniqueID = match.Groups[1].Value.Trim(),
                        Text = match.Groups[2].Value.Trim(),
                        OrdinalPosition = ordinal++
                    });
                }
            }

            return result;
        }

        private static readonly string[] PlainMetaHeadings = { "## POV", "## Setting", "## Chapter purpose" };

        /// <summary>
        /// Ordinary prose -- a chapter file with no paragraph IDs, e.g. saved
        /// from a word processor. Paragraphs are the blocks between blank
        /// lines when the file has any blank lines (lines inside a block are
        /// joined with a space, as Markdown does); otherwise each line is a
        /// paragraph. The "# Chapter N - Title" heading, or a "# Title" first
        /// line, gives the title and is not text; "## POV", "## Setting" and
        /// "## Chapter purpose" headings with the lines under them (up to a
        /// blank line) are chapter details, not text.
        /// </summary>
        public PlainChapterText ParsePlainText(string content)
        {
            var result = new PlainChapterText();
            var lines = (content ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var kept = new List<string>();
            bool seenText = false;

            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                var heading = ChapterHeading.Match(trimmed);
                if (heading.Success)
                {
                    if (result.Title == null) result.Title = heading.Groups[1].Value.Trim();
                    continue;
                }
                if (!seenText && trimmed.StartsWith("# "))
                {
                    if (result.Title == null) result.Title = trimmed.Substring(2).Trim();
                    continue;
                }

                int which = Array.FindIndex(PlainMetaHeadings,
                    h => string.Equals(trimmed, h, StringComparison.OrdinalIgnoreCase));
                if (which >= 0)
                {
                    int j = i + 1;
                    while (j < lines.Length && lines[j].Trim().Length == 0) j++;
                    var body = new List<string>();
                    while (j < lines.Length && lines[j].Trim().Length > 0 && !lines[j].TrimStart().StartsWith("#"))
                    {
                        body.Add(lines[j].Trim());
                        j++;
                    }
                    var value = body.Count > 0 ? string.Join(" ", body) : null;
                    if (which == 0) result.POV = value;
                    else if (which == 1) result.Setting = value;
                    else result.ChapterPurpose = value;
                    i = j - 1;
                    continue;
                }

                if (trimmed.Length > 0) seenText = true;
                kept.Add(lines[i]);
            }

            var text = string.Join("\n", kept).Trim();
            if (text.Length == 0) return result;

            if (Regex.IsMatch(text, @"\n[ \t]*\n"))
            {
                foreach (var block in Regex.Split(text, @"\n(?:[ \t]*\n)+"))
                {
                    var joined = string.Join(" ", block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
                    if (joined.Length > 0) result.Paragraphs.Add(joined);
                }
            }
            else
            {
                foreach (var line in text.Split('\n'))
                {
                    var t = line.Trim();
                    if (t.Length > 0) result.Paragraphs.Add(t);
                }
            }
            return result;
        }

        public Dictionary<string, string> ParseMetaFile(string content)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Try bracket format first: [[ID]] text
            var bracketMatches = BracketPattern.Matches(content);
            if (bracketMatches.Count > 0)
            {
                foreach (Match match in bracketMatches)
                {
                    var uniqueId = match.Groups[1].Value.Trim();
                    var metaText = match.Groups[2].Value.Trim();
                    if (!result.ContainsKey(uniqueId))
                        result[uniqueId] = metaText;
                }
                return result;
            }

            // Fall back to pipe-delimited: ID|text or ID|ordinal|text
            var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                var parts = trimmed.Split(new[] { '|' }, 3);
                if (parts.Length < 2) continue;

                var uniqueId = parts[0].Trim();
                if (!Regex.IsMatch(uniqueId, @"^[A-Za-z0-9\-]+$")) continue;

                string metaText;
                if (parts.Length == 3)
                {
                    // ID|ordinal|text — skip the ordinal
                    metaText = parts[2].Trim();
                }
                else
                {
                    metaText = parts[1].Trim();
                }

                if (!result.ContainsKey(uniqueId))
                    result[uniqueId] = metaText;
            }

            return result;
        }

        public Dictionary<string, string> ParseNotesFile(string content)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                var pipeIndex = trimmed.IndexOf('|');
                if (pipeIndex <= 0) continue;

                var uniqueId = trimmed.Substring(0, pipeIndex).Trim();
                if (!Regex.IsMatch(uniqueId, @"^[A-Za-z0-9\-]+$")) continue;

                var noteText = trimmed.Substring(pipeIndex + 1).Trim();

                if (!result.ContainsKey(uniqueId))
                    result[uniqueId] = noteText;
            }

            return result;
        }

        // Safe alphabet: uppercase letters and digits, excluding O/I/0/1
        // to avoid visual confusion when reading or transcribing PIDs.
        private static readonly char[] _pidAlphabet =
            "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();
        private static readonly Random _rng = new Random();

        public string GenerateUniqueID(int chapterNumber, string typeCode = "P")
        {
            // Format: CH{nn}-{type code}-{8 chars from safe alphabet}
            // e.g. CH01-P-7K2Q9ZPL (paragraph), CH01-B-3XQ7M2KD (break)
            var token = new char[8];
            for (int i = 0; i < 8; i++)
                token[i] = _pidAlphabet[_rng.Next(_pidAlphabet.Length)];
            return string.Format("CH{0:D2}-{1}-{2}", chapterNumber, typeCode, new string(token));
        }

        /// <summary>
        /// A new pid whose prefix is the chapter's id (e.g. CH07-P-7K2Q9ZPL),
        /// not its number: a chapter keeps its id when it moves, so its new
        /// paragraphs keep the prefix of the chapter they belong to.
        /// </summary>
        public string GenerateUniqueID(string chapterId, string typeCode)
        {
            var prefix = Regex.Replace((chapterId ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");
            if (prefix.Length == 0) prefix = "CH00";
            var token = new char[8];
            for (int i = 0; i < 8; i++)
                token[i] = _pidAlphabet[_rng.Next(_pidAlphabet.Length)];
            return string.Format("{0}-{1}-{2}", prefix, typeCode, new string(token));
        }

        public string ClassifyFile(string fileName)
        {
            var lower = fileName.ToLowerInvariant();
            if (lower.Contains("_meta"))
                return "Meta";
            if (lower.Contains("_notes"))
                return "Notes";
            if (ChapterNumberFromFilename.IsMatch(fileName))
                return "Chapter";
            return "Unknown";
        }

        public int? ExtractChapterNumberFromFilename(string fileName)
        {
            var match = ChapterNumberFromFilename.Match(fileName);
            if (match.Success)
                return int.Parse(match.Groups[1].Value);
            return null;
        }

        private string ExtractTitleFromFilename(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            var match = ChapterNumberFromFilename.Match(name);
            if (match.Success)
            {
                name = name.Substring(match.Index + match.Length);
            }
            name = Regex.Replace(name, @"_(meta|notes)$", "", RegexOptions.IgnoreCase);
            name = name.Replace('_', ' ').Trim();
            return string.IsNullOrEmpty(name) ? null : name;
        }

        private string ExtractSection(string content, string heading)
        {
            var pattern = new Regex(
                Regex.Escape(heading) + @"\s*\n(.*?)(?=\n##|\n#\s|$)",
                RegexOptions.Singleline);
            var match = pattern.Match(content);
            if (match.Success)
                return match.Groups[1].Value.Trim();
            return null;
        }
    }

    public class ParsedChapter
    {
        public int ChapterNumber { get; set; }
        public string ChapterTitle { get; set; }
        public string POV { get; set; }
        public string Setting { get; set; }
        public string ChapterPurpose { get; set; }
        public string SourceFileName { get; set; }
        public List<ParsedParagraph> Paragraphs { get; set; }

        public ParsedChapter()
        {
            Paragraphs = new List<ParsedParagraph>();
        }
    }

    public class PlainChapterText
    {
        public string Title { get; set; }
        public string POV { get; set; }
        public string Setting { get; set; }
        public string ChapterPurpose { get; set; }
        public List<string> Paragraphs { get; set; }

        public PlainChapterText()
        {
            Paragraphs = new List<string>();
        }
    }

    public class ParsedParagraph
    {
        public string UniqueID { get; set; }
        public string Text { get; set; }
        public int OrdinalPosition { get; set; }
    }
}
