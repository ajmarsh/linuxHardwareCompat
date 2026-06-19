$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = "$PSScriptRoot\LinuxHardwareCompat.cs"
$out = "$PSScriptRoot\LinuxHardwareCompat.exe"

Write-Host "Compiling LinuxHardwareCompat.exe ..." -ForegroundColor Cyan

& $csc /target:winexe /optimize+ /out:$out `
    /reference:System.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll `
    /reference:System.Management.dll `
    /reference:System.Core.dll `
    /reference:Microsoft.CSharp.dll `
    $src

if ($LASTEXITCODE -eq 0) {
    Write-Host "Build successful: $out" -ForegroundColor Green
} else {
    Write-Host "Build FAILED (exit $LASTEXITCODE)" -ForegroundColor Red
    exit 1
}
