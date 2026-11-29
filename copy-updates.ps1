# ============================================
# Editor: an overlay is drawn as ONE bubble
#
# - An overlay covering bold, plain and italic text used to show as a
#   separate bubble per piece (plus an empty bubble for a lone space).
#   Only the first and last pieces now get the rounded ends.
# - "Mark as overlay" skips spaces and line breaks at either end of the
#   selection, so a drag starting on a space no longer pulls it in.
# - Line break inside an overlay: kept in the overlay when saved (it used
#   to be dropped, splitting the overlay in two in BookML export), drawn
#   as part of the same bubble; EPUB keeps it inside one span; audiobook
#   (Include overlays) uses one pause pair for the whole overlay.
# - Enter now breaks the line at the cursor (it used to put the break at
#   the start of the word/run), and Shift+Enter now inserts a real line
#   break (it used to type a hidden newline character).
# No database changes.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Overlay bubbles - copy to Mort" -ForegroundColor Cyan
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
    $newFiles = @()
    foreach ($f in $newFiles) {
        $destDir = Split-Path (Join-Path $dst $f) -Parent
        if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
        Copy-Item (Join-Path $src $f) (Join-Path $dst $f) -Force
        Write-Host "  NEW: $f" -ForegroundColor Green
    }
    Write-Host "  (none)" -ForegroundColor Gray

    # Modified files
    Write-Host ""
    Write-Host "Updating modified files..." -ForegroundColor Yellow
    $modifiedFiles = @(
        "Scripts\rich-text-editor.js",
        "Scripts\rich-text-dialogs.js",
        "Content\css\book-editor.css",
        "Services\RunsToXhtml.cs",
        "Services\AudiobookPackageBuilder.cs"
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
    Write-Host "1. No DB changes. Build and run (F5). In the editor press Ctrl+F5 once" -ForegroundColor White
    Write-Host "   so the browser picks up the new script and stylesheet." -ForegroundColor Gray
    Write-Host ""
    Write-Host "2. Your case: in a scratch project, find a paragraph with bold and italic" -ForegroundColor White
    Write-Host "   (or make one: 'He saw SPONSORED ALERT: Stay hydrated now. Then...' with" -ForegroundColor Gray
    Write-Host "   SPONSORED ALERT: bold and Stay hydrated now. italic). Drag from the" -ForegroundColor Gray
    Write-Host "   space BEFORE the bold word to the end of the italic, right-click >" -ForegroundColor Gray
    Write-Host "   Mark as overlay. Expect ONE bubble round the whole thing, no empty" -ForegroundColor Gray
    Write-Host "   bubble for the space, bold and italic still showing inside it." -ForegroundColor Gray
    Write-Host "   Save, reload: still one bubble." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Line break: click inside that overlay, press Shift+Enter, type a word." -ForegroundColor White
    Write-Host "   The line breaks at the cursor, the new word is inside the bubble, and" -ForegroundColor Gray
    Write-Host "   the bubble carries on across the break (no rounded end either side of" -ForegroundColor Gray
    Write-Host "   it). Try plain Enter too. Save, reload: unchanged." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. Enter in ordinary text: click in the middle of a normal word, press" -ForegroundColor White
    Write-Host "   Enter, type a letter. The break is at the cursor and the rest of the" -ForegroundColor Gray
    Write-Host "   line is still there. Undo with Backspace twice and save." -ForegroundColor Gray
    Write-Host ""
    Write-Host "5. BookML export of the scratch project: open the zip, find that paragraph" -ForegroundColor White
    Write-Host "   in the chapter XML. ONE <overlay type=...> containing <strong>, <emph>" -ForegroundColor Gray
    Write-Host "   and <linebreak/>." -ForegroundColor Gray
    Write-Host ""
    Write-Host "6. EPUB export in Calibre: the overlay is one box, line break inside it." -ForegroundColor White
    Write-Host ""
    Write-Host "7. Audiobook with 'Include overlays' ticked: the overlay lines sit between" -ForegroundColor White
    Write-Host "   ONE pair of '## PAUSE' lines." -ForegroundColor Gray
    Write-Host ""
    Write-Host "8. Regression: Bold/Italic (toolbar and Ctrl+B/I), Remove overlay on part" -ForegroundColor White
    Write-Host "   of an overlay (the rest keeps rounded ends), two different overlay" -ForegroundColor Gray
    Write-Host "   types next to each other (two bubbles). Firefox as well as Chrome." -ForegroundColor Gray
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
