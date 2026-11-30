# ============================================
# Book editor: start a book from a blank page
#
# - Create Project now asks how to start: Blank page (Draft 1, Chapter 1,
#   one empty paragraph, opens in the editor) or Import a draft (goes to
#   the Files page). Author can be entered on the Create page.
# - Projects with no text get a "Start Writing" button (project card and
#   Files page).
# - Editor: Add Chapter (appends after the last) and Rename Chapter. The
#   only paragraph in a chapter can no longer be deleted.
# - BookML re-import of a project that had no draft record no longer fails
#   (empty draft author was rejected); import errors now name the entity
#   and field when the database rejects something.
# - Text-file import: a file of ordinary prose (no paragraph IDs) is added
#   as new text instead of deleting the matching chapter; a file with IDs
#   that match none of a chapter's paragraphs is skipped; imported files
#   move to uploads/imported so they are not imported twice.
# - Also included (from before): BookML import keeps a space that sits
#   alone between two formatted pieces.
# No database changes.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Blank-page books - copy to Mort" -ForegroundColor Cyan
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
        "Services\BlankBookStarter.cs",
        "Services\ImportErrorText.cs"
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
        "Controllers\BookProjectController.cs",
        "Controllers\EditorController.cs",
        "Controllers\FileUploadController.cs",
        "Models\Draft.cs",
        "Models\ViewModels\BookEditor\BookProjectViewModel.cs",
        "Models\ViewModels\BookEditor\FileUploadViewModel.cs",
        "Services\BookFileParser.cs",
        "Services\BookmlExporter.cs",
        "Services\BookmlImporter.cs",
        "Services\InlineXmlRunConverter.cs",
        "Views\BookProject\Create.cshtml",
        "Views\BookProject\Index.cshtml",
        "Views\FileUpload\Index.cshtml",
        "Views\Editor\Index.cshtml",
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
    Write-Host "Post-copy steps (Mort only - nothing here touches production):" -ForegroundColor Yellow
    Write-Host "============================================" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "1. No DB changes. Seonyx.csproj changed: if Visual Studio asks, reload" -ForegroundColor White
    Write-Host "   the project. Build and run (F5)." -ForegroundColor Gray
    Write-Host ""
    Write-Host "2. Book Editor > Create New Project: name 'Hello', author Steve, leave" -ForegroundColor White
    Write-Host "   Blank page selected. The editor opens on Ch 1. Type 'Hello world - the" -ForegroundColor Gray
    Write-Host "   end', Save, reload: still there. Manage Drafts shows Draft 1 in progress." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Add Chapter (bottom bar), title 'The end': opens on its empty paragraph." -ForegroundColor White
    Write-Host "   Rename Chapter works; the chapter dropdown lists both chapters." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. Delete on the only paragraph of a chapter: refused with a message." -ForegroundColor White
    Write-Host ""
    Write-Host "5. In 'Hello', make a bold word, a space and an italic word side by side." -ForegroundColor White
    Write-Host "   Export > BookML package. Create a new project with 'Import a draft'," -ForegroundColor Gray
    Write-Host "   upload that zip, Import BookML Package: succeeds, and the bold/italic" -ForegroundColor Gray
    Write-Host "   words still have their space between them." -ForegroundColor Gray
    Write-Host ""
    Write-Host "6. Export the test project whose re-import failed earlier and import it" -ForegroundColor White
    Write-Host "   again into a new project: succeeds now. If anything else fails, the" -ForegroundColor Gray
    Write-Host "   import log names the entity and field (e.g. Draft.Author: ...)." -ForegroundColor Gray
    Write-Host ""
    Write-Host "7. A project with no text (e.g. one of the earlier test projects) shows" -ForegroundColor White
    Write-Host "   Start Writing on its card and on its Files page." -ForegroundColor Gray
    Write-Host ""
    Write-Host "8. Text import into 'Hello' (Files page). Type some text in chapter 2" -ForegroundColor White
    Write-Host "   and Save. Make ch02_more.md with two prose paragraphs separated by a" -ForegroundColor Gray
    Write-Host "   blank line, upload it, Import: chapter 2 keeps your text and the two" -ForegroundColor Gray
    Write-Host "   paragraphs follow it. The file is gone from the uploaded list (moved" -ForegroundColor Gray
    Write-Host "   to uploads\imported), so it cannot be imported a second time." -ForegroundColor Gray
    Write-Host ""
    Write-Host "9. Upload ch03_new.md (prose, one paragraph per line, no blank lines)," -ForegroundColor White
    Write-Host "   Import: a new chapter 3 appears after chapter 2, one paragraph per line." -ForegroundColor Gray
    Write-Host "   Add Chapter then importing ch04_x.md fills its empty first paragraph" -ForegroundColor Gray
    Write-Host "   rather than leaving a blank one in front." -ForegroundColor Gray
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
