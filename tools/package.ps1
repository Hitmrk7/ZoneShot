[CmdletBinding()]
param(
    [string]$Version = '0.3.0',
    [string]$RepositoryUrl = 'https://github.com/Hitmrk7/ZoneShot',
    [string]$PackageId = 'Hitmrk7.ZoneShot',
    [string]$OutputDirectory = 'artifacts\releases'
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(-[A-Za-z0-9.-]+)?$') { throw 'Version attendue : 0.3.0 ou 0.3.0-beta.1' }
if ($RepositoryUrl -notmatch '^https://github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'URL de dépôt GitHub HTTPS attendue.' }
if ($PackageId -notmatch '^[A-Za-z0-9.-]+$') { throw 'Identifiant de package invalide.' }
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$publishDir = Join-Path $projectRoot 'artifacts\publish'
$releasesDir = [IO.Path]::GetFullPath((Join-Path $projectRoot $OutputDirectory))
$artifactsRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts')) + [IO.Path]::DirectorySeparatorChar
if (-not $releasesDir.StartsWith($artifactsRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Le dossier de sortie doit rester dans artifacts.' }
Push-Location $projectRoot
try {
    # Ce dossier généré est le seul dossier nettoyé ; jamais les captures ou les réglages.
    $resolvedPublish = [IO.Path]::GetFullPath($publishDir)
    $expectedPublish = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts\publish'))
    if ($resolvedPublish -ne $expectedPublish -or -not $resolvedPublish.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar)) {
        throw 'Dossier de publication hors du projet.'
    }
    if (Test-Path -LiteralPath $resolvedPublish) { Remove-Item -LiteralPath $resolvedPublish -Recurse -Force }
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Échec de la restauration de vpk.' }
    dotnet publish ZoneShot.csproj -c Release -r win-x64 --self-contained true -o $publishDir "-p:Version=$Version" "-p:UpdateRepositoryUrl=$RepositoryUrl"
    if ($LASTEXITCODE -ne 0) { throw 'Échec de compilation.' }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination $publishDir
    Copy-Item -LiteralPath (Join-Path $projectRoot 'THIRD-PARTY-NOTICES.md') -Destination $publishDir
    # Inclure les licences des runtimes réellement embarqués, depuis le cache NuGet.
    $dependencies = Get-Content (Join-Path $publishDir 'ZoneShot.deps.json') -Raw | ConvertFrom-Json
    $assets = Get-Content (Join-Path $projectRoot 'obj\project.assets.json') -Raw | ConvertFrom-Json
    foreach ($library in $dependencies.libraries.PSObject.Properties.Name) {
        if (-not $library.StartsWith('runtimepack.')) { continue }
        $package = $library.Substring('runtimepack.'.Length)
        foreach ($cache in $assets.packageFolders.PSObject.Properties.Name) {
            $packageDir = Join-Path $cache $package.ToLowerInvariant()
            if (-not (Test-Path -LiteralPath $packageDir)) { continue }
            $licenseDir = Join-Path $publishDir ('licenses\' + $package.Split('/')[0])
            New-Item -ItemType Directory -Force -Path $licenseDir | Out-Null
            Get-ChildItem -LiteralPath $packageDir -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' } |
                Copy-Item -Destination $licenseDir
        }
    }
    dotnet vpk pack --packId $PackageId --packVersion $Version --packDir $publishDir --mainExe ZoneShot.exe --packTitle ZoneShot --packAuthors Hitmrk7 --runtime win-x64 --channel win --icon Assets/ZoneShot.ico --shortcuts StartMenuRoot --releaseNotes CHANGELOG.md --outputDir $releasesDir
    if ($LASTEXITCODE -ne 0) { throw "Échec de création de l'installateur." }
    Get-ChildItem -LiteralPath $releasesDir -File | Select-Object Name, Length
}
finally { Pop-Location }
