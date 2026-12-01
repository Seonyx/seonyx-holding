using System;
using System.Linq;
using System.Web.Mvc;
using Seonyx.Web.Models;
using Seonyx.Web.Models.ViewModels.BookEditor;
using Seonyx.Web.Services;

namespace Seonyx.Web.Controllers
{
    /// <summary>
    /// The Chapters page: insert, move, rename, numbered/unnumbered, delete
    /// and restore chapters. The rules are in ChapterService.
    /// </summary>
    public class ChapterController : Controller
    {
        private SeonyxContext db = new SeonyxContext();

        public ActionResult Index(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var model = new ChaptersViewModel
            {
                BookProjectID = project.BookProjectID,
                ProjectName   = project.ProjectName
            };

            var paragraphs = db.Paragraphs
                .Where(p => p.Chapter.BookProjectID == projectId)
                .Select(p => new { p.ChapterID, p.ParagraphID, p.OrdinalPosition })
                .ToList()
                .GroupBy(p => p.ChapterID)
                .ToDictionary(g => g.Key, g => g.OrderBy(p => p.OrdinalPosition).ToList());

            int position = 0;
            foreach (var ch in ChapterService.LiveInOrder(db, projectId))
                model.Chapters.Add(Row(ch, ++position, paragraphs.ContainsKey(ch.ChapterID) ? paragraphs[ch.ChapterID].Count : 0,
                    paragraphs.ContainsKey(ch.ChapterID) ? paragraphs[ch.ChapterID][0].ParagraphID : 0));

            var deleted = db.Chapters
                .Where(c => c.BookProjectID == projectId && c.DeletedDate != null)
                .OrderByDescending(c => c.DeletedDate)
                .ToList();
            foreach (var ch in deleted)
                model.Deleted.Add(Row(ch, 0, paragraphs.ContainsKey(ch.ChapterID) ? paragraphs[ch.ChapterID].Count : 0, 0));

            return View(model);
        }

        private static ChapterRow Row(Chapter ch, int position, int paragraphCount, int firstParagraphId)
        {
            return new ChapterRow
            {
                ChapterID        = ch.ChapterID,
                Position         = position,
                ChapterNumber    = ch.ChapterNumber,
                Title            = ch.ChapterTitle,
                BookmlChapterId  = ch.BookmlChapterId,
                ParagraphCount   = paragraphCount,
                FirstParagraphID = firstParagraphId,
                DeletedDate      = ch.DeletedDate
            };
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Insert(int projectId, int position, string title, bool numbered = true)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            int paragraphId = 0;
            if (Run(() => { paragraphId = ChapterService.Insert(db, project, position, title, numbered); }, "insert the chapter"))
                return RedirectToAction("Index", "Editor", new { projectId, paragraphId });
            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Move(int projectId, int chapterId, int position)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            Run(() => ChapterService.Move(db, projectId, chapterId, position), "move the chapter");
            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Rename(int projectId, int chapterId, string title)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            var chapter = db.Chapters.FirstOrDefault(c => c.ChapterID == chapterId && c.BookProjectID == projectId);
            if (chapter == null) return HttpNotFound();
            Run(() => ChapterService.Rename(db, chapter, title), "rename the chapter");
            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult SetNumbered(int projectId, int chapterId, bool numbered)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            Run(() => ChapterService.SetNumbered(db, projectId, chapterId, numbered), "change the chapter's numbering");
            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int projectId, int chapterId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            if (Run(() => ChapterService.Delete(db, projectId, chapterId), "delete the chapter"))
                TempData["Message"] = "Chapter deleted. Its text is kept: restore it from Deleted chapters below.";
            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Restore(int projectId, int chapterId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            int position = 0;
            if (Run(() => { position = ChapterService.Restore(db, projectId, chapterId); }, "restore the chapter"))
                TempData["Message"] = "Chapter restored at position " + position + ".";
            return RedirectToAction("Index", new { projectId });
        }

        // Runs a change in a transaction. A refusal (InvalidOperationException)
        // shows its own message; anything else shows what the database said.
        private bool Run(Action change, string what)
        {
            using (var tx = db.Database.BeginTransaction())
            {
                try
                {
                    change();
                    tx.Commit();
                    return true;
                }
                catch (InvalidOperationException ex)
                {
                    tx.Rollback();
                    TempData["Error"] = ex.Message;
                }
                catch (Exception ex)
                {
                    tx.Rollback();
                    TempData["Error"] = "Couldn't " + what + ": " + ImportErrorText.Describe(ex);
                }
                return false;
            }
        }

        private bool IsAuthenticated()
        {
            return User.Identity.IsAuthenticated;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
