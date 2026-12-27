# Starts the published program on a real Windows machine and checks that it opens, stays open,
# can be replaced on disk while running, and that a restart takes over.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'

$folder = Join-Path ([IO.Path]::GetTempPath()) "devicemacro-$([guid]::NewGuid())"
New-Item -ItemType Directory $folder | Out-Null
$app = Join-Path $folder 'DeviceMacro.exe'
Copy-Item $Exe $app
$env:DEVICEMACRO_HOME = Join-Path $folder 'home'

# An entry left by an older version, which the program must remove.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
New-ItemProperty $run -Name DeviceMacro -Value 'old' -Force | Out-Null

function Wait-Window($process) {
    for ($i = 0; $i -lt 60; $i++) {
        $process.Refresh()
        if ($process.HasExited) { throw "The program closed with code $($process.ExitCode). Log: $(Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw -ErrorAction Ignore)" }
        if ($process.MainWindowHandle -ne 0) { return }
        Start-Sleep -Milliseconds 500
    }
    throw 'No window after 30 seconds'
}

$first = Start-Process $app -PassThru
$second = $null
try {
    Wait-Window $first
    Start-Sleep 5
    $log = Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw
    Write-Host $log
    if ($log -match 'Crash') { throw 'The log shows a crash' }
    if ($log -notmatch 'not found') { throw 'Expected the program to report that no keyboard is connected' }

    if ((Get-Item $run).Property -contains 'DeviceMacro') { throw 'The old startup entry is still there' }

    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $area = [Windows.Forms.SystemInformation]::VirtualScreen
    $shot = [Drawing.Bitmap]::new($area.Width, $area.Height)
    [Drawing.Graphics]::FromImage($shot).CopyFromScreen(0, 0, 0, 0, $shot.Size)
    $shot.Save((Join-Path $PWD 'screenshot.png'))

    # What an update does: swap the file under the running program, then hand over.
    Move-Item $app "$app.old"
    Copy-Item $Exe $app
    $second = Start-Process $app -ArgumentList '--restarted' -PassThru
    Start-Sleep 2
    $first.Kill()
    Wait-Window $second
    Write-Host 'Opened, stayed open and handed over after an update.'
}
finally {
    foreach ($p in $first, $second) { if ($p -and -not $p.HasExited) { $p.Kill() } }
}
