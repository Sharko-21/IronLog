[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [string]$Wix = 'wix',
    [string]$PortableFolder = 'IronLog',
    [switch]$SkipRestore
)
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
Push-Location -LiteralPath $root
try {
    $outDir = [IO.Directory]::CreateDirectory((Join-Path $root 'artifacts')).FullName
    $payload = [IO.Directory]::CreateDirectory((Join-Path $outDir $PortableFolder)).FullName
    $project = 'src/IronLog.Desktop/IronLog.Desktop.csproj'
    if (-not $SkipRestore) {
        & $DotNet restore $project -r win-x64 -p:SelfContained=true --locked-mode -m:1
        if ($LASTEXITCODE) { throw 'Не удалось восстановить зависимости.' }
    }
    & $DotNet publish $project -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=ru -o $payload
    if ($LASTEXITCODE) { throw 'Не удалось опубликовать приложение.' }
    $deps = Get-Content -Raw -Encoding utf8 -LiteralPath 'src/IronLog.Desktop/bin/Release/net10.0-windows/win-x64/IronLog.deps.json' | ConvertFrom-Json
    $cache = $env:NUGET_PACKAGES
    if (-not $cache) { $cache = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget/packages' }
    $notices = [Text.StringBuilder]::new()
    [void]$notices.AppendLine("IronLog 0.6.0 — материалы и библиотеки")
    foreach ($dep in $deps.libraries.PSObject.Properties) {
        if ($dep.Value.type -notin @('package','runtimepack')) { continue }
        $parts = $dep.Name.Replace('runtimepack.','').Split('/')
        $dir = Join-Path $cache ($parts[0].ToLowerInvariant()+'/'+$parts[1])
        $nuspec = Get-ChildItem -LiteralPath $dir -Filter '*.nuspec' | Select-Object -First 1
        $meta = ([xml](Get-Content -Raw -LiteralPath $nuspec.FullName)).package.metadata
        [void]$notices.AppendLine()
        [void]$notices.AppendLine($dep.Name+' · '+$meta.authors+' · '+$meta.copyright)
        [void]$notices.AppendLine('https://www.nuget.org/packages/'+$parts[0]+'/'+$parts[1])
        [void]$notices.AppendLine([string]$meta.license.InnerText)
        foreach ($file in (Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -match '^(LICENSE|OSMFEULA|THIRD-PARTY-NOTICES)' })) {
            [void]$notices.AppendLine([IO.File]::ReadAllText($file.FullName))
        }
    }
    [void]$notices.AppendLine([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Apache-2.0.txt')))
    [void]$notices.AppendLine("Everkinetic — оригинальные иллюстрации, без изменений, CC BY-SA 4.0. https://creativecommons.org/licenses/by-sa/4.0/")
    [void]$notices.AppendLine('https://github.com/everkinetic/data/tree/446bb9a3d0c3beb6b84f7c9d77dfc8af707a2ab6/src/images-web')
    [void]$notices.AppendLine([IO.File]::ReadAllText((Join-Path $root 'src/IronLog.Core/Assets/Everkinetic-LICENSE.md')))
    $noticePath = Join-Path $payload 'ThirdPartyNotices.txt'
    [IO.File]::WriteAllText($noticePath,$notices.ToString())
    $zip = Join-Path $outDir 'IronLog-0.6.0-win-x64.zip'
    Compress-Archive -LiteralPath @((Join-Path $payload 'IronLog.exe'), $noticePath) -DestinationPath $zip -Force -CompressionLevel Fastest
    $msi = Join-Path $outDir 'IronLog-0.6.0-win-x64.msi'
    $intermediate = [IO.Directory]::CreateDirectory((Join-Path $root '.work/wix')).FullName
    & $Wix build 'packaging/IronLog.wxs' -arch x64 -d "Payload=$payload" -intermediateFolder $intermediate -pdbtype none -o $msi
    if ($LASTEXITCODE) { throw 'Не удалось собрать установщик MSI.' }
    Get-FileHash -LiteralPath @($zip,$msi) -Algorithm SHA256 | Select-Object Path, Hash
}
finally { Pop-Location }
