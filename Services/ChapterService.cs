using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Seonyx.Web.Models;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// Chapter structure: insert, move, rename, numbered/unnumbered, delete
    /// and restore.
    ///
    /// A chapter has three separate things:
    ///   - BookmlChapterId (e.g. "CH05"): its identity. Fixed for life and
    ///     never reused in the book, even after a delete, because BookML
    ///     export and re-import match chapters by it and every paragraph id
    ///     made in the chapter starts with it.
    ///   - SortOrder: its position in the book.
    ///   - ChapterNumber: the number shown ("Chapter 3"); 0 = unnumbered
    ///     (Prologue, Epilogue). Numbers follow position: after any change
    ///     here, live numbered chapters are numbered 1..m in book order.
    ///
    /// A deleted chapter keeps everything (paragraphs, notes, draft history)
    /// and is only marked with DeletedDate, so it can be restored.
    ///
    /// Methods save but do not open a transaction; callers own it.
    /// </summary>
    public static class ChapterService
    {
        private static readonly Regex IdNumber = new Regex(@"^CH(\d{1,9})$", RegexOptions.IgnoreCase);

        /// <summary>Live (not deleted) chapters in book order.</summary>
        public static List<Chapter> LiveInOrder(SeonyxContext db, int projectId)
        {
            return db.Chapters
                .Where(c => c.BookProjectID == projectId && c.DeletedDate == null)
                .ToList()
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.ChapterNumber)
                .ThenBy(c => c.ChapterID)
                .ToList();
        }

        public static string FormatId(int n)
        {
            return "CH" + n.ToString("D2");
        }

        /// <summary>
        /// A new chapter id for the book: CH{preferred:D2} when no chapter in
        /// the book (deleted ones included) has it, otherwise one past the
        /// highest CHnn id in the book. Unnumbered chapters pass 0 and get
        /// the next free number. The SQL migration
        /// chapter-delete-unnumbered.sql applies the same rule.
        /// </summary>
        public static string NewChapterId(SeonyxContext db, int projectId, int preferredNumber)
        {
            var ids = new HashSet<string>(
                db.Chapters
                    .Where(c => c.BookProjectID == projectId && c.BookmlChapterId != null && c.BookmlChapterId != "")
                    .Select(c => c.BookmlChapterId)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);
            return NewChapterId(ids, preferredNumber);
        }

        public static string NewChapterId(ICollection<string> existingIds, int preferredNumber)
        {
            var ids = new HashSet<string>(existingIds.Where(i => !string.IsNullOrEmpty(i)), StringComparer.OrdinalIgnoreCase);
            if (preferredNumber > 0 && !ids.Contains(FormatId(preferredNumber)))
                return FormatId(preferredNumber);

            int max = 0;
            foreach (var id in ids)
            {
                var m = IdNumber.Match(id);
                int n;
                if (m.Success && int.TryParse(m.Groups[1].Value, out n) && n > max) max = n;
            }
            int next = max + 1;
            while (ids.Contains(FormatId(next))) next++;
            return FormatId(next);
        }

        /// <summary>Trimmed title, at most 500 characters; blank becomes "Chapter N", or "Untitled" when unnumbered.</summary>
        public static string CleanTitle(string title, int number)
        {
            var t = (title ?? "").Trim();
            if (t.Length == 0) return number > 0 ? "Chapter " + number : "Untitled";
            return t.Length > 500 ? t.Substring(0, 500) : t;
        }

        /// <summary>
        /// Gives the chapters in <paramref name="ordered"/> SortOrder 1..n in
        /// that order, and numbers the numbered ones 1..m. A title that is
        /// exactly the default "Chapter {old}" follows the new number.
        /// Does not save.
        /// </summary>
        public static void Renumber(IList<Chapter> ordered)
        {
            int number = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                var ch = ordered[i];
                ch.SortOrder = i + 1;
                if (ch.ChapterNumber <= 0) continue;
                number++;
                if (ch.ChapterNumber != number)
                {
                    if (ch.ChapterTitle == "Chapter " + ch.ChapterNumber)
                        ch.ChapterTitle = "Chapter " + number;
                    ch.ChapterNumber = number;
                }
            }
        }

        /// <summary>
        /// Inserts a chapter at <paramref name="position"/> (1 = first; past
        /// the end = last) with one empty paragraph, renumbers, and returns
        /// that paragraph's ID.
        /// </summary>
        public static int Insert(SeonyxContext db, BookProject project, int position, string title, bool numbered)
        {
            var ordered = LiveInOrder(db, project.BookProjectID);
            int index = Math.Max(0, Math.Min(position - 1, ordered.Count));

            // Provisional number = what Renumber will give it, so a default
            // title "Chapter N" is already right.
            int number = numbered ? ordered.Take(index).Count(c => c.ChapterNumber > 0) + 1 : 0;

            var chapter = new Chapter
            {
                BookProjectID   = project.BookProjectID,
                ChapterNumber   = number,
                ChapterTitle    = CleanTitle(title, number),
                BookmlChapterId = NewChapterId(db, project.BookProjectID, number)
            };
            ordered.Insert(index, chapter);
            Renumber(ordered);
            db.Chapters.Add(chapter);
            project.LastModifiedDate = DateTime.Now;
            db.SaveChanges();

            var pid = new BookFileParser().GenerateUniqueID(chapter.BookmlChapterId, "P");
            return BlankBookStarter.AddEmptyParagraph(db, chapter.ChapterID, 1, pid).ParagraphID;
        }

        /// <summary>Moves a live chapter to <paramref name="position"/> (1-based, clamped) and renumbers.</summary>
        public static void Move(SeonyxContext db, int projectId, int chapterId, int position)
        {
            var ordered = LiveInOrder(db, projectId);
            var chapter = ordered.FirstOrDefault(c => c.ChapterID == chapterId);
            if (chapter == null) throw new InvalidOperationException("That chapter isn't in this book.");
            ordered.Remove(chapter);
            int index = Math.Max(0, Math.Min(position - 1, ordered.Count));
            ordered.Insert(index, chapter);
            Renumber(ordered);
            Touch(db, projectId);
            db.SaveChanges();
        }

        public static void Rename(SeonyxContext db, Chapter chapter, string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new InvalidOperationException("A chapter title can't be empty.");
            chapter.ChapterTitle = CleanTitle(title, chapter.ChapterNumber);
            Touch(db, chapter.BookProjectID);
            db.SaveChanges();
        }

        /// <summary>Makes a live chapter numbered or unnumbered (Prologue, Epilogue) and renumbers.</summary>
        public static void SetNumbered(SeonyxContext db, int projectId, int chapterId, bool numbered)
        {
            var ordered = LiveInOrder(db, projectId);
            var chapter = ordered.FirstOrDefault(c => c.ChapterID == chapterId);
            if (chapter == null) throw new InvalidOperationException("That chapter isn't in this book.");
            if (numbered == (chapter.ChapterNumber > 0)) return;

            if (numbered)
            {
                int index = ordered.IndexOf(chapter);
                chapter.ChapterNumber = ordered.Take(index).Count(c => c.ChapterNumber > 0) + 1;
            }
            else
            {
                chapter.ChapterNumber = 0;
            }
            Renumber(ordered);
            Touch(db, projectId);
            db.SaveChanges();
        }

        /// <summary>Marks a live chapter deleted (its text is kept) and renumbers the rest. The last live chapter can't be deleted.</summary>
        public static void Delete(SeonyxContext db, int projectId, int chapterId)
        {
            var ordered = LiveInOrder(db, projectId);
            var chapter = ordered.FirstOrDefault(c => c.ChapterID == chapterId);
            if (chapter == null) throw new InvalidOperationException("That chapter isn't in this book.");
            if (ordered.Count == 1)
                throw new InvalidOperationException("A book needs at least one chapter, so the last one can't be deleted.");

            chapter.DeletedDate = DateTime.Now;
            ordered.Remove(chapter);
            Renumber(ordered);
            Touch(db, projectId);
            db.SaveChanges();
        }

        /// <summary>
        /// Brings a deleted chapter back at the position it had when it was
        /// deleted (Delete leaves its SortOrder untouched), or at the end if
        /// the book is now shorter than that, and renumbers. Returns the
        /// position it was restored at (1-based).
        /// </summary>
        public static int Restore(SeonyxContext db, int projectId, int chapterId)
        {
            var chapter = db.Chapters.FirstOrDefault(c => c.ChapterID == chapterId && c.BookProjectID == projectId);
            if (chapter == null || chapter.DeletedDate == null)
                throw new InvalidOperationException("That chapter isn't a deleted chapter of this book.");

            var ordered = LiveInOrder(db, projectId);
            int index = chapter.SortOrder >= 1 ? Math.Min(chapter.SortOrder - 1, ordered.Count) : ordered.Count;
            chapter.DeletedDate = null;
            ordered.Insert(index, chapter);
            Renumber(ordered);
            Touch(db, projectId);
            db.SaveChanges();
            return index + 1;
        }

        /// <summary>
        /// For a chapter just created by a text import: puts it before the
        /// first live numbered chapter with a higher number (else at the end)
        /// and resets SortOrder 1..n. Numbers are not changed: an import
        /// keeps the numbers its file names give. Does not save.
        /// </summary>
        public static void PlaceByNumber(SeonyxContext db, int projectId, Chapter chapter)
        {
            var ordered = LiveInOrder(db, projectId).Where(c => c.ChapterID != chapter.ChapterID).ToList();
            int index = ordered.Count;
            if (chapter.ChapterNumber > 0)
            {
                var after = ordered.FindIndex(c => c.ChapterNumber > chapter.ChapterNumber);
                if (after >= 0) index = after;
            }
            ordered.Insert(index, chapter);
            for (int i = 0; i < ordered.Count; i++)
                ordered[i].SortOrder = i + 1;
        }

        private static void Touch(SeonyxContext db, int projectId)
        {
            var project = db.BookProjects.Find(projectId);
            if (project != null) project.LastModifiedDate = DateTime.Now;
        }
    }
}
