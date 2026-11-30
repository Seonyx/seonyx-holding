using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using Seonyx.Web.Models;
using Seonyx.Web.Models.ViewModels.BookEditor;
using Seonyx.Web.Services;

namespace Seonyx.Web.Controllers
{
    public class FileUploadController : Controller
    {
        private SeonyxContext db = new SeonyxContext();
        private BookFileParser parser = new BookFileParser();

        // ====================================================================
        // Import progress tracking (shared with ImportProgressController)
        // ====================================================================

        public class ImportProgressState
        {
            // volatile backing fields ensure cross-thread visibility when the
            // background import thread writes and the poll thread reads.
            private volatile int  _total;
            private volatile int  _done;
            private volatile int  _paragraphsWritten;
            private volatile bool _isComplete;
            private volatile bool _success;

            public int  Total             { get { return _total;             } set { _total             = value; } }
            public int  Done              { get { return _done;              } set { _done              = value; } }
            public int  ParagraphsWritten { get { return _paragraphsWritten; } set { _paragraphsWritten = value; } }
            public bool IsComplete        { get { return _isComplete;        } set { _isComplete        = value; } }
            public bool Success           { get { return _success;           } set { _success           = value; } }

            public string CurrentChapter { get; set; } = "";
            public string Message        { get; set; } = "";
            public string LogUrl         { get; set; } = "";

            private readonly System.Collections.Concurrent.ConcurrentQueue<string> _log
                = new System.Collections.Concurrent.ConcurrentQueue<string>();

            public void AddLine(string line)
            {
                _log.Enqueue(line);
                string discard;
                while (_log.Count > 8) _log.TryDequeue(out discard);
            }

            public string[] RecentLines { get { return _log.ToArray(); } }
        }

        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImportProgressState>
            ActiveImports = new System.Collections.Concurrent.ConcurrentDictionary<string, ImportProgressState>();

        public ActionResult Index(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var model = new FileUploadViewModel
            {
                BookProjectID  = project.BookProjectID,
                ProjectName    = project.ProjectName,
                CoverImagePath = project.CoverImagePath,
                HasParagraphs  = db.Paragraphs.Any(p => p.Chapter.BookProjectID == project.BookProjectID && p.Chapter.DeletedDate == null)
            };

            // List legacy text uploads
            var uploadsPath = Path.Combine(project.FolderPath, "uploads");
            if (Directory.Exists(uploadsPath))
            {
                foreach (var file in Directory.GetFiles(uploadsPath).Select(f => new FileInfo(f)).OrderBy(f => f.Name))
                {
                    model.ExistingFiles.Add(new UploadedFileInfo
                    {
                        FileName   = file.Name,
                        FileType   = parser.ClassifyFile(file.Name),
                        FileSize   = file.Length,
                        UploadDate = file.LastWriteTime
                    });
                }
            }

            // Show BookML package status if one has been uploaded
            var bookXmlPath = FindBookXml(project.FolderPath);
            if (bookXmlPath != null)
            {
                model.BookmlPackagePresent = true;
                model.BookmlPackagePath    = bookXmlPath;
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Upload(int projectId, IEnumerable<HttpPostedFileBase> files)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            var allowedTextExtensions = new[] { ".md", ".txt" };
            int uploaded = 0;

            if (files != null)
            {
                foreach (var file in files)
                {
                    if (file == null || file.ContentLength == 0) continue;

                    if (file.ContentLength > 10 * 1024 * 1024)
                    {
                        TempData["Error"] = string.Format(
                            "File \"{0}\" exceeds the 10 MB size limit.", file.FileName);
                        return RedirectToAction("Index", new { projectId });
                    }

                    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

                    if (ext == ".zip")
                    {
                        // BookML package: unzip to bookml/ preserving folder structure
                        var error = UnpackBookmlZip(file, project.FolderPath);
                        if (error != null)
                        {
                            TempData["Error"] = error;
                            return RedirectToAction("Index", new { projectId });
                        }
                        uploaded++;
                    }
                    else if (allowedTextExtensions.Contains(ext))
                    {
                        // Legacy text file
                        var uploadsPath = Path.Combine(project.FolderPath, "uploads");
                        Directory.CreateDirectory(uploadsPath);
                        var safeFileName = Path.GetFileName(file.FileName);
                        file.SaveAs(Path.Combine(uploadsPath, safeFileName));
                        uploaded++;
                    }
                    else
                    {
                        TempData["Error"] = string.Format(
                            "File \"{0}\" has an unsupported extension. " +
                            "Upload a BookML .zip package, or .md/.txt text files.",
                            file.FileName);
                        return RedirectToAction("Index", new { projectId });
                    }
                }
            }

            if (uploaded > 0)
                TempData["Message"] = string.Format("{0} file(s) uploaded successfully.", uploaded);

            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteFile(int projectId, string fileName)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            if (fileName.Contains("..") || Path.IsPathRooted(fileName))
                return new HttpStatusCodeResult(400, "Invalid filename");

            var safeFileName = Path.GetFileName(fileName);
            var filePath = Path.Combine(project.FolderPath, "uploads", safeFileName);

            if (System.IO.File.Exists(filePath))
            {
                System.IO.File.Delete(filePath);
                TempData["Message"] = string.Format("File \"{0}\" deleted.", safeFileName);
            }

            return RedirectToAction("Index", new { projectId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ImportFiles(int projectId)
        {
            if (!IsAuthenticated()) return RedirectToAction("Login", "Admin");

            var project = db.BookProjects.Find(projectId);
            if (project == null) return HttpNotFound();

            // Legacy text files only. A BookML package in the same project is
            // imported through its own button (StartImport); it must not
            // hijack this one.
            var uploadsPath = Path.Combine(project.FolderPath, "uploads");
            if (!Directory.Exists(uploadsPath))
            {
                TempData["Error"] = "No upload folder found. Upload files first.";
                return RedirectToAction("Index", new { projectId });
            }

            return ImportLegacyTextFiles(projectId, project, uploadsPath);
        }

        // ====================================================================
        // BookML import — AJAX entry point (returns progress token)
        // ====================================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult StartImport(int projectId)
        {
            if (!IsAuthenticated())
                return Json(new { error = "Unauthorized" });

            var project = db.BookProjects.Find(projectId);
            if (project == null)
                return Json(new { error = "Project not found" });

            var bookXmlPath = FindBookXml(project.FolderPath);
            if (bookXmlPath == null)
                return Json(new { error = "No BookML package found. Upload a .zip first." });

            var xsdBasePath    = Server.MapPath("~/App_Data/BookML");
            var importer       = new BookmlImporter(xsdBasePath);
            var bookmlRootDir  = Path.Combine(project.FolderPath, "bookml");
            var markerPath     = Path.Combine(bookmlRootDir, ".zipname");
            var sourceFileName = System.IO.File.Exists(markerPath)
                ? System.IO.File.ReadAllText(markerPath).Trim()
                : null;

            // Phase 1: validate synchronously before touching the DB
            List<string> validationWarnings2;
            var validationErrors = importer.Validate(bookXmlPath, out validationWarnings2);
            if (validationErrors.Any())
            {
                var allLines2 = new System.Collections.Generic.List<string>(validationErrors);
                if (validationWarnings2.Any())
                    allLines2.AddRange(validationWarnings2.Select(w => "WARNING: " + w));
                WriteImportLog(projectId, false, null, allLines2, sourceFileName);
                var logUrl2 = Url.Action("Index", "ImportLog", new { projectId });
                return Json(new { error = string.Format(
                    "Validation failed: {0} error(s). <a href='{1}'>View log</a>",
                    validationErrors.Count, logUrl2) });
            }
            if (validationWarnings2.Any())
            {
                var warnLines = validationWarnings2.Select(w => "WARNING: " + w).ToList();
                WriteImportLog(projectId, true, null, warnLines, sourceFileName);
            }

            var chapterCount = GetChapterCountFromBook(bookXmlPath);

            var token = Guid.NewGuid().ToString("N").Substring(0, 16);
            var state = new ImportProgressState { Total = chapterCount };
            ActiveImports[token] = state;

            // Capture everything needed in the background thread before the request ends
            var capturedBookXmlPath    = bookXmlPath;
            var capturedXsdBasePath    = xsdBasePath;
            var capturedProjectId      = projectId;
            var capturedSourceFileName = sourceFileName;
            var capturedLogUrl         = Url.Action("Index", "ImportLog", new { projectId });

            System.Web.Hosting.HostingEnvironment.QueueBackgroundWorkItem(ct =>
            {
                try
                {
                    var bgImporter = new BookmlImporter(capturedXsdBasePath);
                    ImportResult bgResult;
                    using (var importDb = new SeonyxContext())
                    {
                        bgResult = bgImporter.Import(importDb, capturedProjectId, capturedBookXmlPath,
                            (done, total, chapterTitle, parasAdded, parasUpdated) =>
                            {
                                state.Done               = done;
                                state.CurrentChapter     = chapterTitle;
                                state.ParagraphsWritten  = parasAdded + parasUpdated;
                                state.AddLine(string.Format(
                                    "Ch. {0}/{1}: {2} ({3} added, {4} updated)",
                                    done, total, chapterTitle, parasAdded, parasUpdated));
                            });
                    }
                    using (var logDb = new SeonyxContext())
                    {
                        WriteImportLogToDb(logDb, capturedProjectId, bgResult.Success,
                            bgResult, null, capturedSourceFileName);
                    }
                    state.Success = bgResult.Success;
                    state.Message = bgResult.Success
                        ? bgResult.Summary()
                        : string.Format("Import failed: {0}", string.Join("; ", bgResult.Errors));
                    state.LogUrl  = capturedLogUrl;
                    state.Done    = bgResult.ChaptersProcessed;
                }
                catch (Exception ex)
                {
                    state.Success = false;
                    state.Message = "Import failed: " + ImportErrorText.Describe(ex);
                }
                finally
                {
                    state.IsComplete = true;
                }
            });

            return Json(new { token, total = chapterCount });
        }

        private int GetChapterCountFromBook(string bookXmlPath)
        {
            try
            {
                var ns  = System.Xml.Linq.XNamespace.Get("https://bookml.org/ns/1.0");
                var doc = System.Xml.Linq.XDocument.Load(bookXmlPath);
                int count = 0;
                var contentsEl = doc.Root.Element(ns + "contents");
                if (contentsEl == null) return 0;
                foreach (var matterName in new[] { "frontmatter", "bodymatter", "backmatter" })
                {
                    var matterEl = contentsEl.Element(ns + matterName);
                    if (matterEl != null)
                        count += matterEl.Elements(ns + "component").Count();
                }
                return count;
            }
            catch { return 0; }
        }

        private void WriteImportLog(int projectId, bool success, Services.ImportResult result,
            System.Collections.Generic.List<string> extraLines, string sourceFileName = null)
        {
            WriteImportLogToDb(db, projectId, success, result, extraLines, sourceFileName);
        }

        private static void WriteImportLogToDb(SeonyxContext logDb, int projectId, bool success,
            Services.ImportResult result, System.Collections.Generic.List<string> extraLines,
            string sourceFileName = null)
        {
            var log = new ImportLog
            {
                BookProjectID     = projectId,
                ImportedAt        = DateTime.Now,
                Success           = success,
                SourceFileName    = sourceFileName,
                DraftNumber       = result != null ? result.DraftNumber       : 0,
                ChaptersProcessed = result != null ? result.ChaptersProcessed : 0,
                ParagraphsAdded   = result != null ? result.ParagraphsAdded   : 0,
                ParagraphsUpdated = result != null ? result.ParagraphsUpdated : 0,
                ParagraphsRemoved = result != null ? result.ParagraphsRemoved : 0,
                VersionsRecorded  = result != null ? result.VersionsRecorded  : 0,
                WarningCount      = result != null ? result.Warnings.Count    : 0,
                ErrorCount        = result != null ? result.Errors.Count      : (extraLines != null ? extraLines.Count : 0)
            };

            var lines = new System.Collections.Generic.List<string>();
            if (result != null)
            {
                lines.AddRange(result.Warnings);
                lines.AddRange(result.Errors);
            }
            if (extraLines != null)
                lines.AddRange(extraLines);

            log.FullLog = lines.Any() ? string.Join("\n", lines) : null;

            logDb.ImportLogs.Add(log);
            logDb.SaveChanges();
        }

        private string ImportLogLink(int projectId)
        {
            var url = Url.Action("Index", "ImportLog", new { projectId });
            return string.Format("<a href=\"{0}\">View import log</a>", url);
        }

        // ====================================================================
        // Legacy text-file import (original logic, unchanged)
        // ====================================================================

        private ActionResult ImportLegacyTextFiles(int projectId, BookProject project, string uploadsPath)
        {
            var allFiles = Directory.GetFiles(uploadsPath).Select(f => new FileInfo(f)).ToList();

            var chapterFiles = allFiles.Where(f => parser.ClassifyFile(f.Name) == "Chapter").OrderBy(f => f.Name).ToList();
            var metaFiles    = allFiles.Where(f => parser.ClassifyFile(f.Name) == "Meta").OrderBy(f => f.Name).ToList();
            var notesFiles   = allFiles.Where(f => parser.ClassifyFile(f.Name) == "Notes").OrderBy(f => f.Name).ToList();

            if (chapterFiles.Count == 0)
            {
                TempData["Error"] = "No chapter files found. Upload chapter files (e.g., ch01_title.md) first.";
                return RedirectToAction("Index", new { projectId });
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    var warnings = new List<string>();
                    int added = 0, updated = 0, unchanged = 0, removed = 0, chaptersProcessed = 0, plainFiles = 0;
                    var runService = new ParagraphRunService();
                    var importedFiles = new List<FileInfo>();

                    foreach (var chapterFile in chapterFiles)
                    {
                        var content = System.IO.File.ReadAllText(chapterFile.FullName);
                        var parsed  = parser.ParseChapterFile(content, chapterFile.Name);

                        if (parsed.ChapterNumber == 0)
                        {
                            warnings.Add(string.Format("Could not determine chapter number from \"{0}\". Skipped.", chapterFile.Name));
                            continue;
                        }

                        var chapterNum = parsed.ChapterNumber;

                        var metaDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var matchingMeta = metaFiles.FirstOrDefault(f =>
                        {
                            var num = parser.ExtractChapterNumberFromFilename(f.Name);
                            return num.HasValue && num.Value == chapterNum;
                        });
                        if (matchingMeta != null)
                            metaDict = parser.ParseMetaFile(System.IO.File.ReadAllText(matchingMeta.FullName));

                        var notesDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var matchingNotes = notesFiles.FirstOrDefault(f =>
                        {
                            var num = parser.ExtractChapterNumberFromFilename(f.Name);
                            return num.HasValue && num.Value == chapterNum;
                        });
                        if (matchingNotes != null)
                            notesDict = parser.ParseNotesFile(System.IO.File.ReadAllText(matchingNotes.FullName));

                        if (parsed.Paragraphs.Count == 0)
                        {
                            // No paragraph IDs: ordinary prose. It can't be
                            // matched to existing paragraphs, so it is added as
                            // new text and nothing is removed. (Treated as an
                            // ID file, it used to delete the whole chapter.)
                            var plain = parser.ParsePlainText(content);
                            if (plain.Paragraphs.Count == 0)
                            {
                                warnings.Add(string.Format("\"{0}\" has no text. Skipped.", chapterFile.Name));
                                continue;
                            }
                            if (matchingMeta != null || matchingNotes != null)
                            {
                                warnings.Add(string.Format(
                                    "Chapter {0}: META/notes files were ignored, because \"{1}\" has no paragraph IDs to match them to.",
                                    chapterNum, chapterFile.Name));
                            }
                            added += AddPlainTextChapter(projectId, chapterNum, parsed, plain, runService, warnings);
                            plainFiles++;
                            chaptersProcessed++;
                            importedFiles.Add(chapterFile);
                            if (matchingMeta != null) importedFiles.Add(matchingMeta);
                            if (matchingNotes != null) importedFiles.Add(matchingNotes);
                            continue;
                        }

                        var existingChapter = db.Chapters.FirstOrDefault(
                            c => c.BookProjectID == projectId && c.ChapterNumber == chapterNum && c.DeletedDate == null);

                        if (existingChapter == null)
                        {
                            var chapter = new Chapter
                            {
                                BookProjectID  = projectId,
                                ChapterNumber  = parsed.ChapterNumber,
                                BookmlChapterId = ChapterService.NewChapterId(db, projectId, parsed.ChapterNumber),
                                ChapterTitle   = parsed.ChapterTitle,
                                POV            = parsed.POV,
                                Setting        = parsed.Setting,
                                ChapterPurpose = parsed.ChapterPurpose,
                                SourceFileName = parsed.SourceFileName
                            };
                            db.Chapters.Add(chapter);
                            ChapterService.PlaceByNumber(db, projectId, chapter);
                            db.SaveChanges();

                            foreach (var pp in parsed.Paragraphs)
                            {
                                var paragraph = new Paragraph
                                {
                                    ChapterID        = chapter.ChapterID,
                                    UniqueID         = pp.UniqueID,
                                    OrdinalPosition  = pp.OrdinalPosition,
                                    ParagraphText    = pp.Text,
                                    CreatedDate      = DateTime.Now,
                                    LastModifiedDate = DateTime.Now
                                };
                                db.Paragraphs.Add(paragraph);
                                db.SaveChanges();
                                runService.SaveRunsFromPlainText(db, paragraph.ParagraphID, pp.Text, pp.UniqueID,
                                    PlainTextParsePolicy.Lenient, warnings);

                                string metaText; metaDict.TryGetValue(pp.UniqueID, out metaText);
                                db.MetaNotes.Add(new MetaNote { ParagraphID = paragraph.ParagraphID, UniqueID = pp.UniqueID, MetaText = metaText ?? "" });

                                string noteText; notesDict.TryGetValue(pp.UniqueID, out noteText);
                                db.EditNotes.Add(new EditNote { ParagraphID = paragraph.ParagraphID, UniqueID = pp.UniqueID, NoteText = noteText, LastModifiedDate = DateTime.Now });

                                added++;
                            }
                            db.SaveChanges();
                        }
                        else
                        {
                            // A re-import of this chapter shares paragraph IDs
                            // with it. A file that shares none (wrong file, or
                            // wrong number in its name) would delete the whole
                            // chapter, so it is skipped instead.
                            var fileIds = new HashSet<string>(parsed.Paragraphs.Select(p => p.UniqueID), StringComparer.OrdinalIgnoreCase);
                            var chapterIds = db.Paragraphs
                                .Where(p => p.ChapterID == existingChapter.ChapterID)
                                .Select(p => p.UniqueID)
                                .ToList();
                            if (chapterIds.Count > 0 && !chapterIds.Any(id => fileIds.Contains(id)))
                            {
                                warnings.Add(string.Format(
                                    "\"{0}\" was not imported: none of its paragraph IDs are in chapter {1}, so importing it would delete that chapter's text. Check the file and the chapter number in its name.",
                                    chapterFile.Name, chapterNum));
                                continue;
                            }

                            if (!string.IsNullOrEmpty(parsed.ChapterTitle))   existingChapter.ChapterTitle   = parsed.ChapterTitle;
                            if (!string.IsNullOrEmpty(parsed.POV))            existingChapter.POV            = parsed.POV;
                            if (!string.IsNullOrEmpty(parsed.Setting))        existingChapter.Setting        = parsed.Setting;
                            if (!string.IsNullOrEmpty(parsed.ChapterPurpose)) existingChapter.ChapterPurpose = parsed.ChapterPurpose;
                            existingChapter.SourceFileName = parsed.SourceFileName;

                            var incomingIds   = new HashSet<string>(parsed.Paragraphs.Select(p => p.UniqueID), StringComparer.OrdinalIgnoreCase);
                            var existingParas = db.Paragraphs.Where(p => p.ChapterID == existingChapter.ChapterID).ToList();

                            foreach (var p in existingParas.Where(p => !incomingIds.Contains(p.UniqueID)))
                            {
                                db.Paragraphs.Remove(p);
                                removed++;
                            }
                            db.SaveChanges();

                            foreach (var pp in parsed.Paragraphs)
                            {
                                var existingPara = existingParas.FirstOrDefault(
                                    p => string.Equals(p.UniqueID, pp.UniqueID, StringComparison.OrdinalIgnoreCase));

                                if (existingPara != null)
                                {
                                    // Re-import over an existing paragraph: if the .txt
                                    // expresses nothing new, keep its text and runs (and
                                    // so any editor-only formatting) exactly as they are.
                                    var storedRuns = ParagraphRunService.ToInlineRuns(
                                        runService.LoadRuns(db, existingPara.ParagraphID));
                                    if (PlainTextRunBuilder.IsUnchangedByPlainTextReimport(
                                            pp.Text, existingPara.ParagraphText, pp.UniqueID, storedRuns))
                                    {
                                        existingPara.OrdinalPosition = pp.OrdinalPosition;
                                        unchanged++;
                                    }
                                    else
                                    {
                                        var lost = PlainTextRunBuilder.DescribeFormattingPlainTextCannotExpress(storedRuns);
                                        existingPara.ParagraphText    = pp.Text;
                                        existingPara.OrdinalPosition  = pp.OrdinalPosition;
                                        existingPara.LastModifiedDate = DateTime.Now;
                                        runService.SaveRunsFromPlainText(db, existingPara.ParagraphID, pp.Text, pp.UniqueID,
                                            PlainTextParsePolicy.Lenient, warnings);
                                        if (lost != null)
                                        {
                                            warnings.Add(string.Format(
                                                "Paragraph {0}: text changed, so its formatting was rebuilt from the .txt file and its {1} formatting was lost (a .txt file can't express it).",
                                                pp.UniqueID, lost));
                                        }
                                        updated++;
                                    }

                                    string metaText;
                                    if (metaDict.TryGetValue(pp.UniqueID, out metaText))
                                    {
                                        var m = db.MetaNotes.FirstOrDefault(x => x.ParagraphID == existingPara.ParagraphID);
                                        if (m != null) m.MetaText = metaText;
                                        else db.MetaNotes.Add(new MetaNote { ParagraphID = existingPara.ParagraphID, UniqueID = pp.UniqueID, MetaText = metaText });
                                    }

                                    string noteText;
                                    if (notesDict.TryGetValue(pp.UniqueID, out noteText))
                                    {
                                        var n = db.EditNotes.FirstOrDefault(x => x.ParagraphID == existingPara.ParagraphID);
                                        if (n != null) { n.NoteText = noteText; n.LastModifiedDate = DateTime.Now; }
                                        else db.EditNotes.Add(new EditNote { ParagraphID = existingPara.ParagraphID, UniqueID = pp.UniqueID, NoteText = noteText, LastModifiedDate = DateTime.Now });
                                    }
                                }
                                else
                                {
                                    var paragraph = new Paragraph
                                    {
                                        ChapterID        = existingChapter.ChapterID,
                                        UniqueID         = pp.UniqueID,
                                        OrdinalPosition  = pp.OrdinalPosition,
                                        ParagraphText    = pp.Text,
                                        CreatedDate      = DateTime.Now,
                                        LastModifiedDate = DateTime.Now
                                    };
                                    db.Paragraphs.Add(paragraph);
                                    db.SaveChanges();
                                    runService.SaveRunsFromPlainText(db, paragraph.ParagraphID, pp.Text, pp.UniqueID,
                                        PlainTextParsePolicy.Lenient, warnings);

                                    string metaText; metaDict.TryGetValue(pp.UniqueID, out metaText);
                                    db.MetaNotes.Add(new MetaNote { ParagraphID = paragraph.ParagraphID, UniqueID = pp.UniqueID, MetaText = metaText ?? "" });

                                    string noteText; notesDict.TryGetValue(pp.UniqueID, out noteText);
                                    db.EditNotes.Add(new EditNote { ParagraphID = paragraph.ParagraphID, UniqueID = pp.UniqueID, NoteText = noteText, LastModifiedDate = DateTime.Now });
                                    added++;
                                }
                            }
                            db.SaveChanges();
                        }

                        chaptersProcessed++;
                        importedFiles.Add(chapterFile);
                        if (matchingMeta != null) importedFiles.Add(matchingMeta);
                        if (matchingNotes != null) importedFiles.Add(matchingNotes);

                        if (matchingMeta != null)
                        {
                            var paragraphIds = new HashSet<string>(parsed.Paragraphs.Select(p => p.UniqueID), StringComparer.OrdinalIgnoreCase);
                            var unmatched = metaDict.Keys.Where(k => !paragraphIds.Contains(k)).ToList();
                            if (unmatched.Count > 0)
                                warnings.Add(string.Format("Chapter {0}: {1} META entries had no matching paragraph.", chapterNum, unmatched.Count));
                        }
                    }

                    project.LastModifiedDate = DateTime.Now;
                    db.SaveChanges();
                    transaction.Commit();

                    var parts = new List<string> { string.Format("{0} chapter(s) processed", chaptersProcessed) };
                    if (added   > 0) parts.Add(string.Format("{0} paragraphs added",   added));
                    if (updated > 0) parts.Add(string.Format("{0} paragraphs updated", updated));
                    if (unchanged > 0) parts.Add(string.Format("{0} paragraphs unchanged", unchanged));
                    if (removed > 0) parts.Add(string.Format("{0} paragraphs removed", removed));
                    var message = "Import complete: " + string.Join(", ", parts) + ".";
                    if (plainFiles > 0)
                        message += string.Format(" {0} file(s) had no paragraph IDs, so their text was added as new paragraphs.", plainFiles);

                    // Imported files move out of uploads/, so the next import
                    // only reads new uploads (re-reading an old file would
                    // add its text again).
                    var notMoved = MoveToImportedFolder(uploadsPath, importedFiles.Distinct().ToList());
                    if (notMoved.Count > 0)
                        warnings.Add("Imported, but could not be moved to uploads/imported (delete before the next import): " + string.Join(", ", notMoved));

                    // Write log entry
                    var legacyLog = new ImportLog
                    {
                        BookProjectID     = projectId,
                        ImportedAt        = DateTime.Now,
                        Success           = true,
                        ParagraphsAdded   = added,
                        ParagraphsUpdated = updated,
                        ParagraphsRemoved = removed,
                        ChaptersProcessed = chaptersProcessed,
                        WarningCount      = warnings.Count,
                        FullLog           = warnings.Any() ? string.Join("\n", warnings) : null
                    };
                    db.ImportLogs.Add(legacyLog);
                    db.SaveChanges();

                    if (warnings.Any())
                        message += string.Format(" {0} warning(s). {1}", warnings.Count, ImportLogLink(projectId));
                    TempData["Message"] = message;
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    TempData["Error"] = "Import failed: " + ImportErrorText.Describe(ex);
                }
            }

            return RedirectToAction("Index", new { projectId });
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        /// <summary>
        /// Adds a plain-prose chapter file's paragraphs as new text: a new
        /// chapter if its number is new, otherwise after the chapter's last
        /// paragraph (an existing chapter is never renamed and nothing is
        /// removed). A chapter that holds only the one empty paragraph a
        /// blank-page start or Add Chapter makes gets its first paragraph
        /// filled instead of keeping an empty one in front. Returns the number
        /// of paragraphs written.
        /// </summary>
        private int AddPlainTextChapter(int projectId, int chapterNum, ParsedChapter parsed, PlainChapterText plain,
            ParagraphRunService runService, List<string> warnings)
        {
            var chapter = db.Chapters.FirstOrDefault(c => c.BookProjectID == projectId && c.ChapterNumber == chapterNum
                                                       && c.DeletedDate == null);
            int ordinal = 1;
            Paragraph reuse = null;

            if (chapter == null)
            {
                chapter = new Chapter
                {
                    BookProjectID   = projectId,
                    ChapterNumber   = chapterNum,
                    BookmlChapterId = ChapterService.NewChapterId(db, projectId, chapterNum),
                    ChapterTitle    = ChapterService.CleanTitle(plain.Title ?? parsed.ChapterTitle, chapterNum),
                    POV             = Cap(plain.POV, 255),
                    Setting         = Cap(plain.Setting, 500),
                    ChapterPurpose  = plain.ChapterPurpose,
                    SourceFileName  = Cap(parsed.SourceFileName, 255)
                };
                db.Chapters.Add(chapter);
                ChapterService.PlaceByNumber(db, projectId, chapter);
                db.SaveChanges();
            }
            else
            {
                var existing = db.Paragraphs
                    .Where(p => p.ChapterID == chapter.ChapterID)
                    .OrderBy(p => p.OrdinalPosition)
                    .ToList();
                if (existing.Count > 0)
                    ordinal = existing[existing.Count - 1].OrdinalPosition + 1;

                if (existing.Count == 1 && IsEmptyNormalParagraph(existing[0], chapter.ChapterID, runService))
                {
                    reuse   = existing[0];
                    ordinal = reuse.OrdinalPosition;
                }
            }

            int written = 0;
            foreach (var text in plain.Paragraphs)
            {
                Paragraph paragraph;
                if (reuse != null)
                {
                    paragraph = reuse;
                    paragraph.OrdinalPosition = ordinal++;
                    reuse = null;
                }
                else
                {
                    paragraph = BlankBookStarter.AddEmptyParagraph(db, chapter.ChapterID, ordinal++,
                        parser.GenerateUniqueID(chapter.BookmlChapterId, "P"));
                }
                paragraph.ParagraphText    = text;
                paragraph.LastModifiedDate = DateTime.Now;
                runService.SaveRunsFromPlainText(db, paragraph.ParagraphID, text, paragraph.UniqueID,
                    PlainTextParsePolicy.Lenient, warnings);
                written++;
            }
            db.SaveChanges();
            return written;
        }

        // Empty text, no text in its runs, and not a typed paragraph (a scene
        // break is an empty paragraph with a type, kept in ParagraphVersions).
        private bool IsEmptyNormalParagraph(Paragraph p, int chapterId, ParagraphRunService runService)
        {
            if (PlainTextRunBuilder.HasText(p.ParagraphText)) return false;
            if (runService.LoadRuns(db, p.ParagraphID).Any(r => PlainTextRunBuilder.HasText(r.RunText))) return false;
            return !db.ParagraphVersions.Any(v => v.ChapterID == chapterId && v.Pid == p.UniqueID);
        }

        private static string Cap(string s, int max)
        {
            return s != null && s.Length > max ? s.Substring(0, max) : s;
        }

        /// <summary>
        /// Moves files to uploads/imported/, adding a time stamp when a file of
        /// that name is already there. Returns the names it could not move.
        /// </summary>
        private static List<string> MoveToImportedFolder(string uploadsPath, List<FileInfo> files)
        {
            var failed = new List<string>();
            if (files.Count == 0) return failed;
            var importedDir = Path.Combine(uploadsPath, "imported");
            try
            {
                Directory.CreateDirectory(importedDir);
            }
            catch (Exception)
            {
                failed.AddRange(files.Select(f => f.Name));
                return failed;
            }

            foreach (var f in files)
            {
                try
                {
                    var dest = Path.Combine(importedDir, f.Name);
                    if (System.IO.File.Exists(dest))
                    {
                        dest = Path.Combine(importedDir, Path.GetFileNameWithoutExtension(f.Name)
                            + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + f.Extension);
                    }
                    System.IO.File.Move(f.FullName, dest);
                }
                catch (Exception)
                {
                    failed.Add(f.Name);
                }
            }
            return failed;
        }

        /// <summary>
        /// Finds book.xml in {projectFolder}/bookml/ or one level deeper
        /// (handles the case where the user zipped the containing folder).
        /// Returns null if no BookML package is present.
        /// </summary>
        private string FindBookXml(string projectFolderPath)
        {
            var bookmlDir  = Path.Combine(projectFolderPath, "bookml");
            var directPath = Path.Combine(bookmlDir, "book.xml");
            if (System.IO.File.Exists(directPath))
                return directPath;

            if (Directory.Exists(bookmlDir))
            {
                foreach (var subDir in Directory.GetDirectories(bookmlDir))
                {
                    var nested = Path.Combine(subDir, "book.xml");
                    if (System.IO.File.Exists(nested))
                        return nested;
                }
            }

            return null;
        }

        /// <summary>
        /// Extracts a BookML ZIP to {projectFolder}/bookml/.
        /// Returns an error message string on failure, null on success.
        /// </summary>
        private string UnpackBookmlZip(HttpPostedFileBase zipFile, string projectFolderPath)
        {
            var bookmlDir = Path.Combine(projectFolderPath, "bookml");

            // Wipe the existing bookml directory before extracting so stale files
            // from a previous ZIP (different folder structure) cannot be picked up.
            if (Directory.Exists(bookmlDir))
            {
                foreach (var file in Directory.GetFiles(bookmlDir, "*", SearchOption.AllDirectories))
                    System.IO.File.Delete(file);
                foreach (var dir in Directory.GetDirectories(bookmlDir).OrderByDescending(d => d.Length))
                    Directory.Delete(dir, recursive: true);
            }

            Directory.CreateDirectory(bookmlDir);
            var bookmlDirNorm = Path.GetFullPath(bookmlDir);

            try
            {
                using (var zip = new ZipArchive(zipFile.InputStream, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.Contains("..") || Path.IsPathRooted(entry.FullName))
                            return string.Format("ZIP rejected: entry \"{0}\" contains a path traversal sequence.", entry.FullName);

                        if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry

                        var destPath = Path.GetFullPath(
                            Path.Combine(bookmlDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));

                        if (!destPath.StartsWith(bookmlDirNorm, StringComparison.OrdinalIgnoreCase))
                            return string.Format("ZIP rejected: entry \"{0}\" would extract outside the target folder.", entry.FullName);

                        Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Failed to unpack ZIP: " + ex.Message;
            }

            // Record the original zip filename so the import log can display it
            var markerPath = Path.Combine(bookmlDir, ".zipname");
            System.IO.File.WriteAllText(markerPath, Path.GetFileName(zipFile.FileName));

            return null;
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
