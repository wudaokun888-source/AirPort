# 打包 AirPort 安装程序：把主程序内嵌进安装器，输出单文件 Setup
$ErrorActionPreference = 'Stop'
$root = 'C:\Users\wudao\Doubao\AirPort-1.22'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ver = '1.80'
$out = Join-Path $root "AirPort-Setup-$ver.exe"
$obj = Join-Path $root 'obj'
if (-not (Test-Path $obj)) { New-Item -ItemType Directory -Path $obj | Out-Null }

$app = Join-Path $root 'AirPort.exe'
if (-not (Test-Path $app)) { throw '先编译主程序：build.ps1' }

$payload = Join-Path $obj 'payload.bin'
Copy-Item -LiteralPath $app -Destination $payload -Force

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    "/out:$out" `
    "/win32icon:$root\app.ico" `
    "/resource:$payload,payload.bin" `
    "/r:System.dll" "/r:System.Drawing.dll" "/r:System.Windows.Forms.dll" `
    "$root\Installer.cs"
if ($LASTEXITCODE -ne 0) { throw '安装器编译失败' }

$fi = Get-Item $out
$sha = (Get-FileHash $out -Algorithm SHA256).Hash.ToLower()
"安装包：$($fi.FullName)"
"大小：$($fi.Length) 字节"
"SHA256：$sha"






