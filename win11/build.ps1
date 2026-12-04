param(
  [ValidateSet('build','test','run','cli','smoke','autoplay','publish')]
  [string]$Task = 'build',
  [Parameter(ValueFromRemainingArguments = $true)]
  [string[]]$Rest
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$channel = if ($Rest.Count -gt 0) { $Rest[0] } else { '333' }
switch ($Task) {
  'build'    { dotnet build .\UpLive.Win.slnx -c Debug }
  'test'     { dotnet test .\UpLive.Core.Tests\UpLive.Core.Tests.csproj -c Debug }
  'run'      { dotnet run --project .\UpLive.App\UpLive.App.csproj -c Debug }
  'cli'      { dotnet run --project .\UpLive.Cli\UpLive.Cli.csproj -c Debug -- @Rest }
  'smoke'    { dotnet run --project .\UpLive.Cli\UpLive.Cli.csproj -c Debug -- smoke $channel }
  'autoplay' { dotnet run --project .\UpLive.App\UpLive.App.csproj -c Debug -- --autoplay $channel }
  'publish'  { dotnet publish .\UpLive.App\UpLive.App.csproj -c Release -r win-x64 --self-contained false }
}
