# ============================================
# Book editor: insert, move, number and delete chapters
#
# - New Chapters page (editor footer "Chapters", project card "Chapters"):
#   insert a chapter before/after any chapter, move up/down/to a position,
#   rename, numbered/unnumbered (Prologue, Epilogue), delete (recoverable)
#   and restore. Numbers follow the order.
# - A chapter's id (CH05) never changes or gets reused; new paragraphs take
#   their chapter's id as their pid prefix.
# - Deleted chapters are hidden from the editor, search and every export;
#   draft history pages still show them.
# - BookML export follows book order; <chapternumber>0</chapternumber> now
#   imports as unnumbered; a package containing a deleted chapter restores
#   it (import log says so).
# - No "Chapter 0": unnumbered chapters show their title only (EPUB,
#   manuscript, ODT, Diff/Analysis/Export lists).
# - Draft Compare pages through chapters by chapter, not number.
#
# DATABASE CHANGE: Database\migrations\chapter-delete-unnumbered.sql
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Chapters page - copy to Mort" -ForegroundColor Cyan
    Write-Host "From: $src" -ForegroundColor Gray
    Write-Host "To:   $dst" -ForegroundColor Gray
    Write-Host ""

    if (-not (Test-Path $src)) {
        throw "ERROR: Cannot reach share at $src"
    }
    if (-not (Test-Path $dst)) {
        throw "ERROR: Destination not found at $dst"
    }

    # New files
    Write-Host "Copying new files..." -ForegroundColor Yellow
    $newFiles = @(
        "Controllers\ChapterController.cs",
        "Database\migrations\chapter-delete-unnumbered.sql",
        "Models\ViewModels\BookEditor\ChaptersViewModel.cs",
        "Services\ChapterService.cs",
        "Views\Chapter\Index.cshtml"
    )
    foreach ($f in $newFiles) {
        $destDir = Split-Path (Join-Path $dst $f) -Parent
        if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
        Copy-Item (Join-Path $src $f) (Join-Path $dst $f) -Force
        Write-Host "  NEW: $f" -ForegroundColor Green
    }

    # Modified files
    Write-Host ""
    Write-Host "Updating modified files..." -ForegroundColor Yellow
    $modifiedFiles = @(
        "App_Start\RouteConfig.cs",
        "Controllers\BookProjectController.cs",
        "Controllers\DraftController.cs",
        "Controllers\EditorController.cs",
        "Controllers\ExportController.cs",
        "Controllers\FileUploadController.cs",
        "Models\Chapter.cs",
        "Models\ViewModels\BookEditor\DraftDiffViewModel.cs",
        "Services\AudiobookPackageBuilder.cs",
        "Services\BlankBookStarter.cs",
        "Services\BookFileParser.cs",
        "Services\BookmlExporter.cs",
        "Services\BookmlImporter.cs",
        "Services\ChapterReviewOdtExporter.cs",
        "Services\EpubExporter.cs",
        "Views\BookProject\Index.cshtml",
        "Views\Draft\Analysis.cshtml",
        "Views\Draft\Diff.cshtml",
        "Views\Editor\Index.cshtml",
        "Views\Export\Index.cshtml",
        "Seonyx.csproj"
    )
    foreach ($f in $modifiedFiles) {
        $destDir = Split-Path (Join-Path $dst $f) -Parent
        if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
        Copy-Item (Join-Path $src $f) (Join-Path $dst $f) -Force
        Write-Host "  UPD: $f" -ForegroundColor Cyan
    }

    Write-Host ""
    Write-Host "============================================" -ForegroundColor Yellow
    Write-Host "Post-copy steps on Mort (local database only):" -ForegroundColor Yellow
    Write-Host "============================================" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "1. SSMS, local Seonyx database: open and run" -ForegroundColor White
    Write-Host "   $dst\Database\migrations\chapter-delete-unnumbered.sql" -ForegroundColor Gray
    Write-Host "   Read the Messages tab (steps 1-6) and the Results tab: it lists any" -ForegroundColor Gray
    Write-Host "   ids it assigned and any pid-prefix clashes. If it says STOPPED" -ForegroundColor Gray
    Write-Host "   (duplicate chapter ids), nothing changed: paste the Results to Claude." -ForegroundColor Gray
    Write-Host "   Run it a second time: every step says already done / none." -ForegroundColor Gray
    Write-Host "   A chapter that had no id (older text-file imports) now has one:" -ForegroundColor Gray
    Write-Host "   SELECT ChapterID, ChapterNumber, BookmlChapterId FROM Chapters" -ForegroundColor Gray
    Write-Host ""
    Write-Host "2. Seonyx.csproj changed: reload if asked. Build and run (F5)." -ForegroundColor White
    Write-Host ""
    Write-Host "3. 'Hello' > editor > Chapters. Insert Before chapter 1, untick" -ForegroundColor White
    Write-Host "   'numbered', title Prologue. Insert After chapter 1 (numbered)." -ForegroundColor Gray
    Write-Host "   Numbers read 1, 2, 3; Prologue shows 'unnumbered'." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. Up / Down / Move to: the editor's chapter dropdown and an EPUB" -ForegroundColor White
    Write-Host "   export follow the new order and numbers." -ForegroundColor Gray
    Write-Host ""
    Write-Host "5. Delete a chapter: gone from the editor, search, EPUB and Manuscript" -ForegroundColor White
    Write-Host "   export; the rest renumber. Restore it: back at the end with its" -ForegroundColor Gray
    Write-Host "   text. On a one-chapter book, Delete is refused." -ForegroundColor Gray
    Write-Host ""
    Write-Host "6. Prologue in exports: no number in the EPUB contents list or" -ForegroundColor White
    Write-Host "   heading, nor in the audiobook package file names / CHAPTER_TITLE;" -ForegroundColor Gray
    Write-Host "   Manuscript Only names it prologue.md with '# Prologue'." -ForegroundColor Gray
    Write-Host ""
    Write-Host "7. Export BookML, import into a new project: same order, numbers and" -ForegroundColor White
    Write-Host "   unnumbered Prologue. Import it into 'Hello' again: no duplicates." -ForegroundColor Gray
    Write-Host ""
    Write-Host "8. Compare Drafts on a book with two drafts: Prev / Next and the" -ForegroundColor White
    Write-Host "   chapter list step through the chapters correctly." -ForegroundColor Gray
    Write-Host ""
    Write-Host "9. Files page: importing ch02_x.md still adds to the chapter now" -ForegroundColor White
    Write-Host "   numbered 2." -ForegroundColor Gray
    Write-Host ""
    Write-Host "============================================" -ForegroundColor Red
    Write-Host "PRODUCTION - in this order, only after Mort passes:" -ForegroundColor Red
    Write-Host "============================================" -ForegroundColor Red
    Write-Host "  a. BACK UP the production database first (hosting control panel" -ForegroundColor White
    Write-Host "     backup, or SSMS Tasks > Back Up / Generate Scripts with data)." -ForegroundColor Gray
    Write-Host "  b. Run chapter-delete-unnumbered.sql against production in SSMS." -ForegroundColor White
    Write-Host "     Check the Messages / Results as on Mort. If it says STOPPED," -ForegroundColor Gray
    Write-Host "     do not push: paste the Results to Claude." -ForegroundColor Gray
    Write-Host "  c. Then push main (git push origin main) to deploy." -ForegroundColor White
    Write-Host "     The new code needs Chapters.DeletedDate: pushing before (b)" -ForegroundColor Gray
    Write-Host "     breaks the book editor on the live site." -ForegroundColor Gray
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
