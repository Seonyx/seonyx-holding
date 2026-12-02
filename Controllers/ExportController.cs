using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Mvc;
using Seonyx.Web.Models;
using Seonyx.Web.Models.ViewModels.BookEditor;
using Seonyx.Web.Services;

namespace Seonyx.Web.Controllers
{
    public class ExportController : Controller
    {
        private SeonyxContext db = new SeonyxContext();

        public ActionResult Index(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var model = new ExportViewModel
            {
                BookProjectID = project.BookProjectID,
                ProjectName = project.ProjectName
            };

            var chapters = ChapterService.LiveInOrder(db, projectId);

            foreach (var ch in chapters)
            {
                model.Chapters.Add(new ChapterExportItem
                {
                    ChapterID = ch.ChapterID,
                    ChapterNumber = ch.ChapterNumber,
                    ChapterTitle = ch.ChapterTitle,
                    ParagraphCount = db.Paragraphs.Count(p => p.ChapterID == ch.ChapterID)
                });
            }

            return View(model);
        }

        public ActionResult ExportChapter(int chapterId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var chapter = db.Chapters.Find(chapterId);
            if (chapter == null || chapter.DeletedDate != null) return HttpNotFound();

            var memoryStream = new MemoryStream();
            var exporter     = new BookmlExporter();
            var result       = exporter.ExportChapter(db, chapterId, memoryStream);

            if (!result.Success)
                return new HttpStatusCodeResult(System.Net.HttpStatusCode.InternalServerError,
                    "Export failed: " + string.Join("; ", result.Warnings));

            memoryStream.Position = 0;
            return File(memoryStream, "application/zip", result.ZipFileName);
        }

        // overlays=bw: Black and white (no fills, no text colour); anything
        // else: Colour.
        public ActionResult ExportChapterReview(int chapterId, string overlays = null)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var chapter = db.Chapters.Find(chapterId);
            if (chapter == null || chapter.DeletedDate != null) return HttpNotFound();

            bool blackAndWhite = string.Equals(overlays, "bw", StringComparison.OrdinalIgnoreCase);
            var exporter = new ChapterReviewOdtExporter();
            string fileName;
            byte[] bytes = exporter.Export(db, chapterId, blackAndWhite, out fileName);

            return File(bytes, "application/vnd.oasis.opendocument.text", fileName);
        }

        public ActionResult ExportManuscriptOnly(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var chapters = ChapterService.LiveInOrder(db, projectId);

            var memoryStream = new MemoryStream();
            using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                // Numbered chapters: chNN_slug.md. Unnumbered ones (Prologue,
                // Epilogue): slug.md -- never ch00_ -- with -2, -3... when two
                // share a slug. (The text importer ignores names without chNN_.)
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var chapter in chapters)
                {
                    var slug = Slugify(chapter.ChapterTitle);
                    string name;
                    if (chapter.ChapterNumber > 0)
                    {
                        name = string.Format("ch{0}_{1}.md", chapter.ChapterNumber.ToString("D2"), slug);
                    }
                    else
                    {
                        name = slug + ".md";
                        for (int n = 2; usedNames.Contains(name); n++)
                            name = string.Format("{0}-{1}.md", slug, n);
                    }
                    usedNames.Add(name);
                    var chapterMd = GenerateCleanManuscript(chapter);
                    AddTextEntry(zip, name, chapterMd);
                }
            }

            memoryStream.Position = 0;
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var zipFileName = string.Format("{0}_manuscript_{1}.zip", Slugify(project.ProjectName), timestamp);

            return File(memoryStream, "application/zip", zipFileName);
        }

        public ActionResult EpubConfig(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            bool hasExisting = !string.IsNullOrEmpty(project.CoverImagePath)
                && System.IO.File.Exists(project.CoverImagePath);

            var model = new EpubConfigViewModel
            {
                BookProjectID    = project.BookProjectID,
                ProjectName      = project.ProjectName,
                RightsHolder     = !string.IsNullOrWhiteSpace(project.Author) ? project.Author : project.ProjectName,
                CopyrightYear    = DateTime.UtcNow.Year,
                ArcDisclaimer    = true,
                HasExistingCover = hasExisting,
                CoverOption      = hasExisting ? EpubCoverOption.UseExisting : EpubCoverOption.UseGenerated
            };

            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ExportEpub(EpubConfigViewModel model, HttpPostedFileBase coverImage)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(model.BookProjectID);
            if (project == null) return HttpNotFound();
            model.ProjectName      = project.ProjectName;
            model.HasExistingCover = !string.IsNullOrEmpty(project.CoverImagePath)
                && System.IO.File.Exists(project.CoverImagePath);

            if (!ModelState.IsValid)
                return View("EpubConfig", model);

            byte[] coverBytes = null;
            string coverMime  = null;

            if (model.CoverOption == EpubCoverOption.UseExisting)
            {
                if (model.HasExistingCover)
                {
                    coverBytes = System.IO.File.ReadAllBytes(project.CoverImagePath);
                    var ext    = Path.GetExtension(project.CoverImagePath).ToLowerInvariant();
                    coverMime  = (ext == ".png") ? "image/png" : "image/jpeg";
                }
                // If somehow no existing cover, fall through to generated
            }
            else if (model.CoverOption == EpubCoverOption.Upload)
            {
                if (coverImage == null || coverImage.ContentLength == 0)
                {
                    ModelState.AddModelError("", "Please select an image file to upload.");
                    return View("EpubConfig", model);
                }
                var mime = coverImage.ContentType.ToLowerInvariant();
                if (mime != "image/jpeg" && mime != "image/jpg" && mime != "image/png")
                {
                    ModelState.AddModelError("", "Cover image must be JPEG or PNG.");
                    return View("EpubConfig", model);
                }
                if (coverImage.ContentLength > 5 * 1024 * 1024)
                {
                    ModelState.AddModelError("", "Cover image must be 5 MB or smaller.");
                    return View("EpubConfig", model);
                }
                using (var ms = new MemoryStream())
                {
                    coverImage.InputStream.CopyTo(ms);
                    coverBytes = ms.ToArray();
                }
                coverMime = (mime == "image/png") ? "image/png" : "image/jpeg";
            }
            else // UseGenerated
            {
                coverBytes = GenerateCoverImage(project.ProjectName, model.RightsHolder, model.CopyrightYear);
                coverMime  = "image/jpeg";
            }

            var memoryStream = new MemoryStream();
            var exporter     = new EpubExporter();
            var result       = exporter.Export(db, model, coverBytes, coverMime, memoryStream);

            if (!result.Success)
                return new HttpStatusCodeResult(
                    System.Net.HttpStatusCode.InternalServerError,
                    "EPUB export failed: " + string.Join("; ", result.Warnings));

            memoryStream.Position = 0;
            return File(memoryStream, "application/epub+zip", result.EpubFileName);
        }

        private byte[] GenerateCoverImage(string title, string author, int year)
        {
            const int W = 800;
            const int H = 1200;

            using (var bmp = new Bitmap(W, H))
            using (var g   = Graphics.FromImage(bmp))
            {
                g.SmoothingMode     = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                // Background — dark navy
                g.Clear(Color.FromArgb(24, 32, 56));

                // Decorative border lines
                var borderPen = new Pen(Color.FromArgb(180, 160, 100), 2);
                g.DrawRectangle(borderPen, 30, 30, W - 61, H - 61);
                g.DrawRectangle(borderPen, 40, 40, W - 81, H - 81);

                // Title
                var titleFont  = new Font("Georgia", 48, FontStyle.Bold, GraphicsUnit.Pixel);
                var titleBrush = new SolidBrush(Color.FromArgb(240, 220, 160));
                var titleArea  = new RectangleF(80, 200, W - 160, 500);
                var titleFormat = new StringFormat
                {
                    Alignment     = StringAlignment.Center,
                    LineAlignment = StringAlignment.Near,
                    Trimming      = StringTrimming.Word
                };
                g.DrawString(title, titleFont, titleBrush, titleArea, titleFormat);

                // Divider line
                g.DrawLine(new Pen(Color.FromArgb(180, 160, 100), 1), 120, H - 280, W - 120, H - 280);

                // Author
                var authorFont   = new Font("Georgia", 28, FontStyle.Regular, GraphicsUnit.Pixel);
                var authorBrush  = new SolidBrush(Color.FromArgb(200, 190, 170));
                var authorFormat = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(author, authorFont, authorBrush,
                    new RectangleF(80, H - 260, W - 160, 60), authorFormat);

                // Copyright
                var copyFont   = new Font("Arial", 18, FontStyle.Regular, GraphicsUnit.Pixel);
                var copyBrush  = new SolidBrush(Color.FromArgb(140, 130, 110));
                var copyFormat = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(string.Format("Copyright {0} {1}", year, author),
                    copyFont, copyBrush,
                    new RectangleF(80, H - 180, W - 160, 40), copyFormat);

                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Jpeg);
                    return ms.ToArray();
                }
            }
        }

        public ActionResult AudiobookConfig(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var model = new AudiobookConfigViewModel
            {
                BookProjectID      = project.BookProjectID,
                ProjectName        = project.ProjectName,
                Author             = project.Author ?? "",
                SelectedVoiceId    = VoiceLibrary.All.Count > 0 ? VoiceLibrary.All[0].VoiceId : "",
                Voices             = VoiceLibrary.All,
                SelectedDraftNumber = project.CurrentDraftNumber,
                AvailableDrafts    = BuildDraftOptions(project)
            };

            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult DownloadAudiobookPackage(AudiobookConfigViewModel model)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(model.BookProjectID);
            if (project == null) return HttpNotFound();

            model.ProjectName      = project.ProjectName;
            model.Voices           = VoiceLibrary.All;
            model.AvailableDrafts  = BuildDraftOptions(project);

            if (!ModelState.IsValid)
                return View("AudiobookConfig", model);

            var voice = VoiceLibrary.All.FirstOrDefault(
                v => string.Equals(v.VoiceId, model.SelectedVoiceId, StringComparison.OrdinalIgnoreCase));

            if (voice == null)
            {
                ModelState.AddModelError("SelectedVoiceId", "Please select a valid voice.");
                return View("AudiobookConfig", model);
            }

            if (!model.AvailableDrafts.Any(d => d.DraftNumber == model.SelectedDraftNumber))
            {
                ModelState.AddModelError("SelectedDraftNumber", "Please select a valid draft.");
                return View("AudiobookConfig", model);
            }

            var builder  = new AudiobookPackageBuilder();
            var zipBytes = builder.BuildPackage(db, model.BookProjectID, voice, model.SelectedDraftNumber,
                model.IncludeOverlays);

            var dateStamp = DateTime.Today.ToString("yyyyMMdd");
            var filename  = string.Format("{0}_audiobook_draft{1}_{2}.zip",
                Slugify(project.ProjectName), model.SelectedDraftNumber, dateStamp);

            return File(zipBytes, "application/zip", filename);
        }

        private List<DraftOption> BuildDraftOptions(BookProject project)
        {
            var drafts = db.Drafts
                .Where(d => d.BookProjectID == project.BookProjectID)
                .OrderBy(d => d.DraftNumber)
                .ToList();

            var options = new List<DraftOption>();
            foreach (var d in drafts)
            {
                string label = string.Format("Draft {0}", d.DraftNumber);
                if (!string.IsNullOrEmpty(d.Label))
                    label += " - " + d.Label;
                if (d.DraftNumber == project.CurrentDraftNumber)
                    label += " (current)";
                else if (d.Status == "snapshot")
                    label += " - snapshot";
                else if (d.Status == "abandoned")
                    label += " - abandoned";

                options.Add(new DraftOption { DraftNumber = d.DraftNumber, Label = label });
            }

            // Fallback: if no Drafts rows exist, offer just the current draft number
            if (!options.Any())
            {
                options.Add(new DraftOption
                {
                    DraftNumber = project.CurrentDraftNumber,
                    Label = string.Format("Draft {0} (current)", project.CurrentDraftNumber)
                });
            }

            return options;
        }

        public ActionResult ExportBookml(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var memoryStream = new MemoryStream();
            var exporter = new BookmlExporter();
            var result   = exporter.Export(db, projectId, memoryStream);

            if (!result.Success)
                return new HttpStatusCodeResult(System.Net.HttpStatusCode.InternalServerError,
                    "Export failed: " + string.Join("; ", result.Warnings));

            memoryStream.Position = 0;
            return File(memoryStream, "application/zip", result.ZipFileName);
        }

        // ==================== Generators ====================

        private string GenerateCleanManuscript(Chapter chapter)
        {
            var sb = new StringBuilder();
            if (chapter.ChapterNumber > 0)
                sb.AppendLine(string.Format("# Chapter {0} — {1}", chapter.ChapterNumber, chapter.ChapterTitle));
            else
                sb.AppendLine("# " + ChapterService.CleanTitle(chapter.ChapterTitle, 0));
            sb.AppendLine();

            var paragraphs = db.Paragraphs
                .Where(p => p.ChapterID == chapter.ChapterID)
                .OrderBy(p => p.OrdinalPosition)
                .ToList();

            // Pids whose latest version is a structural break (see BreakKinds).
            var breakPids = new HashSet<string>(
                db.ParagraphVersions
                    .Where(v => v.ChapterID == chapter.ChapterID)
                    .ToList()
                    .GroupBy(v => v.Pid, StringComparer.OrdinalIgnoreCase)
                    .Where(g => BreakKinds.IsBreak(g.OrderByDescending(v => v.DraftNumber).First().ParaType))
                    .Select(g => g.Key),
                StringComparer.OrdinalIgnoreCase);

            // From the runs, not ParagraphText (which leaves overlay text out).
            var texts = ManuscriptText.ForParagraphs(db, paragraphs, true);

            foreach (var para in paragraphs)
            {
                sb.AppendLine(breakPids.Contains(para.UniqueID ?? "")
                    ? BreakKinds.SceneBreakSymbol
                    : texts[para.ParagraphID]);
                sb.AppendLine();
            }

            return sb.ToString();
        }

        // ==================== Helpers ====================

        private void AddTextEntry(ZipArchive zip, string entryName, string content)
        {
            var entry = zip.CreateEntry(entryName);
            using (var writer = new System.IO.StreamWriter(entry.Open(), Encoding.UTF8))
            {
                writer.Write(content);
            }
        }

        private string Slugify(string text)
        {
            if (string.IsNullOrEmpty(text)) return "untitled";
            var slug = text.ToLowerInvariant();
            slug = Regex.Replace(slug, @"[^a-z0-9\s-]", "");
            slug = Regex.Replace(slug, @"\s+", "-");
            slug = slug.Trim('-');
            return string.IsNullOrEmpty(slug) ? "untitled" : slug;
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
