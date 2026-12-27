param([string]$Baseline = 'e3f115665cc4d440922c4ed3104375ffaf1c9fc4')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$source = (& git -C $root show "${Baseline}:src/Imlight.CoreLib/Game/Quests/TalkStepCopies.cs") -join "`n"
if ($LASTEXITCODE -ne 0) { throw 'Cannot read baseline' }
$namespace = 'namespace Imlight.CoreLib.Game.Quests;'
if (!$source.Contains($namespace)) { throw 'Unexpected baseline namespace' }
# Compile the actual baseline alongside the actual candidate. Only relocate the namespace.
$source = $source.Replace($namespace, 'namespace Imlight.CoreLib.Game.Quests.Baseline;')
New-Item -ItemType Directory -Path "$PSScriptRoot/obj" -Force | Out-Null
[IO.File]::WriteAllText("$PSScriptRoot/obj/Baseline.cs", $source)
dotnet run --project "$PSScriptRoot/TalkStepLookupCheck.csproj" -c Release
exit $LASTEXITCODE
