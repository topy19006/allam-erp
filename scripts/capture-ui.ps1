# Starts the desktop app on a Windows runner, waits for the first window, captures the screen
# and stops the app. Used by .github/workflows/ui-screenshots.yml to prove the app opens.
param(
    [string]$ExePath = "publish\AllamERP.exe",
    [string]$OutFile = "ui-login.png",
    [int]$WaitSeconds = 15
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ExePath)) { throw "executable not found: $ExePath" }

$process = Start-Process -FilePath $ExePath -PassThru
try {
    Start-Sleep -Seconds $WaitSeconds

    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing

    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path (Get-Location) $OutFile), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()

    Write-Host "captured $OutFile ($($bounds.Width)x$($bounds.Height))"
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
}
