# 编译 AirPort（Windows，无需 Visual Studio）
# 内核 mihomo.exe.gz 作为资源编译进 exe，运行时解压到 %LOCALAPPDATA%\AirPort\core\mihomo.exe
param([switch]$Lite)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "未找到 csc.exe：$csc" }

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Management.dll') |
        ForEach-Object { "/r:$fw\$_" }

# MakeIcon.cs 是单独生成 app.ico 的小工具，自带 Main，不能一起编进主程序
$src = @('Core.cs','Ui.cs','Glass.cs','Settings.cs','Home.cs','Clash.cs','SubServer.cs','Program.cs','IconArt.cs','Updater.cs','FloatSpeed.cs','MenuPopup.cs','AlertBox.cs','Legal.cs','Guide.cs','Support.cs','SupportSettings.cs','UpdatePage.cs','Vip.cs','Vault.cs','Sig.cs','Guard.cs','ApCore.cs','VipPage.cs','Notif.cs','Stats.cs') |
       ForEach-Object { Join-Path $here $_ }

# 版本信息：csc 直接编译没有 AssemblyInfo，exe 属性页会显示 0.0.0.0，这里生成一份
$ver = '1.90.34'
$objDir = Join-Path $here 'obj'
New-Item -ItemType Directory -Force -Path $objDir | Out-Null
$asmInfo = Join-Path $objDir 'AssemblyInfo.cs'
@"
using System.Reflection;
[assembly: AssemblyTitle("AirPort")]
[assembly: AssemblyProduct("AirPort")]
[assembly: AssemblyCompany("Rich")]
[assembly: AssemblyDescription("AirPort $ver · 免费节点测速与本地代理客户端")]
[assembly: AssemblyCopyright("Copyright © Rich")]
[assembly: AssemblyVersion("$ver.0")]
[assembly: AssemblyFileVersion("$ver.0")]
[assembly: AssemblyInformationalVersion("$ver")]
"@ | Set-Content -Path $asmInfo -Encoding UTF8
$src = @($asmInfo) + $src

$res = @()
$gz = Join-Path $here 'mihomo.exe.gz'
# -Lite 构建不含内核：给老用户做增量更新用（内核没变就不必重下 20 多 MB），
# 运行时会直接复用数据目录里已经解压好的内核。
if ($Lite) {
    Write-Host "增量构建：不含内核，产物只能覆盖安装在已解压过内核的机器上"
} elseif (Test-Path $gz) { $res = @("/resource:$gz,mihomo.exe.gz") }
else { Write-Host "警告：未找到 mihomo.exe.gz，产物将不含内核" }
# 收款码编进 exe：会员页要显示的固定收款码，外部文件丢了也不影响
$qrYear = Join-Path $here 'pay_qr_year.png'
if (Test-Path $qrYear) { $res += "/resource:$qrYear,AirPort.pay_qr_year.png" }
else { Write-Host "警告：未找到 pay_qr_year.png，年会员档位会没有收款码" }
$qrLife = Join-Path $here 'pay_qr_life.png'
if (Test-Path $qrLife) { $res += "/resource:$qrLife,AirPort.pay_qr_life.png" }
else { Write-Host "警告：未找到 pay_qr_life.png，终身会员档位会没有收款码" }
# 兼容旧版单张收款码
$qr = Join-Path $here 'pay_qr.png'
if (Test-Path $qr) { $res += "/resource:$qr,AirPort.pay_qr.png" }

# 授权内核编进 exe：启动时按资源重写到程序目录，dll 被替换也会被覆盖回去
$coreDll = Join-Path $here 'apxcore.dll'
if (Test-Path $coreDll) { $res += "/resource:$coreDll,AirPort.apxcore.dll" }
else { throw "未找到 apxcore.dll（授权内核），先放回工程目录再编译" }

$out = if ($Lite) { Join-Path $here 'AirPort-lite.exe' } else { Join-Path $here 'AirPort.exe' }
& $csc /nologo /target:winexe /platform:anycpu /optimize+ "/win32icon:$here\app.ico" "/win32manifest:$here\app.manifest" "/out:$out" @res @refs @src
if ($LASTEXITCODE -ne 0) { throw "编译失败" }
$len = (Get-Item $out).Length
Write-Host ("编译完成：{0}  {1:N0} 字节" -f $out, $len)

# 可选：Authenticode 代码签名。设置 AIRPORT_CERT_PFX（pfx 路径）和 AIRPORT_CERT_PW（口令）后自动签名，
# 没有就不签（产物仍是可用的，只是属性页里没有发布者）。
if ($env:AIRPORT_CERT_PFX -and (Test-Path $env:AIRPORT_CERT_PFX)) {
    $pw = ConvertTo-SecureString -String $env:AIRPORT_CERT_PW -Force -AsPlainText
    $c = Get-PfxCertificate -FilePath $env:AIRPORT_CERT_PFX -Password $pw
    $sig = Set-AuthenticodeSignature -FilePath $out -Certificate (Get-ChildItem Cert:\CurrentUser\My\$($c.Thumbprint)) -HashAlgorithm SHA256
    Write-Host ("代码签名：{0}" -f $sig.Status)
} else {
    Write-Host "未设置 AIRPORT_CERT_PFX，跳过代码签名"
}









# ===== 完整性签名 =====
# 私钥放在仓库外（C:\Users\wudao\.apx_seller.key），发布版必须签名成功，
# 否则 Guard 会判定「未签名」并锁死会员功能。
$signer = Join-Path $here 'tools\signexe.exe'
if (-not (Test-Path $signer)) {
    & $csc /nologo /optimize+ "/out:$signer" (Join-Path $here 'tools\signexe.cs')
    if ($LASTEXITCODE -ne 0) { throw "签名工具编译失败" }
}
& $signer $out
if ($LASTEXITCODE -ne 0) { throw "完整性签名失败（会员功能会不可用）" }
Write-Host "完整性签名完成"

# 签名落盘自检：槽位如果还是 88 个 A，说明签名没写进 exe（脚本被管道提前截断、或签名工具静默失败），
# 这种包发出去 Guard 会判「完整性未通过」，会员直接作废——所以这里必须硬失败，不允许带着未签名产物继续。
$sb = [System.IO.File]::ReadAllBytes($out)
$mark = [System.Text.Encoding]::Unicode.GetBytes("APXSIG#a91f2c:")
$slotA = [System.Text.Encoding]::Unicode.GetBytes(("A" * 88))
$seed = -1
for ($i = 0; $i -le $sb.Length - $mark.Length - $slotA.Length; $i++) {
    if ($sb[$i] -ne $mark[0]) { continue }
    $ok = $true
    for ($j = 1; $j -lt $mark.Length; $j++) { if ($sb[$i + $j] -ne $mark[$j]) { $ok = $false; break } }
    if (-not $ok) { continue }
    $p = $i + $mark.Length
    $same = $true
    for ($j = 0; $j -lt $slotA.Length; $j++) { if ($sb[$p + $j] -ne $slotA[$j]) { $same = $false; break } }
    if ($same) { $seed = $p }
}
if ($seed -ge 0) { throw "完整性签名未落盘：槽位（偏移 $seed）仍是占位符，这个包会让会员被判定为篡改" }
Write-Host "签名落盘校验通过"













