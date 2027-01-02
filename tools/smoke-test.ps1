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

# The MIDI and sound functions of Windows, from the finished program. One WAV file is read directly,
# and a copy with another ending goes through the decoders of Windows.
$rate = 48000
$tone = [byte[]]::new($rate * 2)
$wav = Join-Path $folder 'tone.wav'
$out = [IO.BinaryWriter]::new([IO.File]::Create($wav))
$out.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $out.Write([int](36 + $tone.Length)); $out.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
$out.Write([int]16); $out.Write([int16]1); $out.Write([int16]1); $out.Write([int]$rate); $out.Write([int]($rate * 2)); $out.Write([int16]2); $out.Write([int16]16)
$out.Write([Text.Encoding]::ASCII.GetBytes('data')); $out.Write([int]$tone.Length); $out.Write($tone)
$out.Close()
$other = Join-Path $folder 'tone.wave'
Copy-Item $wav $other
# The speech library must write no statistics for Microsoft. Windows records here everything that it writes.
$trace = Join-Path $folder 'statistics.etl'
logman start DeviceMacroStatistics -p '{3a26b1ff-7484-7484-7484-15261f42614d}' 0xffffffffffffffff 0xff -o $trace -ets | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The recording of statistics did not start' }
foreach ($sound in $wav, $other) {
    $check = Start-Process $app -ArgumentList '--check', "`"$sound`"" -PassThru -Wait
    if ($check.ExitCode -ne 0) { throw "MIDI or sound check failed for ${sound}: $(Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw -ErrorAction Ignore)" }
}
logman stop DeviceMacroStatistics -ets | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The recording of statistics did not stop' }
$written = @(Get-WinEvent -Path $trace -Oldest -ErrorAction Ignore | Where-Object { $_.ProviderId -eq '3a26b1ff-7484-7484-7484-15261f42614d' })
Write-Host "Statistics written by the speech library: $($written.Count)"
if ($written.Count -gt 0) { throw "The speech library wrote statistics: $($written | Select-Object -First 5 | ForEach-Object { $_.ToXml() })" }
$checked = Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw
if ($checked -notmatch 'samples 48000') { throw 'The sound was not read in full' }
if ($checked -notmatch 'sound formats work') { throw 'The sound formats were not tried' }
if ($checked -notmatch 'video works') { throw 'The video functions were not tried' }
if ($checked -notmatch 'speech library works') { throw 'The speech library was not tried' }
if ($checked -notmatch 'barcode library works') { throw 'The barcode library was not tried' }
if ($checked -notmatch 'game controller (works|has no driver)') { throw "The game controller library was not tried: $checked" }
if ($checked -notmatch 'screen, clipboard and files work') { throw "The screen, clipboard or files did not work: $checked" }
# This machine has a Visual C++ runtime of its own. The program must bring one too, for computers that have none.
foreach ($dll in 'msvcp140', 'msvcp140_1', 'vcruntime140', 'vcruntime140_1') {
    if ($checked -notmatch "loaded .*\\\.net\\DeviceMacro\\.*\\$dll\.dll") { throw "$dll.dll did not come from the program itself: $checked" }
}

# The path of the mouse that the Macro Recorder can draw over the screen.
$overlay = Start-Process $app -ArgumentList '--check-overlay' -PassThru
if (-not $overlay.WaitForExit(60000)) { $overlay.Kill(); throw 'The mouse path check did not end' }
$checked = Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw
if ($checked -notmatch 'mouse path works') { throw "The mouse path did not work: $checked" }
if ($checked -notmatch 'window in sight works') { throw "The window that stays in sight did not work: $checked" }
if ($checked -notmatch 'MacroPad works') { throw "The floating buttons of MacroPad did not work: $checked" }

# A macro made into a program of its own. It must play and end by itself, and leave the settings alone.
$source = Join-Path $folder 'from.txt'
$target = Join-Path $folder 'copied.txt'
$macro = Join-Path $folder 'My macro.exe'
Set-Content $source 'copied by a compiled macro'
$make = Start-Process $app -ArgumentList '--check-compile', "`"$macro`"", "`"$source`"", "`"$target`"" -PassThru -Wait
if ($make.ExitCode -ne 0) { throw "The macro was not made into a program: $(Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw)" }
Write-Host "Compiled macro: $((Get-Item $macro).Length) bytes, DeviceMacro: $((Get-Item $app).Length) bytes"
$own = Join-Path ([IO.Path]::GetTempPath()) 'DeviceMacro'
$played = Start-Process $macro -PassThru
if (-not $played.WaitForExit(60000)) { $played.Kill(); throw 'The compiled macro did not end' }
if ($played.ExitCode -ne 0 -or -not (Test-Path $target)) { throw "The compiled macro did not play: $(Get-Content "$own/exe-log.txt" -Raw -ErrorAction Ignore)" }
if (Test-Path "$env:DEVICEMACRO_HOME/settings.json") { throw 'The compiled macro changed the settings' }
if (Get-ChildItem $own -Directory -ErrorAction Ignore) { throw 'The compiled macro left files behind' }
Write-Host 'A compiled macro played and ended.'

function Wait-Window($process) {
    for ($i = 0; $i -lt 60; $i++) {
        $process.Refresh()
        if ($process.HasExited) { throw "The program closed with code $($process.ExitCode). Log: $(Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw -ErrorAction Ignore)" }
        if ($process.MainWindowHandle -ne 0) { return }
        Start-Sleep -Milliseconds 500
    }
    throw 'No window after 30 seconds'
}

# Opened the way Windows does it, with a macro that must play then.
Set-Content "$env:DEVICEMACRO_HOME/settings.json" '{"Macros":[{"Id":"s","Name":"Start check","Steps":[{"Kind":"Wait","Ms":10}]}],"StartMacro":"s"}'
$first = Start-Process $app -ArgumentList '--with-windows' -PassThru
$second = $null
try {
    Wait-Window $first
    Start-Sleep 5
    $log = Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw
    Write-Host $log
    if ($log -match 'Crash') { throw 'The log shows a crash' }
    if ($log -notmatch 'Playing "Start check"') { throw 'The macro for the start of Windows did not play' }
    if ($log -notmatch 'not found') { throw 'Expected the program to report that no device is connected' }

    # The open window gives something to listen to.
    $listen = Start-Process $app -ArgumentList '--check', "`"$wav`"" -PassThru -Wait
    Write-Host (Get-Content "$env:DEVICEMACRO_HOME/log.txt" -Raw)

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
    if (@(Select-String 'Playing "Start check"' "$env:DEVICEMACRO_HOME/log.txt").Count -ne 1) { throw 'The macro for the start of Windows played again after the update' }
    Write-Host 'Opened, stayed open and handed over after an update.'
}
finally {
    foreach ($p in $first, $second) { if ($p -and -not $p.HasExited) { $p.Kill() } }
}
