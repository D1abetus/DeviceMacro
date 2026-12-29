# Installs the finished setup program on a real Windows machine and checks the Start menu, the list of
# installed apps, installing over a running program, and uninstalling.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'

$env:DEVICEMACRO_HOME = Join-Path ([IO.Path]::GetTempPath()) "devicemacro-$([guid]::NewGuid())"
$folder = Join-Path $env:LOCALAPPDATA 'Programs\DeviceMacro'
$app = Join-Path $folder 'DeviceMacro.exe'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'DeviceMacro.lnk'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\DeviceMacro_is1'

function Assert($ok, $text) { if (-not $ok) { throw "Failed: $text" }; Write-Host "OK: $text" }
function Run($exe) {
    $log = Join-Path ([IO.Path]::GetTempPath()) "inno-$([guid]::NewGuid()).txt"
    $p = Start-Process $exe -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$log" -PassThru
    if (-not $p.WaitForExit(120000)) { $p.Kill(); Get-Content $log | Write-Host; throw "$exe did not finish" }
    if ($p.ExitCode -ne 0) { Get-Content $log | Write-Host; throw "$exe ended with code $($p.ExitCode)" }
}
function Open-App {
    $p = Start-Process $link -PassThru
    for ($i = 0; $i -lt 60; $i++) {
        $p.Refresh()
        if ($p.HasExited) { throw "The program closed with code $($p.ExitCode)" }
        if ($p.MainWindowHandle -ne 0) { Start-Sleep 3; return $p }
        Start-Sleep -Milliseconds 500
    }
    throw 'No window after 30 seconds'
}

Run $Setup
Assert (Test-Path $app) 'the program is in the folder of the user'
Assert (Test-Path $link) 'the Start menu has DeviceMacro'
$entry = Get-ItemProperty $key
Assert ($entry.DisplayName -eq 'DeviceMacro' -and $entry.DisplayVersion -eq $Version) 'the list of installed apps has the name and version'

# After an update from inside the program, the list must show the version that runs.
Set-ItemProperty $key DisplayVersion '0.0.1'
$p = Open-App
Assert ((Get-ItemProperty $key).DisplayVersion -eq $Version) 'the program corrects its version in the list'

# The entry that the program makes when it is chosen to open with Windows.
$start = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $start)) { New-Item $start -Force | Out-Null }
$opens = "`"$app`" --with-windows"
Set-ItemProperty $start DeviceMacro $opens

Run $Setup
Assert $p.HasExited 'installing again closes the running program'
Assert ($p.ExitCode -eq 0) 'it closed normally'

$p = Open-App
Assert ((Get-ItemProperty $start).DeviceMacro -eq $opens) 'opening with Windows is kept when installing again and when the program starts'
Set-Content "$app.old" 'left by an update'
Run (Join-Path $folder 'unins000.exe')
# The uninstaller hands over to a copy of itself, so it can still be finishing.
for ($i = 0; $i -lt 60 -and ((Test-Path $folder) -or (Test-Path $key)); $i++) { Start-Sleep -Milliseconds 500 }
Assert $p.HasExited 'uninstalling closes the running program'
Assert (-not (Test-Path $folder)) 'the folder is gone'
Assert (-not (Test-Path $link)) 'the Start menu entry is gone'
Assert (-not (Test-Path $key)) 'the entry in installed apps is gone'
Assert ((Get-Item $start).Property -notcontains 'DeviceMacro') 'it does not open with Windows any more'
Assert (Test-Path $env:DEVICEMACRO_HOME) 'settings are kept'
