# ============================================
# Audiobook package: overlay text is never dropped
#
# - The export option "Include overlays" is now "Pause around overlays".
#   Ticked: unchanged (overlay on its own line between ## PAUSE lines).
#   Unticked: the overlay text is still there, on its own line, with no
#   ## PAUSE lines - plain text any TTS system can read. Before, unticked
#   cut the overlay text out.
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

    Write-Host "Audiobook overlay text - copy to Mort" -ForegroundColor Cyan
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
        "Models\ViewModels\BookEditor\AudiobookConfigViewModel.cs",
        "Services\AudiobookPackageBuilder.cs",
        "Views\Export\AudiobookConfig.cshtml"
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
    Write-Host "2. Export > Audiobook package for the book with the AguaPure alert," -ForegroundColor White
    Write-Host "   'Pause around overlays' UNticked. The paragraph is three lines:" -ForegroundColor Gray
    Write-Host "   prose / SPONSORED ALERT... / prose, and no ## PAUSE anywhere." -ForegroundColor Gray
    Write-Host ""
    Write-Host "3. Same export with 'Pause around overlays' ticked: as before, the" -ForegroundColor White
    Write-Host "   alert line has a ## PAUSE line before and after it." -ForegroundColor Gray
    Write-Host "   README.txt (OVERLAYS) describes whichever you chose." -ForegroundColor Gray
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
