#Requires -Version 7.0
# Starts the two supplied portable releases against a NEW disposable database.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OldExe,
    [Parameter(Mandatory)][string]$NewExe,
    [Parameter(Mandatory)][string]$Python,
    [Parameter(Mandatory)][string]$Scratch
)
$ErrorActionPreference='Stop'
if((Get-Item -LiteralPath $OldExe).VersionInfo.FileVersion -ne '0.1.0.0' -or
   (Get-Item -LiteralPath $NewExe).VersionInfo.FileVersion -ne '0.2.0.0'){throw 'Expected portable 0.1.0 and 0.2.0.'}
if (Get-Process -Name Spira -ErrorAction SilentlyContinue | Where-Object {$_.Path -and $_.Path -ne "$env:ProgramFiles\Spira\Spira.exe"}) {throw 'Close existing portable instances before testing.'}
$folder=(New-Item -ItemType Directory -Path (Join-Path $Scratch ('UpgradeTest-'+[Guid]::NewGuid().ToString('N')))).FullName
$data=New-Item -ItemType Directory -Path "$folder\Data"
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $folder 'extracted'
'off'|Set-Content -LiteralPath "$data\close-to-tray.txt" -NoNewline -Encoding utf8NoBOM
'{"Seconds":5,"Days":7}'|Set-Content -LiteralPath "$data\settings.json" -NoNewline -Encoding utf8NoBOM
$run=0
foreach($version in @($OldExe,$NewExe,$OldExe)){
    $run++
    $exe="$folder\Spira.exe"
    Copy-Item -LiteralPath $version -Destination $exe -Force
    $p=Start-Process -FilePath $exe -WorkingDirectory $folder -PassThru -WindowStyle Hidden
    try {
        $null=$p.WaitForInputIdle(18000)
        Start-Sleep -Seconds 8
        $p.Refresh()
        if($p.HasExited -or !$p.Responding -or !$p.MainWindowTitle.StartsWith('Spira')){throw 'Application not ready.'}
        "Stage $run  $($p.MainWindowTitle)"
    } finally {
        if(!$p.HasExited -and $p.Path -eq $exe){
            $null=$p.CloseMainWindow()
            if(!$p.WaitForExit(9000)){Stop-Process -InputObject $p;throw 'Could not exit normally.'}
        }
    }
    if(Test-Path -LiteralPath "$data\last-error.log"){throw 'Check the test error log.'}
    @'
import pathlib,sqlite3,sys,json
folder=pathlib.Path(sys.argv[1])
db=sqlite3.connect((folder/'Data'/'telemetry.db').as_uri()+'?mode=ro',uri=True)
stage=int(sys.argv[2])
assert db.execute('pragma quick_check').fetchone()==('ok',)
rows=db.execute('select t,cpu,ram,period from samples order by t').fetchall()
assert rows and all(row[3]==5 for row in rows)
prev=folder/'expected.json'
if stage>1:
 old=json.loads(prev.read_text())
 assert len(rows)>len(old) and [list(row) for row in rows[:len(old)]]==old
 assert db.execute('select count(*) from links').fetchone()[0]>=1
else:
 assert db.execute("select count(*) from sqlite_master where name='links'").fetchone()[0]==0
prev.write_text(json.dumps(rows))
print('History checked:',len(rows),'samples')
'@ | & $Python - $folder $run
    if($LASTEXITCODE -ne 0){throw "Database check failed at stage $run"}
}
"PASS portable only. Test folder: $folder"
