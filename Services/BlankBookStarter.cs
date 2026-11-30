using System;
using System.Linq;
using Seonyx.Web.Models;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// Starts a book that a person writes in the editor, rather than one
    /// imported from BookML or text files: Draft 1 (in progress, human),
    /// Chapter 1 and one empty paragraph to type into. Also holds the
    /// helper that creates an empty paragraph, so every such paragraph (the
    /// editor's Insert, a new chapter) is created the same way. Chapter
    /// structure is in ChapterService.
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
            if (db.Paragraphs.Any(p => p.Chapter.BookProjectID == project.BookProjectID && p.Chapter.DeletedDate == null))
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
                    var paragraphId = ChapterService.Insert(db, project, int.MaxValue, chapterTitle, true);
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
    }
}
