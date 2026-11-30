using System;
using System.Collections.Generic;

namespace Seonyx.Web.Models.ViewModels.BookEditor
{
    public class DraftListItem
    {
        public int      DraftNumber    { get; set; }
        public string   Label          { get; set; }
        public string   Status         { get; set; }
        public string   AuthorType     { get; set; }
        public string   Author         { get; set; }
        public int      BasedOn        { get; set; }
        public DateTime CreatedDate    { get; set; }
        public int      ParagraphCount { get; set; }
        public bool     CanDelete      { get; set; }
    }

    public class DraftListViewModel
    {
        public int                  BookProjectID      { get; set; }
        public string               ProjectName        { get; set; }
        public int                  CurrentDraftNumber { get; set; }
        public List<DraftListItem>  Drafts             { get; set; }

        public DraftListViewModel()
        {
            Drafts = new List<DraftListItem>();
        }
    }

    public class DraftDiffRow
    {
        public string Pid      { get; set; }
        public string TextA    { get; set; }    // null if this pid only exists in draft B (added)
        public string TextB    { get; set; }    // null if this pid only exists in draft A (removed)
        public int    SeqA     { get; set; }
        public int    SeqB     { get; set; }
        public string Status             { get; set; }    // added | removed | modified | unchanged
        public int?   CurrentParagraphID { get; set; }    // set when the para exists in the working copy

        private static readonly char[] _wSplit = { ' ', '\t', '\n', '\r' };

        public int WordCountA => TextA == null ? 0 :
            TextA.Split(_wSplit, StringSplitOptions.RemoveEmptyEntries).Length;

        public int WordCountB => TextB == null ? 0 :
            TextB.Split(_wSplit, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public class DraftDiffChapter
    {
        public int                  ChapterID      { get; set; }
        public int                  ChapterNumber  { get; set; }    // 0 = unnumbered
        public string               ChapterTitle   { get; set; }
        public bool                 IsDeleted      { get; set; }    // deleted in the editor; history still shown

        /// <summary>"Chapter 3: Title", or just the title for an unnumbered chapter.</summary>
        public string Heading =>
            ChapterNumber > 0
                ? "Chapter " + ChapterNumber + (string.IsNullOrEmpty(ChapterTitle) ? "" : ": " + ChapterTitle)
                : (string.IsNullOrEmpty(ChapterTitle) ? "Untitled" : ChapterTitle);

        /// <summary>Short form for the chapter list: "Ch 3: Title", or the title; "(deleted)" when deleted.</summary>
        public string NavLabel =>
            (ChapterNumber > 0
                ? "Ch " + ChapterNumber + (string.IsNullOrEmpty(ChapterTitle) ? "" : ": " + ChapterTitle)
                : (string.IsNullOrEmpty(ChapterTitle) ? "Untitled" : ChapterTitle))
            + (IsDeleted ? " (deleted)" : "");
        public List<DraftDiffRow>   Rows           { get; set; }
        public int                  AddedCount     { get; set; }
        public int                  RemovedCount   { get; set; }
        public int                  ModifiedCount  { get; set; }
        public int                  UnchangedCount { get; set; }

        public bool HasChanges => AddedCount > 0 || RemovedCount > 0 || ModifiedCount > 0;

        public DraftDiffChapter()
        {
            Rows = new List<DraftDiffRow>();
        }
    }

    public class DraftDiffViewModel
    {
        public int                        BookProjectID  { get; set; }
        public string                     ProjectName    { get; set; }
        public int                        DraftA         { get; set; }
        public string                     LabelA         { get; set; }
        public int                        DraftB         { get; set; }
        public string                     LabelB         { get; set; }
        public List<DraftDiffChapter>     Chapters       { get; set; }
        public int                        TotalAdded     { get; set; }
        public int                        TotalRemoved   { get; set; }
        public int                        TotalModified  { get; set; }
        public int                        TotalUnchanged { get; set; }
        public List<int>                  AvailableDrafts { get; set; }

        // Chapter pagination, by ChapterID: numbers repeat (unnumbered
        // chapters are all 0) and change when chapters move.
        public int  CurrentChapterID { get; set; }
        public int? PrevChapterID    { get; set; }
        public int? NextChapterID    { get; set; }

        public DraftDiffViewModel()
        {
            Chapters        = new List<DraftDiffChapter>();
            AvailableDrafts = new List<int>();
        }
    }
}
