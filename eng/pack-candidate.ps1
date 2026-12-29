#requires -Version 7
param([switch] $Publish, [switch] $VerifyOnly)
if ($Publish -and $VerifyOnly) { throw "Choose either -Publish or -VerifyOnly." }

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$feed = Join-Path $root 'artifacts/packages'
$ids = 'Bing.Extensions.Swashbuckle', 'Bing.Extensions.Swashbuckle.FluentValidation',
       'Bing.Extensions.Swashbuckle.Scalar', 'Bing.Extensions.Swashbuckle.Knife4j',
       'Bing.Extensions.Swashbuckle.Aggregation',
       'Bing.Extensions.Swashbuckle.Knife4j.Assets', 'Bing.Extensions.Swashbuckle.Scalar.Assets'
$version = dotnet msbuild "$root/src/$($ids[0])/$($ids[0]).csproj" -getProperty:PackageVersion -nologo
if ($LASTEXITCODE) { throw 'Cannot read package version.' }

$manifest = "$feed/candidate-$version.json"
$commit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -or !$commit) { throw 'Cannot identify the candidate Git commit.' }

function Test-CandidatePackage([string] $path, [string] $id) {
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        $entry = $zip.GetEntry("$id.nuspec")
        if (!$entry) { throw "Missing $id.nuspec in $path" }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata }
        finally { $reader.Dispose() }
        if ($metadata.id -cne $id -or $metadata.version -cne $version -or $metadata.repository.commit -cne $commit) {
            throw "Candidate mismatch in $path. Expected $id $version at $commit, found $($metadata.id) $($metadata.version) at $($metadata.repository.commit)."
        }
        # 以当前提交声明的框架和资源为准，避免为漏打文件的包生成有效清单。
        $props = ([xml](Get-Content -LiteralPath "$root/src/$id/$id.csproj" -Raw)).Project.PropertyGroup
        $required = if ($id.EndsWith('.Assets')) {
            $folder = "tools/BingUI/$($props.AssetFolder)"
            "buildTransitive/$id.targets"
            "$folder/LICENSE.txt"
            "$folder/$($props.AssetName)"
            if ($props.AssetFolder -eq 'Scalar') { "$folder/THIRD_PARTY_NOTICES" }
        } else {
            foreach ($tfm in ($props.TargetFrameworks -split ';')) {
                if ($path.EndsWith('.snupkg')) { "lib/$tfm/$id.pdb" }
                else { "lib/$tfm/$id.dll"; "lib/$tfm/$id.xml" }
            }
        }
        foreach ($file in $required) {
            if (!$zip.GetEntry($file).Length) { throw "Missing or empty $file in $path" }
        }
    } finally { $zip.Dispose() }
}

function Get-CandidateHashes([string] $directory) {
    $hashes = [ordered]@{}
    foreach ($id in $ids) {
        $extensions = if ($id.EndsWith('.Assets')) { 'nupkg' } else { 'nupkg', 'snupkg' }
        foreach ($extension in $extensions) {
            $name = "$id.$version.$extension"
            Test-CandidatePackage "$directory/$name" $id
            $hashes[$name] = (Get-FileHash -LiteralPath "$directory/$name" -Algorithm SHA256).Hash
        }
    }
    return $hashes
}

if (!$Publish -and !$VerifyOnly) {
    $changes = git -C $root status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -or $changes) { throw 'Build candidates from a clean Git checkout.' }
    # 先验证本次输出，避免同版本的历史文件补齐缺失的包。
    $stage = New-Item -ItemType Directory -Path "$feed/.pack-$([guid]::NewGuid())" -Force
    try {
        foreach ($id in $ids) {
            dotnet pack "$root/src/$id/$id.csproj" -c Release -o $stage.FullName
            if ($LASTEXITCODE) { throw "Failed to pack $id $version" }
        }
        $hashes = Get-CandidateHashes $stage.FullName
        foreach ($name in $hashes.Keys) {
            Move-Item -LiteralPath "$stage/$name" -Destination "$feed/$name" -Force
        }
        $hashes | ConvertTo-Json | Set-Content -LiteralPath $manifest
    } finally {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
    return
}

$expected = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
$actual = Get-CandidateHashes $feed
if ($expected.Count -ne $actual.Count) { throw 'Candidate manifest file count mismatch.' }
foreach ($file in $actual.GetEnumerator()) {
    if ($expected[$file.Key] -cne $file.Value) { throw "Candidate changed: $($file.Key)" }
}
if ($VerifyOnly) { Write-Host "Verified $($actual.Count) candidate files for $version at $commit"; return }
Write-Host "Publish $($ids -join ', ') to nuget.org"
if ((Read-Host 'Type the candidate version to confirm') -cne $version) { throw 'Version mismatch.' }
$key = Read-Host 'NuGet API key' -MaskInput
foreach ($id in $ids) {
    dotnet nuget push "$feed/$id.$version.nupkg" --api-key $key --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE) { throw "Failed to publish $id" }
}
