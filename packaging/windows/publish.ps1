<#
.SYNOPSIS
  SubCraft 一键发布脚本。

.DESCRIPTION
  为每个目标平台（RID）生成 2 个版本：cn、intl。
  - 默认自包含（自带 .NET 运行时，免装运行时）；加 -FrameworkDependent 生成依赖运行时的包。
  - 自动内置 LibVLC 原生运行时（复制到发布目录 libvlc\<rid>）。
  - 产物默认位于 publish\<rid>\<版本>，publish/ 已被 .gitignore 忽略。

.PARAMETER Rids
  目标平台，默认 win-x64。可传多个，例如：-Rids win-x64,win-arm64

.PARAMETER Edition
  all（默认）/ cn / intl；只发某个版本档时指定。

.PARAMETER FrameworkDependent
  生成依赖 .NET 运行时的包（默认自包含）。

.PARAMETER PublishAot
  使用 NativeAOT 发布原生可执行文件（默认开启）；传 -PublishAot:$false 可关闭，退回普通裁剪发布。
  AOT 发布**强制自包含并强制裁切**，此时 -FrameworkDependent / -PublishTrimmed:$false 会被忽略。
  需要 MSVC 工具链（VS 生成工具 C++）与 Windows SDK；脚本会自动把 vswhere.exe 所在目录加入 PATH。

.PARAMETER PublishTrimmed
  裁切未使用代码（默认开启，自包含包体积约降 40%~57%）；传 -PublishTrimmed:$false 关闭。
  裁切相关的兼容开关（JSON 反射、COM 互操作、NAudio 程序集保留）已写在 SubCraft.App.csproj 中。
  启用 AOT 时该参数被强制为开启。

.PARAMETER OutputRoot
  产物根目录，默认 <仓库>\publish。

.PARAMETER LibVlcRoot
  指定 LibVLC 运行时目录；默认取 %LOCALAPPDATA%\SubCraft\runtime\libvlc\<rid>。

.PARAMETER Zip
  额外为每个版本生成同名 .zip 压缩包。

.EXAMPLE
  ./packaging/windows/publish.ps1
  ./packaging/windows/publish.ps1 -Rids win-x64 -Zip
  ./packaging/windows/publish.ps1 -FrameworkDependent
  ./packaging/windows/publish.ps1 -Edition intl
  ./packaging/windows/publish.ps1 -PublishTrimmed:$false -Zip  # 关闭裁切
#>
param(
  [string[]]$Rids = @('win-x64'),
  [ValidateSet('all', 'cn', 'intl')][string]$Edition = 'all',
  [switch]$FrameworkDependent,
  [bool]$PublishAot = $true,
  [bool]$PublishTrimmed = $true,
  [string]$OutputRoot = '',
  [string]$LibVlcRoot = '',
  [switch]$Zip
)
$ErrorActionPreference = 'Stop'

# NativeAOT 在链接阶段通过 vswhere.exe 定位 MSVC 工具链；它默认不在 PATH，缺失会导致 link.exe 退出码 123。
if ($PublishAot -and ${env:ProgramFiles(x86)}) {
  $vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
  if ((Test-Path (Join-Path $vsInstaller 'vswhere.exe')) -and (($env:PATH -split ';') -notcontains $vsInstaller)) {
    $env:PATH = "$vsInstaller;$env:PATH"
  }
}

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project = Join-Path $root 'src\SubCraft.App\SubCraft.App.csproj'
if (-not (Test-Path $project)) { throw "找不到 $project" }
if (-not $OutputRoot) { $OutputRoot = Join-Path $root 'publish' }

$editions = if ($Edition -eq 'all') { @('cn', 'intl') } else { @($Edition) }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

# AOT 必须自包含且强制裁切，与 -FrameworkDependent / -PublishTrimmed:$false 互斥，此处强制纠正。
if ($PublishAot) {
  if ($FrameworkDependent) { Write-Warning 'AOT 发布必须自包含，已忽略 -FrameworkDependent。' }
  if (-not $PublishTrimmed) { Write-Warning 'AOT 发布强制裁切，已忽略 -PublishTrimmed:$false。' }
  $selfContained = 'true'
  $PublishTrimmed = $true
}

# 只发本地播放必需的插件类别（整目录）：
# 录制/串流（access_output、stream_out、mux、stream_filter）、可视化、字幕渲染（text_renderer、spu、libass）、
# 蓝光/VCD/网络串流 access、playlist 等一律不发，体积从 ~103MB 降到 ~30MB。
$keptPluginDirectories = @(
  'audio_filter', 'audio_mixer', 'audio_output',
  'video_chroma', 'video_output', 'video_filter',
  'misc', 'packetizer', 'd3d11', 'd3d9'
)

# 解码器/解复用里按需挑选：只留常见容器与音视频编码
$keptPluginFiles = @(
  'access/libfilesystem_plugin.dll',
  'codec/libavcodec_plugin.dll', 'codec/libdav1d_plugin.dll', 'codec/libvpx_plugin.dll',
  'codec/libd3d11va_plugin.dll', 'codec/libdxva2_plugin.dll', 'codec/libmft_plugin.dll',
  'codec/libvorbis_plugin.dll', 'codec/libopus_plugin.dll', 'codec/libflac_plugin.dll',
  'codec/libtheora_plugin.dll', 'codec/libmpg123_plugin.dll', 'codec/liblpcm_plugin.dll',
  'codec/libddummy_plugin.dll', 'codec/libedummy_plugin.dll',
  'demux/libmp4_plugin.dll', 'demux/libmkv_plugin.dll', 'demux/libavi_plugin.dll',
  'demux/libts_plugin.dll', 'demux/libps_plugin.dll', 'demux/libes_plugin.dll',
  'demux/libmpgv_plugin.dll', 'demux/libogg_plugin.dll', 'demux/libwav_plugin.dll',
  'demux/libflacsys_plugin.dll', 'demux/libasf_plugin.dll', 'demux/libh26x_plugin.dll',
  'demux/libvc1_plugin.dll', 'demux/libaiff_plugin.dll', 'demux/libcaf_plugin.dll',
  'demux/libmjpeg_plugin.dll', 'demux/libimage_plugin.dll'
)

function Copy-LibVlcRuntime {
  param([string]$Rid, [string]$Target)

  $source = if ($LibVlcRoot) {
    $LibVlcRoot
  } elseif ($env:LOCALAPPDATA) {
    Join-Path $env:LOCALAPPDATA "SubCraft\runtime\libvlc\$Rid"
  } else {
    ''
  }

  if (-not $source -or -not (Test-Path (Join-Path $source 'libvlc.dll'))) {
    throw "未找到 $Rid 的 LibVLC 运行时：$source。请先运行：dotnet run --project src/SubCraft.Installer -- install $Rid"
  }

  $libRoot = Join-Path $Target "libvlc\$Rid"
  New-Item -ItemType Directory -Force -Path $libRoot | Out-Null
  foreach ($file in 'libvlc.dll', 'libvlccore.dll', 'libvlc.dylib', 'libvlc.so.5', 'libvlc.so') {
    $path = Join-Path $source $file
    if (Test-Path $path) { Copy-Item $path $libRoot -Force }
  }

  $pluginSource = Join-Path $source 'plugins'
  if (-not (Test-Path $pluginSource)) { return }

  $pluginTarget = Join-Path $libRoot 'plugins'
  New-Item -ItemType Directory -Force -Path $pluginTarget | Out-Null

  foreach ($name in $keptPluginDirectories) {
    $dir = Join-Path $pluginSource $name
    if (Test-Path $dir) { Copy-Item $dir $pluginTarget -Recurse -Force }
  }

  foreach ($relative in $keptPluginFiles) {
    $path = Join-Path $pluginSource $relative
    if (-not (Test-Path $path)) { continue }
    $target = Join-Path $pluginTarget $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item $path $target -Force
  }
}

$results = @()
$failed = @()

if ($PublishAot) {
  Write-Host "已启用 NativeAOT（PublishAot）：生成原生可执行文件，需 MSVC 工具链与 Windows SDK；IL2026/IL2104 警告属预期" -ForegroundColor Yellow
}
if ($PublishTrimmed) {
  Write-Host "已启用裁切（PublishTrimmed）：构建期的 IL2026 / IL2104 警告属预期，兼容开关见 SubCraft.App.csproj" -ForegroundColor Yellow
}

foreach ($rid in $Rids) {
  foreach ($edition in $editions) {
    $name = $edition
    $out = Join-Path (Join-Path $OutputRoot $rid) $name
    Write-Host ""
    Write-Host ("===== {0} / {1} =====" -f $rid, $name) -ForegroundColor Cyan
    try {
      $publishArgs = @(
        'publish', $project,
        '-c', 'Release',
        '-r', $rid,
        '--self-contained', $selfContained,
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '-o', $out
      )
      if ($edition -eq 'intl') { $publishArgs += '-p:Edition=intl' }
      if ($PublishTrimmed) { $publishArgs += '-p:PublishTrimmed=true' }
      if ($PublishAot) {
        $publishArgs += '-p:PublishAot=true'
        $publishArgs += '-p:StripSymbols=true'
        $publishArgs += '-p:NativeDebugSymbols=false'
      }

      if (Test-Path $out) { Remove-Item -LiteralPath $out -Recurse -Force }

      & dotnet @publishArgs
      if ($LASTEXITCODE -ne 0) { throw "dotnet publish 退出码 $LASTEXITCODE" }

      Copy-LibVlcRuntime -Rid $rid -Target $out

      # 调试符号兜底清理：NativeAOT 的 SubCraft.pdb 在 Publish 之后才由链接器生成并复制，
      # csproj 里 AfterTargets="Publish" 的 RemovePublishSymbols 来不及处理，这里统一删除。
      Get-ChildItem -LiteralPath $out -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object {
          $_.Extension -eq '.pdb' -or
          $_.Name -like 'mscordaccore*' -or
          $_.Name -like 'mscordbi*' -or
          $_.Name -eq 'createdump.exe' -or
          $_.Name -like 'Microsoft.DiaSymReader.Native*'
        } |
        Remove-Item -Force -ErrorAction SilentlyContinue

      $size = (Get-ChildItem $out -Recurse -File | Measure-Object -Property Length -Sum).Sum
      $results += [pscustomobject]@{
        Rid       = $rid
        版本      = $name
        大小MB    = [math]::Round($size / 1MB, 1)
        自包含    = if ($selfContained -eq 'true') { '是' } else { '否' }
        裁切      = if ($PublishTrimmed) { '是' } else { '否' }
        AOT       = if ($PublishAot) { '是' } else { '否' }
        路径      = $out
      }

      if ($Zip) {
        $zipPath = "$out.zip"
        if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
        Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zipPath -CompressionLevel Optimal
        Write-Host ("  已压缩：{0}" -f $zipPath)
      }
    }
    catch {
      Write-Warning ("{0}/{1} 失败：{2}" -f $rid, $name, $_.Exception.Message)
      $failed += "$rid/$name"
    }
  }
}

Write-Host ""
Write-Host "================ 发布汇总 ================" -ForegroundColor Green
$results | Format-Table -AutoSize | Out-String | Write-Host

if ($failed.Count -gt 0) {
  Write-Host ("失败项：{0}" -f ($failed -join ', ')) -ForegroundColor Red
  exit 1
}

Write-Host ("全部完成：{0} 个平台 × {1} 个版本 = {2} 个发布包" -f $Rids.Count, $editions.Count, $results.Count) -ForegroundColor Green
