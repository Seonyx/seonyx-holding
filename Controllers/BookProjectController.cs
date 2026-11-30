using System;
using System.Configuration;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using Seonyx.Web.Models;
using Seonyx.Web.Models.ViewModels.BookEditor;
using Seonyx.Web.Services;

namespace Seonyx.Web.Controllers
{
    public class BookProjectController : Controller
    {
        private SeonyxContext db = new SeonyxContext();

        public ActionResult Index()
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var projects = db.BookProjects
                .Where(p => p.IsActive)
                .OrderByDescending(p => p.LastModifiedDate)
                .ToList();

            var model = new BookProjectListViewModel();
            foreach (var p in projects)
            {
                model.Projects.Add(new BookProjectViewModel
                {
                    BookProjectID = p.BookProjectID,
                    ProjectName = p.ProjectName,
                    CoverImagePath = p.CoverImagePath,
                    FolderPath = p.FolderPath,
                    CreatedDate = p.CreatedDate,
                    LastModifiedDate = p.LastModifiedDate,
                    IsActive = p.IsActive,
                    TotalChapters = db.Chapters.Count(c => c.BookProjectID == p.BookProjectID && c.DeletedDate == null),
                    TotalParagraphs = db.Paragraphs.Count(pr => pr.Chapter.BookProjectID == p.BookProjectID && pr.Chapter.DeletedDate == null),
                    CurrentDraftNumber = p.CurrentDraftNumber
                });
            }

            return View(model);
        }

        public ActionResult Create()
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");
            return View(new BookProjectViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(BookProjectViewModel model)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            if (!ModelState.IsValid)
                return View(model);

            // Check for duplicate name
            if (db.BookProjects.Any(p => p.ProjectName == model.ProjectName))
            {
                ModelState.AddModelError("ProjectName", "A project with this name already exists.");
                return View(model);
            }

            // Create folder structure
            var basePath = GetBookEditorBasePath();
            var safeName = SanitizeFolderName(model.ProjectName);
            var projectPath = Path.Combine(basePath, safeName);

            Directory.CreateDirectory(projectPath);
            Directory.CreateDirectory(Path.Combine(projectPath, "uploads"));
            Directory.CreateDirectory(Path.Combine(projectPath, "covers"));
            Directory.CreateDirectory(Path.Combine(projectPath, "exports"));

            // Default overlay stylesheet, ready to edit (bundled into every EPUB)
            string overlayWarning;
            OverlayStyles.LoadOrCreate(projectPath, out overlayWarning);

            var project = new BookProject
            {
                ProjectName = model.ProjectName,
                Author = string.IsNullOrWhiteSpace(model.Author) ? null : model.Author.Trim(),
                FolderPath = projectPath,
                CreatedDate = DateTime.Now,
                LastModifiedDate = DateTime.Now,
                IsActive = true
            };

            db.BookProjects.Add(project);
            db.SaveChanges();

            // Import: the Files page, where the package or text files go.
            if (model.StartWith == "import")
            {
                TempData["Message"] = string.Format("Project \"{0}\" created. Upload a BookML package or text files to import.", model.ProjectName);
                return RedirectToAction("Index", "FileUpload", new { projectId = project.BookProjectID });
            }

            // Blank page (the default): Draft 1, Chapter 1 and an empty
            // paragraph, opened in the editor.
            try
            {
                var paragraphId = BlankBookStarter.Start(db, project, model.FirstChapterTitle);
                return RedirectToAction("Index", "Editor", new { projectId = project.BookProjectID, paragraphId });
            }
            catch (Exception ex)
            {
                TempData["Error"] = string.Format("Project \"{0}\" was created, but its first page could not be set up: {1}",
                    model.ProjectName, ImportErrorText.Describe(ex));
                return RedirectToAction("Index");
            }
        }

        // "Start writing" for a project that has no text yet (e.g. created
        // for an import that never happened).
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult StartBlank(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            try
            {
                var paragraphId = BlankBookStarter.Start(db, project, null);
                return RedirectToAction("Index", "Editor", new { projectId = project.BookProjectID, paragraphId });
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex is InvalidOperationException ? ex.Message : ImportErrorText.Describe(ex);
                return RedirectToAction("Index");
            }
        }

        public ActionResult Edit(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            var model = new BookProjectViewModel
            {
                BookProjectID = project.BookProjectID,
                ProjectName   = project.ProjectName,
                Author        = project.Author,
                CoverImagePath = project.CoverImagePath,
                FolderPath    = project.FolderPath,
                CreatedDate   = project.CreatedDate,
                LastModifiedDate = project.LastModifiedDate,
                IsActive      = project.IsActive
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(BookProjectViewModel model)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            if (!ModelState.IsValid)
                return View(model);

            var project = db.BookProjects.Find(model.BookProjectID);
            if (project == null) return HttpNotFound();

            // Check for duplicate name (excluding current)
            if (db.BookProjects.Any(p => p.ProjectName == model.ProjectName && p.BookProjectID != model.BookProjectID))
            {
                ModelState.AddModelError("ProjectName", "A project with this name already exists.");
                return View(model);
            }

            project.ProjectName      = model.ProjectName;
            project.Author           = model.Author;
            project.IsActive         = model.IsActive;
            project.LastModifiedDate = DateTime.Now;

            db.SaveChanges();

            TempData["Message"] = "Project updated successfully.";
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            // ImportLogs have no cascade — must be deleted manually before the project
            var logs = db.ImportLogs.Where(l => l.BookProjectID == id).ToList();
            db.ImportLogs.RemoveRange(logs);
            db.SaveChanges();

            // Delete folder if it exists
            if (Directory.Exists(project.FolderPath))
            {
                Directory.Delete(project.FolderPath, true);
            }

            db.BookProjects.Remove(project);
            db.SaveChanges();

            TempData["Message"] = string.Format("Project \"{0}\" deleted.", project.ProjectName);
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UploadCover(int id, HttpPostedFileBase coverImage)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            if (coverImage != null && coverImage.ContentLength > 0)
            {
                var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif" };
                var ext = Path.GetExtension(coverImage.FileName).ToLowerInvariant();

                if (!allowedExtensions.Contains(ext))
                {
                    TempData["Error"] = "Cover image must be a JPG, PNG, or GIF file.";
                    return RedirectToAction("Edit", new { id });
                }

                var coversPath = Path.Combine(project.FolderPath, "covers");
                Directory.CreateDirectory(coversPath);

                var fileName = "cover" + ext;
                var filePath = Path.Combine(coversPath, fileName);
                coverImage.SaveAs(filePath);

                // Delete old thumbnail so it gets regenerated
                DeleteThumbnail(project.CoverImagePath);

                project.CoverImagePath = filePath;
                project.LastModifiedDate = DateTime.Now;
                db.SaveChanges();

                TempData["Message"] = "Cover image uploaded successfully.";
            }

            return RedirectToAction("Edit", new { id });
        }

        // ---------------------------------------------------------------
        // Overlay stylesheet editor: {project folder}/overlay-styles.css,
        // bundled into every EPUB (BookML Amendment 2 section 2.3).
        // The action is not called OverlayStyles because that would hide
        // the OverlayStyles service class inside this controller.
        // ---------------------------------------------------------------

        public ActionResult OverlayCss(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            string warning;
            var css = OverlayStyles.LoadOrCreate(project.FolderPath, out warning);
            return View(BuildOverlayStylesModel(project, css, warning));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult OverlayCss(OverlayStylesViewModel model)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(model.BookProjectID);
            if (project == null) return HttpNotFound();

            string error;
            if (!OverlayStyles.Save(project.FolderPath, model.Css, out error))
                return View(BuildOverlayStylesModel(project, model.Css, error));

            TempData["Message"] = "Overlay styles saved. They apply to the next EPUB you export.";
            return RedirectToAction("OverlayCss", new { id = project.BookProjectID });
        }

        private OverlayStylesViewModel BuildOverlayStylesModel(BookProject project, string css, string warning)
        {
            var model = new OverlayStylesViewModel
            {
                BookProjectID = project.BookProjectID,
                ProjectName   = project.ProjectName,
                Css           = css,
                Warning       = warning,
                PreviousCss   = OverlayStyles.LoadPrevious(project.FolderPath),
                BookCss       = EpubExporter.BuildCss(),
                DefaultCss    = OverlayStyles.DefaultCss
            };

            // Every (type, paragraph) pair in the project, in reading order.
            // Grouped in memory without regard to case, as SQL Server's
            // collation and the CSS class name both ignore case.
            var uses = db.ParagraphRuns
                .Where(r => r.OverlayType != null && r.Paragraph.Chapter.BookProjectID == project.BookProjectID
                         && r.Paragraph.Chapter.DeletedDate == null)
                .Select(r => new
                {
                    r.OverlayType,
                    r.ParagraphID,
                    r.Paragraph.UniqueID,
                    r.Paragraph.Chapter.SortOrder,
                    r.Paragraph.Chapter.ChapterNumber,
                    r.Paragraph.OrdinalPosition
                })
                .Distinct()
                .ToList()
                .OrderBy(u => u.SortOrder).ThenBy(u => u.ChapterNumber).ThenBy(u => u.OrdinalPosition)
                .GroupBy(u => u.OverlayType, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Take(30)
                .ToList();

            if (uses.Count > 0)
            {
                var sampleIds = uses.Select(g => g.First().ParagraphID).Distinct().ToList();
                var runsByPara = db.ParagraphRuns
                    .Where(r => sampleIds.Contains(r.ParagraphID))
                    .ToList()
                    .GroupBy(r => r.ParagraphID)
                    .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Seq).ToList());

                foreach (var g in uses)
                {
                    var first = g.First();
                    model.Types.Add(new OverlayTypeSample
                    {
                        Type           = g.Key,
                        ClassName      = ClassNameFor(g.Key),
                        ParagraphCount = g.Select(u => u.ParagraphID).Distinct().Count(),
                        SamplePid      = first.UniqueID,
                        SampleHtml     = RunsToXhtml.RenderParagraph(
                            ParagraphRunService.ToInlineRuns(runsByPara[first.ParagraphID]), null)
                    });
                }
            }
            else
            {
                // No overlays marked yet: show the starter types, one inside a
                // sentence and one as a whole paragraph.
                AddMadeUpSample(model, "hud", new[] { "LAP 3 OF 12", null, "FUEL LOW" }, true);
                AddMadeUpSample(model, "Sponsored Alert", new[] { "Stay hydrated with AguaPure." }, false);
                AddMadeUpSample(model, "System Message", new[] { "Connection lost." }, false);
                AddMadeUpSample(model, "Subtitle", new[] { "Where are you going?" }, false);
            }

            return model;
        }

        // A null entry in lines is a line break inside the overlay.
        private static void AddMadeUpSample(OverlayStylesViewModel model, string type, string[] lines, bool wholeParagraph)
        {
            var runs = new System.Collections.Generic.List<InlineRun>();
            if (!wholeParagraph) runs.Add(new InlineRun { Text = "The words appeared in front of him: " });
            foreach (var line in lines)
            {
                runs.Add(line == null
                    ? new InlineRun { IsBreak = true, OverlayType = type }
                    : new InlineRun { Text = line, OverlayType = type });
            }
            if (!wholeParagraph) runs.Add(new InlineRun { Text = " Then they faded." });

            model.Types.Add(new OverlayTypeSample
            {
                Type       = type,
                ClassName  = ClassNameFor(type),
                SampleHtml = RunsToXhtml.RenderParagraph(runs, null)
            });
        }

        private static string ClassNameFor(string type)
        {
            var suffix = RunsToXhtml.NormaliseClassSuffix(type);
            return suffix == null ? null : "overlay-" + suffix;
        }

        public ActionResult CoverImage(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            if (!string.IsNullOrEmpty(project.CoverImagePath) && System.IO.File.Exists(project.CoverImagePath))
            {
                var ext = Path.GetExtension(project.CoverImagePath).ToLowerInvariant();
                string contentType;
                switch (ext)
                {
                    case ".png": contentType = "image/png"; break;
                    case ".gif": contentType = "image/gif"; break;
                    default: contentType = "image/jpeg"; break;
                }
                return File(project.CoverImagePath, contentType);
            }

            return HttpNotFound();
        }

        public ActionResult CoverThumbnail(int id)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(id);
            if (project == null) return HttpNotFound();

            if (string.IsNullOrEmpty(project.CoverImagePath) || !System.IO.File.Exists(project.CoverImagePath))
                return HttpNotFound();

            var thumbPath = GetThumbnailPath(project.CoverImagePath);

            if (!System.IO.File.Exists(thumbPath))
            {
                GenerateThumbnail(project.CoverImagePath, thumbPath, 150);
            }

            var ext = Path.GetExtension(thumbPath).ToLowerInvariant();
            string contentType;
            switch (ext)
            {
                case ".png": contentType = "image/png"; break;
                case ".gif": contentType = "image/gif"; break;
                default: contentType = "image/jpeg"; break;
            }
            return File(thumbPath, contentType);
        }

        // Helpers

        private string GetThumbnailPath(string coverPath)
        {
            var dir = Path.GetDirectoryName(coverPath);
            var name = Path.GetFileNameWithoutExtension(coverPath);
            var ext = Path.GetExtension(coverPath);
            return Path.Combine(dir, name + "_thumb" + ext);
        }

        private void GenerateThumbnail(string sourcePath, string thumbPath, int maxWidth)
        {
            using (var original = System.Drawing.Image.FromFile(sourcePath))
            {
                int thumbWidth = Math.Min(maxWidth, original.Width);
                int thumbHeight = (int)(original.Height * ((double)thumbWidth / original.Width));

                using (var thumb = new Bitmap(thumbWidth, thumbHeight))
                using (var g = Graphics.FromImage(thumb))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.DrawImage(original, 0, 0, thumbWidth, thumbHeight);

                    var format = GetImageFormat(sourcePath);
                    thumb.Save(thumbPath, format);
                }
            }
        }

        private void DeleteThumbnail(string coverPath)
        {
            if (string.IsNullOrEmpty(coverPath)) return;
            // Delete any existing thumbnail regardless of extension
            var dir = Path.GetDirectoryName(coverPath);
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "cover_thumb.*"))
            {
                System.IO.File.Delete(file);
            }
            var thumbPath = GetThumbnailPath(coverPath);
            if (System.IO.File.Exists(thumbPath))
            {
                System.IO.File.Delete(thumbPath);
            }
        }

        private ImageFormat GetImageFormat(string filePath)
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            switch (ext)
            {
                case ".png": return ImageFormat.Png;
                case ".gif": return ImageFormat.Gif;
                default: return ImageFormat.Jpeg;
            }
        }

        private bool IsAuthenticated()
        {
            return User.Identity.IsAuthenticated;
        }

        private string GetBookEditorBasePath()
        {
            var configPath = ConfigurationManager.AppSettings["BookEditorFilesPath"];
            if (!string.IsNullOrEmpty(configPath))
            {
                if (configPath.StartsWith("~"))
                    return Server.MapPath(configPath);
                return configPath;
            }
            return Server.MapPath("~/App_Data/BookEditorFiles");
        }

        private string SanitizeFolderName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sanitized = new string(name.Where(c => !invalid.Contains(c)).ToArray());
            return sanitized.Replace(" ", "_");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
