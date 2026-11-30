using System;
using System.Linq;
using Seonyx.Web.Models;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// Starts a book that a person writes in the editor, rather than one
    /// imported from BookML or text files: Draft 1 (in progress, human),
    /// Chapter 1 and one empty paragraph to type into. Also holds the
    /// helpers the editor uses to add a chapter or an empty paragraph, so
    /// every such paragraph is created the same way.
    /// </summary>
    public static class BlankBookStarter
    {
        /// <summary>
        /// Creates Draft 1, Chapter 1 and its first (empty) paragraph, and
        /// returns that paragraph's ID. Refuses (InvalidOperationException
        /// with a readable message) if the project already has text.
        /// </summary>
        public static int Start(SeonyxContext db, BookProject project, string chapterTitle)
        {
            if (db.Paragraphs.Any(p => p.Chapter.BookProjectID == project.BookProjectID))
                throw new InvalidOperationException("This book already has text, so it can't be started from a blank page.");

            using (var tx = db.Database.BeginTransaction())
            {
                try
                {
                    if (!db.Drafts.Any(d => d.BookProjectID == project.BookProjectID && d.DraftNumber == 1))
                    {
                        db.Drafts.Add(new Draft
                        {
                            BookProjectID = project.BookProjectID,
                            DraftNumber   = 1,
                            Status        = "in-progress",
                            AuthorType    = "human",
                            Author        = project.Author ?? "",
                            BasedOn       = 0,
                            Label         = "First draft",
                            CreatedDate   = DateTime.Now
                        });
                    }
                    project.CurrentDraftNumber = 1;
                    project.LastModifiedDate   = DateTime.Now;
                    db.SaveChanges();

                    // A project with chapters but no paragraphs (an import
                    // that made empty chapters) keeps them; the new chapter
                    // goes after them.
                    var paragraphId = AddChapter(db, project, chapterTitle);
                    tx.Commit();
                    return paragraphId;
                }
                catch
                {
                    tx.Rollback();
                    throw;
                }
            }
        }

        /// <summary>
        /// Appends a chapter after the last one, with one empty paragraph,
        /// and returns that paragraph's ID. Blank title becomes "Chapter N".
        /// The caller owns any transaction.
        /// </summary>
        public static int AddChapter(SeonyxContext db, BookProject project, string title)
        {
            var existing = db.Chapters
                .Where(c => c.BookProjectID == project.BookProjectID)
                .Select(c => new { c.ChapterNumber, c.SortOrder })
                .ToList();
            int number = existing.Count == 0 ? 1 : existing.Max(c => c.ChapterNumber) + 1;
            int sort   = existing.Count == 0 ? 1 : Math.Max(existing.Max(c => c.SortOrder) + 1, number);

            var chapter = new Chapter
            {
                BookProjectID   = project.BookProjectID,
                ChapterNumber   = number,
                SortOrder       = sort,
                ChapterTitle    = CleanTitle(title, number),
                BookmlChapterId = "CH" + number.ToString("D2")
            };
            db.Chapters.Add(chapter);
            project.LastModifiedDate = DateTime.Now;
            db.SaveChanges();

            var pid = new BookFileParser().GenerateUniqueID(number, "P");
            return AddEmptyParagraph(db, chapter.ChapterID, 1, pid).ParagraphID;
        }

        /// <summary>
        /// An empty paragraph with its blank META and edit note -- the same
        /// three rows the editor's Insert creates. Saves, so the returned
        /// paragraph has its ID.
        /// </summary>
        public static Paragraph AddEmptyParagraph(SeonyxContext db, int chapterId, int ordinal, string uniqueId)
        {
            var paragraph = new Paragraph
            {
                ChapterID        = chapterId,
                UniqueID         = uniqueId,
                OrdinalPosition  = ordinal,
                ParagraphText    = "",
                CreatedDate      = DateTime.Now,
                LastModifiedDate = DateTime.Now
            };
            db.Paragraphs.Add(paragraph);
            db.SaveChanges();

            db.MetaNotes.Add(new MetaNote
            {
                ParagraphID = paragraph.ParagraphID,
                UniqueID    = uniqueId,
                MetaText    = ""
            });
            db.EditNotes.Add(new EditNote
            {
                ParagraphID      = paragraph.ParagraphID,
                UniqueID         = uniqueId,
                NoteText         = "",
                LastModifiedDate = DateTime.Now
            });
            db.SaveChanges();
            return paragraph;
        }

        /// <summary>Trimmed title, at most 500 characters (Chapter.ChapterTitle); blank becomes "Chapter N".</summary>
        public static string CleanTitle(string title, int number)
        {
            var t = (title ?? "").Trim();
            if (t.Length == 0) return "Chapter " + number;
            return t.Length > 500 ? t.Substring(0, 500) : t;
        }
    }
}
