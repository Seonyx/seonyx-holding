# ============================================
# Review ODT: overlays styled as in the EPUB (Colour / Black and white)
#
# - Export for Review now draws overlays from the project's overlay
#   stylesheet (Overlay Styles page): character style "Overlay" plus one
#   "Overlay-<type>" per type, inheriting from it. One span per overlay,
#   so its border is one box even with bold / italic inside.
# - Export page: "Review ODT overlays: Colour / Black and white". Black and
#   white drops fills and text colour, keeps fonts and borders; the file
#   ends -review-bw.odt.
# - Bold, italic and small caps now appear in all prose; no quote marks
#   round overlay text (Manuscript .md keeps its quotes).
#
# No database change.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Review ODT overlay styling - copy to Mort" -ForegroundColor Cyan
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
        "Services\OverlayCssToOdt.cs"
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
        "Controllers\ExportController.cs",
        "Services\ChapterReviewOdtExporter.cs",
        "Services\ManuscriptText.cs",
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
    Write-Host "Post-copy steps on Mort:" -ForegroundColor Yellow
    Write-Host "============================================" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "1. Seonyx.csproj changed: reload if asked. Build and run (F5)." -ForegroundColor White
    Write-Host ""
    Write-Host "2. Export page, Colour: Export for Review on a chapter with overlays." -ForegroundColor White
    Write-Host "   Open in LibreOffice. An overlay with bold / italic inside is ONE" -ForegroundColor Gray
    Write-Host "   continuous bordered stretch, with the EPUB's fills and colours." -ForegroundColor Gray
    Write-Host "   Bold / italic in ordinary prose show too; no quotes round overlays." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Pick Black and white, export again: file ends -review-bw.odt;" -ForegroundColor White
    Write-Host "   no fills, no coloured text; fonts and borders kept." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. LibreOffice Styles (F11) > Character Styles: 'Overlay' with one" -ForegroundColor White
    Write-Host "   child per type. Modify 'Overlay' (e.g. its font): every overlay" -ForegroundColor Gray
    Write-Host "   type without its own font follows." -ForegroundColor Gray
    Write-Host ""
    Write-Host "5. Mark some text with a new overlay type (e.g. 'Test Type') and" -ForegroundColor White
    Write-Host "   export: it looks exactly like the base 'Overlay'." -ForegroundColor Gray
    Write-Host ""
    Write-Host "6. EPUB, audiobook, BookML and Manuscript exports: unchanged." -ForegroundColor White
    Write-Host ""
    Write-Host "============================================" -ForegroundColor Red
    Write-Host "PRODUCTION - only after Mort passes and Claude has committed:" -ForegroundColor Red
    Write-Host "============================================" -ForegroundColor Red
    Write-Host "  No database change. Push main (git push origin main) to deploy." -ForegroundColor White
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
