using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Seonyx.Web.Models;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// The chapter review ODT: double-spaced, a [pid] label before each
    /// paragraph, bold / italic / small caps kept, and overlays drawn as in
    /// the EPUB from the project's overlay stylesheet (OverlayCssToOdt):
    /// one span per overlay with the character style "Overlay" or
    /// "Overlay-{type}". Black and white leaves out fills and text colour.
    /// </summary>
    public class ChapterReviewOdtExporter
    {
        // OpenDocument namespace URIs
        private static readonly XNamespace NsOffice   = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        private static readonly XNamespace NsStyle    = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        private static readonly XNamespace NsText     = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        private static readonly XNamespace NsFo       = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        private static readonly XNamespace NsSvg      = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        private static readonly XNamespace NsMeta     = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
        private static readonly XNamespace NsDc       = "http://purl.org/dc/elements/1.1/";
        private static readonly XNamespace NsManifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

        // Non-breaking space separating the pid label from the paragraph text
        private const string Nbsp = " ";

        /// <summary>One paragraph of the review: its label and its runs.</summary>
        public class ReviewParagraph
        {
            public string Pid { get; set; }
            /// <summary>A structural break: written as the scene-break symbol.</summary>
            public bool IsBreak { get; set; }
            public IList<InlineRun> Runs { get; set; }
        }

        /// <summary>
        /// Exports a single chapter as a double-spaced ODT file for editorial review.
        /// Paragraphs are ordered by OrdinalPosition. The Pid label is looked up from
        /// ParagraphVersions and used only as an identifier, never as an ordering key.
        /// </summary>
        /// <returns>Raw bytes of the .odt file.</returns>
        public byte[] Export(SeonyxContext db, int chapterId, bool blackAndWhite, out string fileName)
        {
            var chapter = db.Chapters.Find(chapterId);
            if (chapter == null)
                throw new ArgumentException("Chapter not found: " + chapterId);

            var project = db.BookProjects.Find(chapter.BookProjectID);
            string bookTitle    = project != null ? project.ProjectName : "Book";
            string chapterTitle = ChapterService.CleanTitle(chapter.ChapterTitle, chapter.ChapterNumber);

            // Load paragraphs in display order. OrdinalPosition is the sole ordering key.
            // Do NOT sort by Pid - Pid is an identity label, not an ordinal.
            var paragraphs = db.Paragraphs
                .Where(p => p.ChapterID == chapterId)
                .OrderBy(p => p.OrdinalPosition)
                .ToList();

            // Latest version per pid (ParagraphVersion.Pid equals
            // Paragraph.UniqueID). Used for the label and to spot breaks;
            // never for output order.
            var latest = db.ParagraphVersions
                .Where(v => v.ChapterID == chapterId)
                .ToList()
                .GroupBy(v => v.Pid, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.DraftNumber).First(),
                    StringComparer.OrdinalIgnoreCase);

            var runs = ManuscriptText.RunsForParagraphs(db, paragraphs);
            var review = paragraphs.Select(p =>
            {
                ParagraphVersion v;
                latest.TryGetValue(p.UniqueID ?? "", out v);
                return new ReviewParagraph
                {
                    Pid     = v != null ? v.Pid : p.UniqueID,
                    IsBreak = v != null && BreakKinds.IsBreak(v.ParaType),
                    Runs    = runs[p.ParagraphID]
                };
            }).ToList();

            // Every overlay type in the book's live chapters, so the style
            // names are the same in every chapter's export.
            int projectId = chapter.BookProjectID;
            var types = db.ParagraphRuns
                .Where(r => r.OverlayType != null && r.Paragraph.Chapter.BookProjectID == projectId
                         && r.Paragraph.Chapter.DeletedDate == null)
                .Select(r => r.OverlayType)
                .Distinct()
                .ToList()
                .Concat(review.SelectMany(p => p.Runs).Select(r => r.OverlayType).Where(t => t != null))
                .ToList();

            string warning;
            var css = OverlayStyles.LoadOrCreate(project != null ? project.FolderPath : null, out warning);

            fileName = string.Format("{0}-{1}-review{2}.odt",
                Slugify(bookTitle), Slugify(chapterTitle), blackAndWhite ? "-bw" : "");

            return BuildOdt(bookTitle, chapterTitle, review, css, types, blackAndWhite, DateTime.UtcNow);
        }

        /// <summary>The .odt bytes from loaded data (no database access, so it can be tested on its own).</summary>
        public static byte[] BuildOdt(string bookTitle, string chapterTitle, IList<ReviewParagraph> paragraphs,
            string overlayCss, IEnumerable<string> overlayTypes, bool blackAndWhite, DateTime generatedUtc)
        {
            var overlay = OverlayCssToOdt.Build(overlayCss, overlayTypes, blackAndWhite);

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    // Rule: mimetype MUST be first entry, stored (not deflated), no extra fields.
                    WriteMimetype(zip);
                    WriteManifest(zip);
                    WriteStyles(zip, overlay);
                    WriteContent(zip, chapterTitle, paragraphs);
                    WriteMeta(zip, chapterTitle, bookTitle, generatedUtc);
                }
                return ms.ToArray();
            }
        }

        private static void WriteMimetype(ZipArchive zip)
        {
            // Must be first, stored (CompressionLevel.NoCompression), no trailing newline.
            var entry = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                sw.Write("application/vnd.oasis.opendocument.text");
        }

        private static void WriteManifest(ZipArchive zip)
        {
            var doc = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(NsManifest + "manifest",
                    new XAttribute(XNamespace.Xmlns + "manifest", NsManifest.NamespaceName),
                    new XAttribute(NsManifest + "version", "1.3"),
                    new XElement(NsManifest + "file-entry",
                        new XAttribute(NsManifest + "full-path", "/"),
                        new XAttribute(NsManifest + "media-type", "application/vnd.oasis.opendocument.text"),
                        new XAttribute(NsManifest + "version", "1.3")),
                    new XElement(NsManifest + "file-entry",
                        new XAttribute(NsManifest + "full-path", "content.xml"),
                        new XAttribute(NsManifest + "media-type", "text/xml")),
                    new XElement(NsManifest + "file-entry",
                        new XAttribute(NsManifest + "full-path", "styles.xml"),
                        new XAttribute(NsManifest + "media-type", "text/xml")),
                    new XElement(NsManifest + "file-entry",
                        new XAttribute(NsManifest + "full-path", "meta.xml"),
                        new XAttribute(NsManifest + "media-type", "text/xml"))
                )
            );
            WriteXmlEntry(zip, "META-INF/manifest.xml", doc);
        }

        private static void WriteStyles(ZipArchive zip, OverlayCssToOdt.Result overlay)
        {
            var fontDecls = new XElement(NsOffice + "font-face-decls",
                overlay.Fonts.Select(f => new XElement(NsStyle + "font-face",
                    new XAttribute(NsStyle + "name", f.Name),
                    new XAttribute(NsSvg + "font-family", f.Name.IndexOf(' ') >= 0 ? "'" + f.Name + "'" : f.Name),
                    f.Generic != null ? new XAttribute(NsStyle + "font-family-generic", f.Generic) : null,
                    f.FixedPitch ? new XAttribute(NsStyle + "font-pitch", "fixed") : null)));

            var doc = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(NsOffice + "document-styles",
                    new XAttribute(XNamespace.Xmlns + "office", NsOffice.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "style",  NsStyle.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "text",   NsText.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "fo",     NsFo.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "svg",    NsSvg.NamespaceName),
                    new XAttribute(NsOffice + "version", "1.3"),

                    fontDecls,

                    new XElement(NsOffice + "styles",
                        // Body paragraph style: double-spaced, first-line indent, no inter-para space
                        new XElement(NsStyle + "style",
                            new XAttribute(NsStyle + "name", "ReviewBody"),
                            new XAttribute(NsStyle + "family", "paragraph"),
                            new XElement(NsStyle + "paragraph-properties",
                                new XAttribute(NsFo + "line-height",   "200%"),
                                new XAttribute(NsFo + "text-indent",   "0.5in"),
                                new XAttribute(NsFo + "margin-top",    "0in"),
                                new XAttribute(NsFo + "margin-bottom", "0in")),
                            new XElement(NsStyle + "text-properties",
                                new XAttribute(NsFo + "font-family", "Times New Roman"),
                                new XAttribute(NsFo + "font-size",   "12pt"))),

                        // Character style for PID label: grey Courier New 9pt
                        new XElement(NsStyle + "style",
                            new XAttribute(NsStyle + "name", "PidLabel"),
                            new XAttribute(NsStyle + "family", "text"),
                            new XElement(NsStyle + "text-properties",
                                new XAttribute(NsFo + "font-family", "Courier New"),
                                new XAttribute(NsFo + "font-size",   "9pt"),
                                new XAttribute(NsFo + "color",       "#666666"))),

                        // Chapter title style: centred, bold, 14pt, bottom margin
                        new XElement(NsStyle + "style",
                            new XAttribute(NsStyle + "name", "ChapterTitle"),
                            new XAttribute(NsStyle + "family", "paragraph"),
                            new XElement(NsStyle + "paragraph-properties",
                                new XAttribute(NsFo + "text-align",   "center"),
                                new XAttribute(NsFo + "margin-bottom","0.5in")),
                            new XElement(NsStyle + "text-properties",
                                new XAttribute(NsFo + "font-family",  "Times New Roman"),
                                new XAttribute(NsFo + "font-size",    "14pt"),
                                new XAttribute(NsFo + "font-weight",  "bold"))),

                        // Overlay character styles: the base first, then one per type.
                        CharacterStyle(overlay.Base),
                        overlay.Types.Select(CharacterStyle)
                    ),

                    new XElement(NsOffice + "automatic-styles",
                        new XElement(NsStyle + "page-layout",
                            new XAttribute(NsStyle + "name", "ReviewPage"),
                            new XElement(NsStyle + "page-layout-properties",
                                new XAttribute(NsFo + "page-width",    "8.27in"),
                                new XAttribute(NsFo + "page-height",   "11.69in"),
                                new XAttribute(NsFo + "margin-top",    "1.5in"),
                                new XAttribute(NsFo + "margin-bottom", "1.5in"),
                                new XAttribute(NsFo + "margin-left",   "1.5in"),
                                new XAttribute(NsFo + "margin-right",  "1.5in")))
                    ),

                    // Keep: besides the page layout, LibreOffice (24.2) ignores
                    // style:parent-style-name on character styles in a
                    // styles.xml that has no master-styles, so every
                    // Overlay-{type} would lose the base "Overlay" look.
                    new XElement(NsOffice + "master-styles",
                        new XElement(NsStyle + "master-page",
                            new XAttribute(NsStyle + "name", "Standard"),
                            new XAttribute(NsStyle + "page-layout-name", "ReviewPage")))
                )
            );
            WriteXmlEntry(zip, "styles.xml", doc);
        }

        private static XElement CharacterStyle(OverlayCssToOdt.OdtStyle s)
        {
            var el = new XElement(NsStyle + "style",
                new XAttribute(NsStyle + "name", s.Name),
                new XAttribute(NsStyle + "family", "text"));
            if (s.ParentName != null)
                el.Add(new XAttribute(NsStyle + "parent-style-name", s.ParentName));
            if (s.Properties.Count > 0)
                el.Add(new XElement(NsStyle + "text-properties",
                    s.Properties.Select(kv => new XAttribute(Attr(kv.Key), kv.Value))));
            return el;
        }

        // "fo:color" -> {fo namespace}color
        private static XName Attr(string qualified)
        {
            int colon = qualified.IndexOf(':');
            var prefix = qualified.Substring(0, colon);
            var local = qualified.Substring(colon + 1);
            switch (prefix)
            {
                case "fo":    return NsFo + local;
                case "style": return NsStyle + local;
                default: throw new ArgumentException("Unknown ODT attribute prefix: " + qualified);
            }
        }

        // ---------------------------------------------------------------
        // content.xml
        // ---------------------------------------------------------------

        // Inner formatting: one automatic text style per combination used.
        private const int Bold = 1, Italic = 2, SmallCaps = 4;

        private static string FormatStyleName(int flags)
        {
            return "T" + flags;
        }

        private static void WriteContent(ZipArchive zip, string chapterTitle, IList<ReviewParagraph> paragraphs)
        {
            var usedFormats = new SortedSet<int>();

            var body = new XElement(NsOffice + "text",
                new XElement(NsText + "p",
                    new XAttribute(NsText + "style-name", "ChapterTitle"),
                    new XText(chapterTitle ?? ""))
            );

            // Paragraphs in the order given (OrdinalPosition); the pid is a label only.
            foreach (var para in paragraphs)
            {
                var paraEl = new XElement(NsText + "p",
                    new XAttribute(NsText + "style-name", "ReviewBody"),
                    new XElement(NsText + "span",
                        new XAttribute(NsText + "style-name", "PidLabel"),
                        new XText("[" + para.Pid + "]" + Nbsp)));

                if (para.IsBreak)
                    paraEl.Add(new XText(BreakKinds.SceneBreakSymbol));
                else
                    paraEl.Add(InlineNodes(para.Runs ?? new List<InlineRun>(), usedFormats));
                body.Add(paraEl);
            }

            var automatic = new XElement(NsOffice + "automatic-styles",
                usedFormats.Select(flags => new XElement(NsStyle + "style",
                    new XAttribute(NsStyle + "name", FormatStyleName(flags)),
                    new XAttribute(NsStyle + "family", "text"),
                    new XElement(NsStyle + "text-properties",
                        (flags & Bold) != 0 ? new XAttribute(NsFo + "font-weight", "bold") : null,
                        (flags & Italic) != 0 ? new XAttribute(NsFo + "font-style", "italic") : null,
                        (flags & SmallCaps) != 0 ? new XAttribute(NsFo + "font-variant", "small-caps") : null))));

            var doc = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(NsOffice + "document-content",
                    new XAttribute(XNamespace.Xmlns + "office", NsOffice.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "style",  NsStyle.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "text",   NsText.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "fo",     NsFo.NamespaceName),
                    new XAttribute(NsOffice + "version", "1.3"),
                    automatic,
                    new XElement(NsOffice + "body", body)
                )
            );
            WriteXmlEntry(zip, "content.xml", doc);
        }

        // The runs of one paragraph. Each overlay is ONE outer span with its
        // character style (adjacent runs of the same type, and a line break
        // inside it, stay in that span, so its border is one box); bold /
        // italic / small caps are inner spans.
        private static List<object> InlineNodes(IList<InlineRun> runs, SortedSet<int> usedFormats)
        {
            var nodes = new List<object>();
            int i = 0;
            while (i < runs.Count)
            {
                var type = runs[i].OverlayType;
                int start = i;
                i++;
                while (i < runs.Count && ManuscriptText.SameGroup(runs, i, type, OverlayCssToOdt.StyleNameFor)) i++;

                var inner = FormattedNodes(runs, start, i, usedFormats);
                if (type == null)
                {
                    nodes.AddRange(inner);
                }
                else if (inner.Count > 0)
                {
                    nodes.Add(new XElement(NsText + "span",
                        new XAttribute(NsText + "style-name", OverlayCssToOdt.StyleNameFor(type)),
                        inner));
                }
            }
            return nodes;
        }

        // Text and line breaks, with adjacent runs of the same formatting in one span.
        private static List<object> FormattedNodes(IList<InlineRun> runs, int from, int to, SortedSet<int> usedFormats)
        {
            var nodes = new List<object>();
            var text = new StringBuilder();
            int flags = 0;

            Action flush = () =>
            {
                if (text.Length == 0) return;
                if (flags == 0)
                {
                    nodes.Add(new XText(text.ToString()));
                }
                else
                {
                    usedFormats.Add(flags);
                    nodes.Add(new XElement(NsText + "span",
                        new XAttribute(NsText + "style-name", FormatStyleName(flags)),
                        new XText(text.ToString())));
                }
                text.Clear();
            };

            for (int k = from; k < to; k++)
            {
                var r = runs[k];
                if (r.IsBreak)
                {
                    flush();
                    nodes.Add(new XElement(NsText + "line-break"));
                    continue;
                }
                if (string.IsNullOrEmpty(r.Text)) continue;
                int f = (r.IsStrong ? Bold : 0) | (r.IsEmph ? Italic : 0) | (r.IsSmallCaps ? SmallCaps : 0);
                if (f != flags) { flush(); flags = f; }
                text.Append(r.Text);
            }
            flush();
            return nodes;
        }

        private static void WriteMeta(ZipArchive zip, string chapterTitle,
            string bookTitle, DateTime generatedUtc)
        {
            var doc = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(NsOffice + "document-meta",
                    new XAttribute(XNamespace.Xmlns + "office", NsOffice.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "meta",   NsMeta.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "dc",     NsDc.NamespaceName),
                    new XAttribute(NsOffice + "version", "1.3"),
                    new XElement(NsOffice + "meta",
                        new XElement(NsMeta + "generator", "Seonyx Book Editor"),
                        new XElement(NsDc + "title", chapterTitle ?? ""),
                        new XElement(NsDc + "description", "Editorial review export — " + bookTitle),
                        new XElement(NsMeta + "creation-date",
                            generatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"))
                    )
                )
            );
            WriteXmlEntry(zip, "meta.xml", doc);
        }

        private static void WriteXmlEntry(ZipArchive zip, string entryName, XDocument doc)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding    = new UTF8Encoding(false),
                Indent      = false
            }))
            {
                doc.Save(writer);
            }
        }

        private static string Slugify(string text)
        {
            if (string.IsNullOrEmpty(text)) return "untitled";
            var slug = text.ToLowerInvariant();
            slug = Regex.Replace(slug, @"[^a-z0-9\s-]", "");
            slug = Regex.Replace(slug, @"\s+", "-");
            slug = slug.Trim('-');
            return string.IsNullOrEmpty(slug) ? "untitled" : slug;
        }
    }
}
