param(
  [ValidateSet('build','test','run','cli','smoke','autoplay','publish','publish-sc','installer')]
  [string]$Task = 'build',
  [Parameter(ValueFromRemainingArguments = $true)]
  [string[]]$Rest
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$channel = if ($Rest.Count -gt 0) { $Rest[0] } else { '333' }
$dist = Join-Path $root 'UpLive.App\bin\Release\net8.0-windows\win-x64\publish'

function Prune-LibVlc([string]$path) {
  # VideoLAN.LibVLC.Windows ships every architecture; keep only win-x64.
  $libvlc = Join-Path $path 'libvlc'
  if (-not (Test-Path $libvlc)) { return }
  foreach ($arch in 'win-arm64','win-x86') {
    $p = Join-Path $libvlc $arch
    if (Test-Path $p) { Remove-Item $p -Recurse -Force -ErrorAction SilentlyContinue }
  }
}

function Copy-VcRuntime([string]$path) {
  # Bundle the VC++ 2015-2022 runtime app-local so a clean Windows install
  # never has to download or install the redistributable.
  $files = @(
    'msvcp140.dll','msvcp140_1.dll','msvcp140_2.dll','msvcp140_atomic_wait.dll',
    'msvcp140_codecvt_ids.dll','vcruntime140.dll','vcruntime140_1.dll',
    'vcruntime140_threads.dll','concrt140.dll'
  )
  $targets = @($path, (Join-Path $path 'libvlc\win-x64'))
  foreach ($t in $targets) {
    if (-not (Test-Path $t)) { continue }
    foreach ($f in $files) {
      $src = Join-Path $env:WINDIR "System32\$f"
      if (Test-Path $src) { Copy-Item $src (Join-Path $t $f) -Force }
    }
  }
}

switch ($Task) {
  'build'    { dotnet build .\UpLive.Win.slnx -c Debug }
  'test'     { dotnet test .\UpLive.Core.Tests\UpLive.Core.Tests.csproj -c Debug }
  'run'      { dotnet run --project .\UpLive.App\UpLive.App.csproj -c Debug }
  'cli'      { dotnet run --project .\UpLive.Cli\UpLive.Cli.csproj -c Debug -- @Rest }
  'smoke'    { dotnet run --project .\UpLive.Cli\UpLive.Cli.csproj -c Debug -- smoke $channel }
  'autoplay' { dotnet run --project .\UpLive.App\UpLive.App.csproj -c Debug -- --autoplay $channel }
  'publish'  {
    dotnet publish .\UpLive.App\UpLive.App.csproj -c Release -r win-x64 --self-contained false
    Prune-LibVlc $dist
  }
  'publish-sc' {
    # Start from a clean folder so stale framework/package DLLs never leak into the installer.
    if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
    dotnet publish .\UpLive.App\UpLive.App.csproj -c Release -r win-x64 --self-contained true
    Prune-LibVlc $dist
    Copy-VcRuntime $dist
    $mb = [math]::Round(((Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
    Write-Host "self-contained publish: $dist ($mb MB)"
  }
  'installer' {
    & $PSCommandPath publish-sc
    $makensis = 'C:\Program Files (x86)\NSIS\makensis.exe'
    if (-not (Test-Path $makensis)) { throw "NSIS not found: $makensis" }
    New-Item -ItemType Directory -Force -Path (Join-Path $root 'dist') | Out-Null
    # NSIS needs a UTF-8 BOM to read the Chinese strings in the script.
    $nsi = Join-Path $root 'installer\UpLive.nsi'
    $text = [IO.File]::ReadAllText($nsi, [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText($nsi, $text, (New-Object System.Text.UTF8Encoding($true)))
    & $makensis $nsi
    if ($LASTEXITCODE -ne 0) { throw "makensis failed with $LASTEXITCODE" }
    Get-ChildItem (Join-Path $root 'dist') -Filter '*.exe' | Select-Object Name, Length, LastWriteTime
  }
}
