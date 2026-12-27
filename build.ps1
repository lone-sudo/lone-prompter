# Builds LonePrompter.exe with the C# compiler that ships with Windows, then starts it.
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
if (-not (Test-Path $csc)) { Write-Host "C# compiler not found." -ForegroundColor Red; exit 1 }

Stop-Process -Name LonePrompter -Force -ErrorAction SilentlyContinue
Wait-Process -Name LonePrompter -Timeout 10 -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

& $csc /nologo /target:winexe /optimize+ /out:LonePrompter.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Prompter.cs Script.cs
if ($LASTEXITCODE -ne 0) { Write-Host "Build failed." -ForegroundColor Red; exit 1 }
Write-Host "Built LonePrompter.exe" -ForegroundColor Green
Start-Process .\LonePrompter.exe
