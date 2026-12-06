$root = $PSScriptRoot
$sln = Join-Path $root 'Ding_LASB\Ding_LASB.slnx'

dotnet publish $sln -c Release
exit $LASTEXITCODE
