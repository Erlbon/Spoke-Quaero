# Packages Spoke-Quaero into release\Spoke-Quaero-<version>-win-x64.zip and SHA256SUMS, the files Roda's Spokes page
# fetches (Roda's card 2623B). Self-contained, so it runs on a PC without .NET, with or without Roda.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$name = "Spoke-Quaero-$version-win-x64"
if (Test-Path release) { Remove-Item release -Recurse -Force }
$dir = Join-Path $PSScriptRoot "release\$name"

dotnet publish src\Quaero\Quaero.csproj -c Release -r win-x64 --self-contained true -o $dir -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "Publishing Quaero failed." }

Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir -Force
foreach ($need in 'Quaero.exe', 'duckdb.dll', 'part.json', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'Jost-OFL.txt') {
    if (-not (Test-Path (Join-Path $dir $need))) { throw "$need is missing from the release folder." }
}

Compress-Archive -Path "$dir\*" -DestinationPath "release\$name.zip"
Remove-Item $dir -Recurse -Force

$sums = Get-ChildItem release -File | ForEach-Object {
    "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n"
}
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
