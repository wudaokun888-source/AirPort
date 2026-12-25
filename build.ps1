# 编译 AirPort（Windows，无需 Visual Studio）
# 内核 mihomo.exe.gz 作为资源编译进 exe，运行时解压到 %LOCALAPPDATA%\NodePilot\core\mihomo.exe
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "未找到 csc.exe：$csc" }

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Management.dll') |
        ForEach-Object { "/r:$fw\$_" }

# MakeIcon.cs 是单独生成 app.ico 的小工具，自带 Main，不能一起编进主程序
# MakeIcon.cs 自带 Main，是单独生成图标的工具，不编进主程序
$src = @('Core.cs','Ui.cs','Settings.cs','Home.cs','Clash.cs','SubServer.cs','Program.cs') |
       ForEach-Object { Join-Path $here "src\$_" }

$res = @()
$gz = Join-Path $here 'mihomo.exe.gz'
if (Test-Path $gz) { $res = @("/resource:$gz,mihomo.exe.gz") }
else { Write-Host "警告：未找到 mihomo.exe.gz，产物将不含内核" }

$out = Join-Path $here 'AirPort.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ "/win32icon:$here\app.ico" "/out:$out" @res @refs @src
if ($LASTEXITCODE -ne 0) { throw "编译失败" }
$len = (Get-Item $out).Length
Write-Host ("编译完成：{0}  {1:N0} 字节" -f $out, $len)
