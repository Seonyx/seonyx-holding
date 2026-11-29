using System.Collections.Generic;
using System.Web.Mvc;

namespace Seonyx.Web.Models.ViewModels.BookEditor
{
    /// <summary>
    /// The overlay stylesheet editor page (project folder/overlay-styles.css,
    /// BookML Amendment 2 section 2.3).
    /// </summary>
    public class OverlayStylesViewModel
    {
        public int    BookProjectID { get; set; }
        public string ProjectName   { get; set; }

        /// <summary>The stylesheet text. CSS may contain "&lt;" or "&gt;", so request validation is off for it.</summary>
        [AllowHtml]
        public string Css { get; set; }

        /// <summary>Set when the file could not be read (the default is shown instead).</summary>
        public string Warning { get; set; }

        /// <summary>overlay-styles.previous.css (Save keeps one previous version), or null.</summary>
        public string PreviousCss { get; set; }

        /// <summary>The EPUB's own book.css, so the preview matches the exported book.</summary>
        public string BookCss { get; set; }

        /// <summary>The built-in default stylesheet, for the "Reset to default" button.</summary>
        public string DefaultCss { get; set; }

        /// <summary>One entry per overlay type used in the project.</summary>
        public List<OverlayTypeSample> Types { get; set; }

        public OverlayStylesViewModel()
        {
            Types = new List<OverlayTypeSample>();
        }
    }

    public class OverlayTypeSample
    {
        /// <summary>The overlay type as stored, e.g. "Sponsored Alert".</summary>
        public string Type { get; set; }

        /// <summary>The CSS class the EPUB uses for it, e.g. "overlay-sponsored-alert" (null if the type normalises to nothing).</summary>
        public string ClassName { get; set; }

        /// <summary>Number of paragraphs in the project containing this type.</summary>
        public int ParagraphCount { get; set; }

        /// <summary>The pid of the paragraph used for the preview (null for a made-up sample).</summary>
        public string SamplePid { get; set; }

        /// <summary>That paragraph rendered exactly as the EPUB renders it (XHTML).</summary>
        public string SampleHtml { get; set; }
    }
}
