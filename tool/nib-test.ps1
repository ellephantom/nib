# Drives a test copy of the Nib tray app (started with --test-driver).
#   nib-test.ps1 start                 build and start a test copy (fails if Nib is already running)
#   nib-test.ps1 status                link status, timing and last Pencil values as JSON
#   nib-test.ps1 screenshot [PATH]     PNG of the live view (default test-output\live.png)
#   nib-test.ps1 inject on|off         let the test copy move the real Windows pen (off by default)
#   nib-test.ps1 e2e [DIR]             end-to-end pen test in a small window on the main monitor (default test-output)
#   nib-test.ps1 keys [DIR]            squeeze/double-tap shortcut test in a small focused window (default test-output)
#   nib-test.ps1 stop                  quit the test copy
param([Parameter(Position = 0)][string]$Command = 'status', [Parameter(Position = 1)][string]$Arg)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$info = Join-Path $env:LOCALAPPDATA 'Nib\test-driver.json'

function Send-NibCommand([string]$line) {
    $j = Get-Content $info -Raw | ConvertFrom-Json
    $c = [Net.Sockets.TcpClient]::new('127.0.0.1', [int]$j.port)
    try {
        $s = $c.GetStream()
        $w = [IO.StreamWriter]::new($s); $w.AutoFlush = $true
        $w.WriteLine("$($j.token) $line")
        [IO.StreamReader]::new($s).ReadLine()
    } finally { $c.Close() }
}

switch ($Command) {
    'start' {
        # If your own Nib is running, the test copy builds into its own folder and runs offline (no iPad link),
        # so it never touches your copy or fights it for the iPad.
        $offline = [bool](Get-Process Nib -ErrorAction SilentlyContinue)
        $outDir = if ($offline) { Join-Path $root 'pc\Nib\bin\TestCopy' } else { Join-Path $root 'pc\Nib\bin\Debug\net10.0-windows' }
        $buildArgs = @((Join-Path $root 'pc\Nib'), '-v', 'q', '-nologo')
        if ($offline) { $buildArgs += @('-o', $outDir) }
        $out = dotnet build @buildArgs 2>&1
        if ($LASTEXITCODE -ne 0) { $out | Select-String 'error' ; throw 'build failed' }
        if (Test-Path $info) { Remove-Item $info }
        $exe = Join-Path $outDir 'Nib.exe'
        $runArgs = if ($offline) { '--test-driver --offline' } else { '--test-driver' }
        if ($offline) { 'your own Nib is running, so the test copy runs offline (no iPad link)' }
        $p = Start-Process $exe -ArgumentList $runArgs -PassThru
        for ($i = 0; $i -lt 50 -and -not (Test-Path $info); $i++) {
            Start-Sleep -Milliseconds 100
            if ($p.HasExited) { throw "Nib exited with code $($p.ExitCode) (3 = another copy is already running)" }
        }
        "started test copy, pid $($p.Id)"
    }
    'stop' {
        $j = Get-Content $info -Raw | ConvertFrom-Json
        Send-NibCommand 'quit'
        Start-Sleep -Milliseconds 500
        if (Get-Process -Id $j.pid -ErrorAction SilentlyContinue) { Stop-Process -Id $j.pid }
        "stopped pid $($j.pid)"
    }
    'screenshot' {
        if (-not $Arg) { $Arg = Join-Path $root 'test-output\live.png' }
        New-Item -ItemType Directory -Force (Split-Path $Arg) | Out-Null
        Send-NibCommand "screenshot $([IO.Path]::GetFullPath($Arg))"
    }
    { $_ -in 'e2e', 'keys' } {
        if (-not $Arg) { $Arg = Join-Path $root 'test-output' }
        Send-NibCommand "$Command $([IO.Path]::GetFullPath($Arg))"
    }
    default { Send-NibCommand "$Command $Arg".Trim() }
}
