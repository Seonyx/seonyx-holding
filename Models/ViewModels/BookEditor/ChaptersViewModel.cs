using System;
using System.Collections.Generic;

namespace Seonyx.Web.Models.ViewModels.BookEditor
{
    /// <summary>The Chapters page: the book's chapters in order, and its deleted chapters.</summary>
    public class ChaptersViewModel
    {
        public int BookProjectID { get; set; }
        public string ProjectName { get; set; }
        public List<ChapterRow> Chapters { get; set; }
        public List<ChapterRow> Deleted { get; set; }

        public ChaptersViewModel()
        {
            Chapters = new List<ChapterRow>();
            Deleted = new List<ChapterRow>();
        }
    }

    public class ChapterRow
    {
        public int ChapterID { get; set; }
        /// <summary>1-based position among live chapters (0 for a deleted chapter).</summary>
        public int Position { get; set; }
        /// <summary>0 = unnumbered (Prologue, Epilogue).</summary>
        public int ChapterNumber { get; set; }
        public string Title { get; set; }
        public string BookmlChapterId { get; set; }
        public int ParagraphCount { get; set; }
        public int FirstParagraphID { get; set; }
        public DateTime? DeletedDate { get; set; }
    }
}
