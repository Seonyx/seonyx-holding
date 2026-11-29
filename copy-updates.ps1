# ============================================
# Overlay stylesheet editor page
#
# - New page: Book editor > project > Edit > "Overlay Styles" (also linked
#   from Generate EPUB). Edits the project's overlay-styles.css, the
#   stylesheet bundled into every EPUB, without needing FTP.
# - Live preview of real overlay paragraphs from the book, using the EPUB's
#   own page styles, with a night-mode page toggle.
# - Table of the overlay types used in the book, their CSS class names and
#   whether the stylesheet has a rule for each.
# - Save keeps the version it replaces (overlay-styles.previous.css), so one
#   step back is always possible ("Load previous save").
# No database changes.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Overlay stylesheet editor - copy to Mort" -ForegroundColor Cyan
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
        "Models\ViewModels\BookEditor\OverlayStylesViewModel.cs",
        "Views\BookProject\OverlayCss.cshtml"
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
        "Services\OverlayStyles.cs",
        "Services\EpubExporter.cs",
        "Views\BookProject\Edit.cshtml",
        "Views\Export\EpubConfig.cshtml",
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
    Write-Host "2. Book editor > Projects > Edit (a project with overlays, e.g. a Chilli" -ForegroundColor White
    Write-Host "   Racers copy) > Overlay Styles. Expect the stylesheet on the left, a" -ForegroundColor Gray
    Write-Host "   preview of real overlay paragraphs on the right, and the overlay types" -ForegroundColor Gray
    Write-Host "   table below (Hud -> .overlay-hud, Sponsored Alert ->" -ForegroundColor Gray
    Write-Host "   .overlay-sponsored-alert, each with a pid and 'Own rule? yes')." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Replace the .overlay-hud rule with:" -ForegroundColor White
    Write-Host "     .overlay-hud {" -ForegroundColor Gray
    Write-Host "         font-family: monospace;" -ForegroundColor Gray
    Write-Host "         background: #e6f4ea;" -ForegroundColor Gray
    Write-Host "         background: rgba(0, 160, 60, 0.12);" -ForegroundColor Gray
    Write-Host "         border-color: rgba(0, 160, 60, 0.35);" -ForegroundColor Gray
    Write-Host "         color: inherit;" -ForegroundColor Gray
    Write-Host "     }" -ForegroundColor Gray
    Write-Host "   The preview fades as you type and 'Unsaved changes' appears. Tick" -ForegroundColor Gray
    Write-Host "   Night mode page and check the text is still readable." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. Try to leave the page without saving: the browser asks first." -ForegroundColor White
    Write-Host "   Stay, press Save: green 'Overlay styles saved' message, the text is" -ForegroundColor Gray
    Write-Host "   still there, and a 'Load previous save' button has appeared." -ForegroundColor Gray
    Write-Host ""
    Write-Host "5. Generate EPUB for that project and open it in Calibre: the HUD" -ForegroundColor White
    Write-Host "   overlays are the faint green, not solid." -ForegroundColor Gray
    Write-Host ""
    Write-Host "6. Buttons: Load previous save (box shows the old stylesheet), Undo" -ForegroundColor White
    Write-Host "   unsaved changes (back to the saved one), Load default (the starter" -ForegroundColor Gray
    Write-Host "   stylesheet). None of them writes anything until Save." -ForegroundColor Gray
    Write-Host ""
    Write-Host "7. A project with no overlays: the page shows made-up examples of the" -ForegroundColor White
    Write-Host "   starter types and says so above the table." -ForegroundColor Gray
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
