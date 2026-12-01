# ============================================
# Chapters page fix: Restore puts a deleted chapter back where it was
#
# - Restore now returns a chapter to the position it had when it was
#   deleted (or the end, if the book is now shorter), instead of always
#   the end. The message says which position.
#
# Follows the Chapters page change (commit 45f70a5), deployed and migrated
# on production 2026-12-01. No database change in this fix.
# Run in PowerShell from any directory
# ============================================

$src = "\\192.168.69.75\seonyx-holding"
$dst = "C:\Users\Steve\Nextcloud\Work\VITALIS\Seonyx\NEW_SITE_FEB26"
$log = "$env:USERPROFILE\Desktop\copy-updates-log.txt"

Start-Transcript -Path $log -Force | Out-Null
Write-Host "Log: $log"

try {

    Write-Host "Chapters page: restore position - copy to Mort" -ForegroundColor Cyan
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
    if ($newFiles.Count -eq 0) { Write-Host "  (none)" -ForegroundColor Gray }

    # Modified files
    Write-Host ""
    Write-Host "Updating modified files..." -ForegroundColor Yellow
    $modifiedFiles = @(
        "Controllers\ChapterController.cs",
        "Services\ChapterService.cs",
        "Views\Chapter\Index.cshtml"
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
    Write-Host "1. Build and run (F5). No database change." -ForegroundColor White
    Write-Host ""
    Write-Host "2. 'Hello' > Chapters. Delete the chapter at position 3." -ForegroundColor White
    Write-Host "   Restore it: the message says 'restored at position 3' and it is" -ForegroundColor Gray
    Write-Host "   back at 3, with the numbers around it renumbered." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Delete the last chapter, then delete one more, so the book is" -ForegroundColor White
    Write-Host "   shorter. Restore the first one you deleted: it goes at the end." -ForegroundColor Gray
    Write-Host "   Restore the other: back at its old position." -ForegroundColor Gray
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
