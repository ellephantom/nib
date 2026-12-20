# Installs Nib for Windows into D:\Program Files\Nib (or the folder you give) and adds a Start menu shortcut.
# Run it again to update. Quit Nib from its tray icon first.
#   tool\install.ps1 [-Dir "D:\Program Files\Nib"]
param([string]$Dir = 'D:\Program Files\Nib')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

$running = Get-Process Nib -ErrorAction SilentlyContinue
if ($running) { throw "Nib is running (process $($running.Id -join ', ')). Quit it from its tray icon first, then run this again." }

Write-Host "Building Nib and copying it to $Dir ..."
$out = dotnet publish (Join-Path $root 'pc\Nib') -c Release -r win-x64 --self-contained false -o $Dir -p:DebugType=none -v q -nologo 2>&1
if ($LASTEXITCODE -ne 0) { $out | Select-String 'error'; throw 'The build failed, so nothing was installed.' }

$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Nib.lnk'
$shell = New-Object -ComObject WScript.Shell
$s = $shell.CreateShortcut($lnk)
$s.TargetPath = Join-Path $Dir 'Nib.exe'
$s.WorkingDirectory = $Dir
$s.IconLocation = (Join-Path $Dir 'Nib.exe') + ',0'
$s.Description = 'Use your iPad and Apple Pencil as a pen tablet'
$s.Save()

Write-Host "Installed to $Dir"
Write-Host "Start menu shortcut: $lnk"
Write-Host 'Start Nib from the Start menu (search "Nib"). It does not start with Windows.'
