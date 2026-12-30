# Packages Spoke-Quaero into release\Spoke-Quaero-<version>-win-x64.zip, which has .NET in it and runs with or without Roda, and
# Spoke-Quaero-<version>-win-x64-net10.zip, for Roda, which gives its Spokes one .NET 10 to share; + SHA256SUMS (Roda's card 2623B).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$name = "Spoke-Quaero-$version-win-x64"
if (Test-Path release) { Remove-Item release -Recurse -Force }

foreach ($withDotNet in $true, $false) {
    $zip = if ($withDotNet) { $name } else { "$name-net10" }
    $dir = Join-Path $PSScriptRoot "release\$zip"

    dotnet publish src\Quaero\Quaero.csproj -c Release -r win-x64 --self-contained $withDotNet.ToString().ToLowerInvariant() -o $dir -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw "Publishing Quaero failed." }

    Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir -Force
    foreach ($need in 'Quaero.exe', 'duckdb.dll', 'part.json', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'Fonts\Jost-OFL.txt') {
        if (-not (Test-Path (Join-Path $dir $need))) { throw "$need is missing from the release folder." }
    }

    Compress-Archive -Path "$dir\*" -DestinationPath "release\$zip.zip"
    Remove-Item $dir -Recurse -Force
}

$sums = Get-ChildItem release -File | ForEach-Object {
    "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n"
}
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
