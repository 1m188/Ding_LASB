$root = $PSScriptRoot
$sln = Join-Path $root 'Ding_LASB\Ding_LASB.slnx'

dotnet build $sln
exit $LASTEXITCODE
