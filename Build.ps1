[CmdletBinding()]
param([string]$WixPath="", [switch]$TestOnly, [switch]$PortableOnly)
$ErrorActionPreference="Stop"
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_ROLL_FORWARD='Major'
$version='0.3.1'
$out=Join-Path $PSScriptRoot 'artifacts'
$portable=Join-Path $out 'Portable'
$null=New-Item -ItemType Directory -Force -Path $out,$portable
function Assert-BuildResult { if ($LASTEXITCODE -ne 0) {throw "Build step returned $LASTEXITCODE"} }
dotnet restore src/Spira.csproj --locked-mode --source https://api.nuget.org/v3/index.json
Assert-BuildResult
if($TestOnly){
    dotnet build src/Spira.csproj -c Release --no-restore -p:DefineConstants=QA -v:q
    Assert-BuildResult
    $run=New-Item -ItemType Directory -Path (Join-Path $out ('Test-'+[DateTime]::Now.Ticks))
    $env:SPIRA_TEST_DIR=Join-Path $run.FullName 'Data'
    try {
        $p=Start-Process -FilePath "$PSScriptRoot\src\bin\Release\net10.0-windows\win-x64\Spira.exe" -WorkingDirectory $run.FullName -WindowStyle Hidden -ArgumentList '--self-test' -Wait -PassThru
        Get-Content -LiteralPath (Join-Path $run.FullName 'results.txt')
        if($p.ExitCode -ne 0){throw "Test failed. See $run"}
    } finally {Remove-Item Env:\SPIRA_TEST_DIR -ErrorAction SilentlyContinue}
    return
}
dotnet publish src/Spira.csproj -c Release --no-restore -o $portable -p:Version=$version -p:ContinuousIntegrationBuild=true -v:minimal
Assert-BuildResult
if(!(Test-Path -LiteralPath "$portable\Spira.exe") -or (Test-Path -LiteralPath "$portable\service.mode")){throw 'Wrong portable folder'}
$nugetRoot=(Get-Content 'src/obj/project.assets.json' -Raw | ConvertFrom-Json).packageFolders.PSObject.Properties.Name | Select-Object -First 1
$notice=Join-Path $portable 'NOTICE.txt'
@'
Spira
Microsoft .NET Runtime, Windows Desktop, Microsoft.Data.Sqlite, Microsoft.Extensions, System.Management and System.ServiceProcess.ServiceController
Copyright (c) .NET Foundation and contributors. Copyright (c) Microsoft Corporation. MIT.
PDFsharp-WPF 6.2.2: Copyright (c) 2025 empira. MIT, text below.
SQLitePCLRaw package family including e_sqlite3: Copyright 2014-2024 SourceGear, LLC. Apache License 2.0.
SQLite engine: public domain.
'@ | Set-Content -LiteralPath $notice -Encoding utf8
foreach($f in @('microsoft.netcore.app.runtime.win-x64/10.0.16/LICENSE.TXT','microsoft.netcore.app.runtime.win-x64/10.0.16/THIRD-PARTY-NOTICES.TXT','microsoft.windowsdesktop.app.runtime.win-x64/10.0.16/LICENSE')){
    Get-Content -LiteralPath (Join-Path $nugetRoot $f) -Raw -Encoding utf8 | Add-Content -LiteralPath $notice -Encoding utf8
}
Get-Content packaging/Apache-2.txt -Raw -Encoding utf8 | Add-Content -LiteralPath $notice -Encoding utf8
if($PortableOnly){return}
if(!$WixPath){
    $tools=Join-Path $out 'tools'
    $WixPath=Join-Path $tools 'wix.exe'
    if(!(Test-Path -LiteralPath $WixPath)){
        dotnet tool install wix --version 4.0.6 --tool-path $tools
        Assert-BuildResult
    }
}
& $WixPath build packaging/Spira.wxs -arch x64 -d "Version=$version" -d "Output=$portable" -intermediateFolder "$out\obj" -out "$out\Spira-$version-x64.msi"
Assert-BuildResult
