# Opens the real Pigeon.exe without an ID, so it has nothing to connect with, and checks that it behaves.
# It uses the usual data folder, so it stops if this account already has one.
param($exe)
$ErrorActionPreference = 'Stop'
$new = "$env:LOCALAPPDATA\Pigeon"; $old = "$env:LOCALAPPDATA\Jug"
if ((Test-Path $new) -or (Test-Path $old)) { throw 'This account already has a data folder, so nothing was opened.' }
$bad = 0
function Check($name, $ok) { if ($ok) { "ok    $name" } else { "::error::FAIL $name"; $script:bad++ } }
function Until($test) { for ($i = 0; $i -lt 75; $i++) { if (& $test) { return $true }; Start-Sleep -Milliseconds 200 }; $false }
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, int m, IntPtr a, IntPtr b); }'
$exe = (Resolve-Path $exe).Path

# The app's first name was Jug. While that's running, its folder must be left alone.
[void](New-Item -ItemType Directory $old); Set-Content "$old\settings.json" '{"autoconnect": false, "watch": ["kept"]}'
$jug = New-Object Threading.Mutex $true, 'Local\Jug for SSTP Bottle'
$p = Start-Process $exe -PassThru
Check 'asks you to exit Jug first' (Until { $p.Refresh(); $p.MainWindowTitle -eq 'Pigeon' })
Check 'and leaves its folder alone' ((Test-Path "$old\settings.json") -and -not (Test-Path $new))
Stop-Process -Id $p.Id; $p.WaitForExit(); $jug.Dispose()

$p = Start-Process $exe -PassThru
Check 'opens, and needs an ID' (Until { $p.Refresh(); $p.MainWindowTitle -like '*Not set up*' })
Check "brings Jug's folder along" ((Get-Content "$new\settings.json" -Raw) -match 'kept' -and -not (Test-Path $old))
$w = $p.MainWindowHandle
[void][W]::PostMessage($w, 0x10, 0, 0)
Check 'closing the window hides it' (Until { -not [W]::IsWindowVisible($w) })
$p.Refresh(); Check 'but keeps it running' (-not $p.HasExited)
$q = Start-Process $exe -PassThru
Check 'opening it again brings the window back' ($q.WaitForExit(15000) -and (Until { [W]::IsWindowVisible($w) }))
Check 'makes no connections without an ID' (@(Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue).Count -eq 0)
Check 'has the shared version number' ((Get-Item $exe).VersionInfo.FileVersion -like "$((Get-Content "$PSScriptRoot\..\..\VERSION").Trim()).*")
Stop-Process -Id $p.Id; $p.WaitForExit()
Remove-Item -Recurse $new
exit $bad
