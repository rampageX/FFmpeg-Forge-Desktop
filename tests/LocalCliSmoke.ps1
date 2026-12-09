param([Parameter(Mandatory=$true)][string]$FFmpeg,[Parameter(Mandatory=$true)][string]$Root)
$ErrorActionPreference='Stop'
$cli=(Resolve-Path dist/forge.exe).Path
New-Item -ItemType Directory -Force -Path $Root | Out-Null
$src=Join-Path $Root 'local & 中文 (100%).mkv'
& $FFmpeg -hide_banner -nostdin -loglevel error -y -f lavfi -i 'testsrc2=size=160x96:rate=25' -f lavfi -i 'anullsrc=r=48000:cl=stereo' -t 4 -c:v ffv1 -c:a pcm_s16le -color_range tv -colorspace bt709 -color_trc bt709 -color_primaries bt709 $src
if($LASTEXITCODE -ne 0){throw 'CLI fixture failed'}
function Call-Cli([string[]]$Arguments,[int[]]$Expected){
    $stderr=Join-Path $Root 'cli-stderr.txt'
    $lines=@(& $cli @Arguments 2>$stderr)
    $code=$LASTEXITCODE
    if($code -notin $Expected){throw "CLI exit $code not in $Expected : $($Arguments -join ' '); $(Get-Content -Raw $stderr)"}
    if($code -eq 3 -or $code -eq 2 -and $lines.Count -eq 0){
        if(-not (Get-Content -Raw $stderr)){throw 'Failure did not explain itself on stderr'}
    }
    return @{Code=$code;Text=($lines -join "`n")}
}
$h=Call-Cli @('help') @(0)
if($h.Text -notmatch 'forge info' -or $h.Text -match 'forge server'){throw 'Help scope wrong'}
$info=Call-Cli @('info',$src,'--ffmpeg',$FFmpeg) @(0)
$j=$info.Text|ConvertFrom-Json
if($j.video.width -ne 160 -or $j.audio.sample_rate -ne 48000 -or [Math]::Abs($j.duration-4) -gt .05 -or $j.inventory.streams.Count -ne 2){throw 'Technical inventory mismatch'}
$s=Call-Cli @('scenes',$src,'--threshold','10','--min','0.5','--ffmpeg',$FFmpeg) @(0)
if(($s.Text|ConvertFrom-Json).tool -ne 'scenes'){throw 'Scene JSON failed'}
$s=Call-Cli @('silence',$src,'--db','-40','--min','0.8','--ffmpeg',$FFmpeg) @(0)
$j=$s.Text|ConvertFrom-Json
if($j.silences.Count -ne 1 -or [Math]::Abs($j.silences[0].end-4) -gt .05){throw 'Silence result mismatch'}
$s=Call-Cli @('crop',$src,'--ffmpeg',$FFmpeg) @(0)
if(($s.Text|ConvertFrom-Json).tool -ne 'crop'){throw 'Crop JSON failed'}
$s=Call-Cli @('report',$src,'--json','--ffmpeg',$FFmpeg) @(0)
$j=$s.Text|ConvertFrom-Json
if(-not(Test-Path -LiteralPath $j.output)){throw 'Report missing'}
$report=Get-Content -LiteralPath $j.output -Raw|ConvertFrom-Json
if(-not $report.measurements){throw 'Measured report missing'}
$s=Call-Cli @('check',$src,'--profile','0','--ffmpeg',$FFmpeg) @(1,2)
$j=$s.Text|ConvertFrom-Json
if(-not $j.measurements){throw 'Screening JSON missing'}
$null=Call-Cli @('profiles') @(0)
$null=Call-Cli @('server') @(2)
$null=Call-Cli @('scenes',$src,'--threshold','NaN','--ffmpeg',$FFmpeg) @(2)
$null=Call-Cli @('info',$src,'--bad','x','--ffmpeg',$FFmpeg) @(2)
$null=Call-Cli @('info','https://example.invalid/test.mkv','--ffmpeg',$FFmpeg) @(2)
$fake=Join-Path $Root 'disguised.mkv'
Set-Content -LiteralPath $fake -Encoding ascii -Value @('#EXTM3U','#EXT-X-VERSION:3','#EXT-X-TARGETDURATION:4','#EXTINF:4,','http://127.0.0.1:9/segment.ts','#EXT-X-ENDLIST')
$null=Call-Cli @('info',$fake,'--ffmpeg',$FFmpeg) @(3)
Write-Host 'PASS: real console help/info/scenes/silence/crop/report/check, UTF-8 JSON, measured output, failure exit codes and local-only media gate'

# Every assertion passed; do not propagate the deliberately nonzero last child exit code.
exit 0
