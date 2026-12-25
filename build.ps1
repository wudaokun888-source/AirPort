# 编译 AirPort（Windows，无需 Visual Studio）
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "未找到 csc.exe：$csc" }

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Management.dll') |
        ForEach-Object { "/r:$fw\$_" }

$src = @('Core.cs','Ui.cs','Settings.cs','Home.cs','Clash.cs','SubServer.cs','Program.cs') |
       ForEach-Object { Join-Path $here "src\$_" }

$out = Join-Path $here 'AirPort.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ "/win32icon:$here\app.ico" "/out:$out" @refs @src
if ($LASTEXITCODE -ne 0) { throw "编译失败" }
Write-Host "编译完成：$out"
