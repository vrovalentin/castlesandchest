param(
    [ValidatePattern('^$|^[1-9][0-9]*$')][string]$Gmrid = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$source = Join-Path $repo 'Builds\castles-webgl.zip'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$output = Join-Path $repo "Builds\VKPlay-preview-$stamp"
$web = Join-Path $output 'web'
if (Test-Path -LiteralPath $output) { throw "Output already exists: $output" }
$sourceHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
$archive = [IO.Compression.ZipFile]::OpenRead($source)
try {
    # Reuse the compiled Unity player, but only ship web files, never the APK in Builds/WebGL.
    $expected = @('index.html','platform.js','Build/WebGL.data.unityweb',
        'Build/WebGL.framework.js.unityweb','Build/WebGL.loader.js','Build/WebGL.wasm.unityweb')
    $entries = @($archive.Entries)
    if ($entries.Count -ne $expected.Count) { throw 'Unexpected source ZIP structure; review before packaging.' }
    foreach ($entry in $entries) {
        if ($entry.FullName -cnotin $expected) { throw "Unexpected ZIP entry: $($entry.FullName)" }
    }
    foreach ($name in $expected) {
        if (@($entries | Where-Object FullName -CEQ $name).Count -ne 1) { throw "Missing or duplicate: $name" }
    }
    [IO.Directory]::CreateDirectory($web) | Out-Null
    foreach ($entry in $entries) {
        $dest = Join-Path $web $entry.FullName
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest)
    }
} finally { $archive.Dispose() }
$utf8 = [Text.UTF8Encoding]::new($false)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'platform.js') -Destination (Join-Path $web 'platform.js')
$config = @{ gmrid = $(if ($Gmrid) { $Gmrid } else { $null }) } | ConvertTo-Json -Compress
[IO.File]::WriteAllText((Join-Path $web 'vkplay-config.js'), "window.CastlesVKPlayConfig = $config;`n", $utf8)
$indexPath = Join-Path $web 'index.html'
$html = [IO.File]::ReadAllText($indexPath)
$marker = '<script src="platform.js"></script>'
if (-not $html.Contains($marker)) { throw 'Cannot find the platform entry point.' }
$html = $html.Replace($marker, "<script src=`"vkplay-config.js`"></script>`n  $marker")
[IO.File]::WriteAllText($indexPath, $html, $utf8)
$zip = Join-Path $output 'castles-vkplay-preview.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($web, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$manifest = [ordered]@{
    status = 'preview-not-for-moderation'; createdUtc = [DateTime]::UtcNow.ToString('o')
    sourceZip = $source; sourceSha256 = $sourceHash
    zip = $zip; zipSha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    gmrid = $(if ($Gmrid) { $Gmrid } else { $null })
    cloudSaves = $false; advertising = $false; localSaves = $true
}
[IO.File]::WriteAllText((Join-Path $output 'BUILD-INFO.json'), ($manifest | ConvertTo-Json), $utf8)
Write-Output "Preview folder: $web"
Write-Output "Preview ZIP: $zip"
Write-Output 'Not ready for moderation: advertising and platform testing are pending.'
