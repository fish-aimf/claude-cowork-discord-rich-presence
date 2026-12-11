$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

$src = Join-Path $root 'src\ClaudeCoworkRPC.cs'
$obj = Join-Path $root 'obj'
$out = Join-Path $root 'release'
New-Item -ItemType Directory -Force $obj, $out | Out-Null

$common = @('/nologo', '/target:winexe', '/optimize+', '/debug-', '/platform:anycpu', '/warn:4',
            '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll')

& $csc @common "/out:$obj\stage1.exe" $src
if ($LASTEXITCODE -ne 0) { throw 'Compile failed' }
$p = Start-Process -FilePath "$obj\stage1.exe" -ArgumentList '--export-icon', "`"$obj\app.ico`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw 'Icon export failed' }

& $csc @common "/win32icon:$obj\app.ico" "/out:$out\ClaudeCoworkRPC.exe" $src
if ($LASTEXITCODE -ne 0) { throw 'Compile failed' }

Remove-Item "$obj\stage1.exe" -ErrorAction SilentlyContinue
Write-Host ("Built {0} ({1:N0} KB)" -f "$out\ClaudeCoworkRPC.exe", ((Get-Item "$out\ClaudeCoworkRPC.exe").Length / 1KB))
