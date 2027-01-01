# 打包 AirPort 安装程序：把主程序内嵌进安装器，输出单文件 Setup
$ErrorActionPreference = 'Stop'
$root = 'C:\Users\wudao\Doubao\AirPort-1.22'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ver = '1.89.15'
$out = Join-Path $root "AirPort-Setup-$ver.exe"
$obj = Join-Path $root 'obj'
if (-not (Test-Path $obj)) { New-Item -ItemType Directory -Path $obj | Out-Null }

$app = Join-Path $root 'AirPort.exe'
if (-not (Test-Path $app)) { throw '先编译主程序：build.ps1' }

$payload = Join-Path $obj 'payload.bin'
Copy-Item -LiteralPath $app -Destination $payload -Force

# 安装器源码里的版本号是写死的常量，必须跟着主程序版本一起换，
# 否则装完在「应用和功能」里显示的是旧版本（以前是 1.23），和主程序版本对不上
$src = Join-Path $root 'Installer.cs'
$gen = Join-Path $obj 'Installer.gen.cs'
$code = [IO.File]::ReadAllText($src)
$re = [regex]'public const string Version = "[0-9.]+";'
if (-not $re.IsMatch($code)) { throw 'Installer.cs 里找不到版本常量' }
$code = $re.Replace($code, 'public const string Version = "' + $ver + '";', 1)
[IO.File]::WriteAllText($gen, $code, (New-Object Text.UTF8Encoding($false)))

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    "/out:$out" `
    "/win32icon:$root\app.ico" `
    "/resource:$payload,payload.bin" `
    "/r:System.dll" "/r:System.Drawing.dll" "/r:System.Windows.Forms.dll" `
    "$gen"
if ($LASTEXITCODE -ne 0) { throw '安装器编译失败' }

$fi = Get-Item $out
$sha = (Get-FileHash $out -Algorithm SHA256).Hash.ToLower()
"安装包：$($fi.FullName)"
"大小：$($fi.Length) 字节"
"SHA256：$sha"









