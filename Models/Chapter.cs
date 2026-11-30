using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Seonyx.Web.Models
{
    [Table("Chapters")]
    public class Chapter
    {
        [Key]
        public int ChapterID { get; set; }

        public int BookProjectID { get; set; }

        public int ChapterNumber { get; set; }

        /// <summary>Sort position within the book. Set from the component's index in book.xml.
        /// Numbered chapters have SortOrder == ChapterNumber; unnumbered components (epilogue, etc.)
        /// get a position after all numbered chapters.</summary>
        public int SortOrder { get; set; }

        [StringLength(500)]
        public string ChapterTitle { get; set; }

        [StringLength(255)]
        public string POV { get; set; }

        [StringLength(500)]
        public string Setting { get; set; }

        public string ChapterPurpose { get; set; }

        [StringLength(255)]
        public string SourceFileName { get; set; }

        /// <summary>The chapter's identity (e.g. 'CH05'): unique in the book, fixed for
        /// life and never reused, so it no longer matches ChapterNumber once
        /// chapters move. BookML export/import match chapters by it, and pids
        /// made in the chapter start with it. See ChapterService.</summary>
        [StringLength(50)]
        public string BookmlChapterId { get; set; }

        /// <summary>Set when the chapter is deleted in the editor. Its text, notes
        /// and draft history are kept so it can be restored; every live view
        /// and export leaves it out.</summary>
        public DateTime? DeletedDate { get; set; }

        [ForeignKey("BookProjectID")]
        public virtual BookProject BookProject { get; set; }

        public virtual ICollection<Paragraph> Paragraphs { get; set; }

        public Chapter()
        {
            Paragraphs = new HashSet<Paragraph>();
        }
    }
}
