# ============================================
# Manuscript exports: overlay text no longer missing
#
# - Export > Manuscript Only (.md) and the chapter review ODT used the old
#   plain-text copy of each paragraph, which leaves overlay text out. Both
#   now build each paragraph from its formatting, so nothing is dropped.
# - Overlay text is wrapped in single quotes unless quotes already
#   enclose it (inside the overlay or in the prose either side).
# - Manuscript .md: bold/italic always written as **x** / *x* (before, only
#   paragraphs never saved in the editor had them); line breaks kept.
# - Review ODT: plain text, no ** markers; line breaks kept.
# No database changes.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Manuscript export fix - copy to Mort" -ForegroundColor Cyan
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
        "Services\ManuscriptText.cs"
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
    Write-Host "2. Export > Manuscript Only > Download ZIP for a project with overlays" -ForegroundColor White
    Write-Host "   (e.g. a Chilli Racers copy). Open ch01. CH01-P0060 now reads:" -ForegroundColor Gray
    Write-Host "     ...his vision. '**SPONSORED ALERT:** *Stay hydrated ... gels.*' A cheerful..." -ForegroundColor Gray
    Write-Host "   Every overlay's text is present, in single quotes." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. An overlay that quotes in the text already surround gets no" -ForegroundColor White
    Write-Host "   extra quotes. An overlay with a line break keeps the break." -ForegroundColor Gray
    Write-Host ""
    Write-Host "4. Chapter review ODT for ch01 (Export page, per-chapter review): the" -ForegroundColor White
    Write-Host "   same sentence is there in quotes, no asterisks." -ForegroundColor Gray
    Write-Host ""
    Write-Host "5. Regression: a chapter with no overlays exports as before, apart from" -ForegroundColor White
    Write-Host "   bold/italic now marked with * consistently in the .md files." -ForegroundColor Gray
    Write-Host ""
    Write-Host "Copy complete!" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "FAILED: $_" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
}
