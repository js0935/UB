param(
  [ValidateSet('build','test','run','publish')]
  [string]$Task = 'build'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
switch ($Task) {
  'build' { dotnet build .\UpLive.Win.slnx -c Debug }
  'test' { dotnet test .\UpLive.Core.Tests\UpLive.Core.Tests.csproj -c Debug }
  'run' { dotnet run --project .\UpLive.App\UpLive.App.csproj -c Debug }
  'publish' { dotnet publish .\UpLive.App\UpLive.App.csproj -c Release -r win-x64 --self-contained false }
}