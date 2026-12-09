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

$out=Join-Path $Root 'converted output'
New-Item -ItemType Directory -Force -Path $out|Out-Null
$src2=Join-Path $Root 'second (copy).mkv'
Copy-Item -LiteralPath $src -Destination $src2
$hash=(Get-FileHash -LiteralPath $src).Hash
$c=Call-Cli @('convert',$src,$src2,'--format','mkv','--vcodec','ffv1','--out',$out,'--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
if($j.results.Count -ne 2 -or @($j.results|Where-Object status -ne 'ok').Count){throw 'Batch conversion result mismatch'}
foreach($row in $j.results){
    $v=(Call-Cli @('info',$row.output,'--ffmpeg',$FFmpeg) @(0)).Text|ConvertFrom-Json
    if($v.video.codec -ne 'ffv1' -or $v.audio.codec -ne 'flac' -or [Math]::Abs($v.duration-4) -gt .05){throw 'Batch lossless output mismatch'}
    if(-not (Test-Path -LiteralPath $row.output)){throw 'Batch output missing'}
}
$first=$j.results[0].output
$firstHash=(Get-FileHash -LiteralPath $first).Hash
$c=Call-Cli @('convert',$src,'--format','mkv','--vcodec','ffv1','--out',$out,'--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
if($j.results[0].output -eq $first -or (Get-FileHash -LiteralPath $first).Hash -ne $firstHash){throw 'Existing output overwritten'}
$c=Call-Cli @('convert',$src,'--format','mp3','--out',$out,'--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
$v=(Call-Cli @('info',$j.results[0].output,'--ffmpeg',$FFmpeg) @(0)).Text|ConvertFrom-Json
if($v.audio.codec -ne 'mp3' -or $v.video){throw 'Audio conversion mismatch'}
$c=Call-Cli @('convert',$src,'--format','mp4','--vcodec','h264','--quality','2','--out',$out,'--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
$v=(Call-Cli @('info',$j.results[0].output,'--ffmpeg',$FFmpeg) @(0)).Text|ConvertFrom-Json
if($v.video.codec -ne 'h264' -or $v.audio.codec -ne 'aac'){throw 'MP4 conversion mismatch'}
$null=Call-Cli @('convert',$src,'--format','mp4','--vcodec','ffv1','--ffmpeg',$FFmpeg) @(2)
$null=Call-Cli @('convert',$src,'--format','mkv','--vcodec','h264 -f null','--ffmpeg',$FFmpeg) @(2)
$null=Call-Cli @('convert',$src,$src,'--ffmpeg',$FFmpeg) @(2)
$null=Call-Cli @('convert',$src,'--out','\\invalid\share','--ffmpeg',$FFmpeg) @(2)
$c=Call-Cli @('thumbs',$src,'--count','2','--width','160','--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
if($j.outputs.Count -ne 2){throw 'Thumbnail count mismatch'}
foreach($f in $j.outputs){if(-not(Test-Path -LiteralPath $f)){throw 'Thumbnail missing'}}
$c=Call-Cli @('sheet',$src,'--cols','2','--rows','2','--tile','160','--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
if(-not(Test-Path -LiteralPath $j.output)){throw 'Sheet missing'}
$c=Call-Cli @('gif',$src,'--dur','1','--width','160','--fps','10','--ffmpeg',$FFmpeg) @(0)
$j=$c.Text|ConvertFrom-Json
$v=(Call-Cli @('info',$j.output,'--ffmpeg',$FFmpeg) @(0)).Text|ConvertFrom-Json
if($v.video.codec -ne 'gif' -or [Math]::Abs($v.duration-1) -gt .2){throw 'Animation mismatch'}
if((Get-FileHash -LiteralPath $src).Hash -ne $hash -or @(Get-ChildItem -LiteralPath $Root -Recurse -File -Filter '.forge-*').Count){throw 'Source changed or staging files leaked'}
Write-Host 'PASS: CLI batch FFV1/FLAC, H264/AAC, audio MP3, collision/codec/path refusal, thumbnails, contact sheet, GIF and source integrity'
# Every assertion passed; do not propagate the deliberately nonzero last child exit code.
exit 0
