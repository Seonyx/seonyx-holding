using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Seonyx.Web.Models.ViewModels.BookEditor
{
    public class BookProjectViewModel
    {
        public int BookProjectID { get; set; }

        [Required]
        [StringLength(255)]
        [Display(Name = "Project Name")]
        [RegularExpression(@"^[a-zA-Z0-9\s\-]+$", ErrorMessage = "Project name can only contain letters, numbers, spaces, and hyphens.")]
        public string ProjectName { get; set; }

        [StringLength(255)]
        [Display(Name = "Author")]
        public string Author { get; set; }

        public string CoverImagePath { get; set; }
        public string FolderPath { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime LastModifiedDate { get; set; }
        public bool IsActive { get; set; }
        public int TotalChapters { get; set; }
        public int TotalParagraphs { get; set; }
        public int CurrentDraftNumber { get; set; }

        /// <summary>Create page: "blank" (write the book in the editor) or "import" (BookML package or text files).</summary>
        public string StartWith { get; set; }

        /// <summary>Create page, blank start: title of chapter 1 (blank becomes "Chapter 1").</summary>
        [StringLength(500)]
        [Display(Name = "First chapter title")]
        public string FirstChapterTitle { get; set; }
    }

    public class BookProjectListViewModel
    {
        public List<BookProjectViewModel> Projects { get; set; }

        public BookProjectListViewModel()
        {
            Projects = new List<BookProjectViewModel>();
        }
    }
}
