#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Name,
    [Parameter(Mandatory)][string]$Lab,
    [ValidateRange(1,850)][int]$Secs=15,
    [ValidateRange(1,120)][int]$Warm=5,
    [ValidateRange(0,120)][int]$FirstWarm=0,
    [int]$Cap=-1,
    [ValidateSet(1,5)][int]$Speed=1,
    [ValidateRange(1,4)][int]$Phases=4,
    [ValidateSet(0,1)][int]$Require=0,
    [ValidateSet(0,1)][int]$Save=0,
    [ValidateRange(1,99)][int]$Slot=1,
    [ValidateRange(0,2147483647)][int]$Min=100000,
    [ValidateRange(0,2147483647)][int]$MinResidents=0,
    [ValidateRange(640,8192)][int]$Width=1920,
    [ValidateRange(480,8192)][int]$Height=1080,
    [ValidateRange(0,2)][int]$Test=0,
    [ValidateSet('','army','formation','reader','casualties','fireindex','traits','routes','emptytown','decisions','shuffle','queries','seek','materials','stats','ledger','family','tiers','varied','kin','roster','palette','preview','pairs','streets','safety','autosave','scheduled','delayed','pairtimer','seasons','dispatch','writer','migration','exile','refuge','switch','handoff','jobs','items','visibility','links','fields','housing','coast','grid','parents','actors','gear','gearread','pending','lineage','lifetime','liferead')][string]$Extra='',
    [long]$OwnerId=-1,
    [long]$ItemId=-1,
    [switch]$Baseline,
    [switch]$Circuit,
    [switch]$CloseOnly,
    [switch]$AuditReload,
    [ValidateRange(0,2)][int]$Profile=0,
    [string]$ModRoot,
    [ValidateRange(0,4096)][int]$LoadReserveMiB=0,
    [switch]$Wait
)
$ErrorActionPreference='Stop'
if ($Cap -ne -1 -and $Cap -lt 1) { throw 'Cap must be positive or -1 for uncapped' }
if ($CloseOnly -and !$Circuit) { throw 'Use -CloseOnly with -Circuit' }
if ($Circuit) { $Phases=1 }
if ($AuditReload -and ($Extra -ne 'ledger' -or $Test -ne 1 -or !$Require -or $Save -or $Phases -ne 1)) { throw 'Use -AuditReload with -Extra ledger -Require 1 -Test 1 and a single phase, without -Save' }
if ($MinResidents -gt 0 -and !$Require) { throw 'MinResidents requires LOD and full population checks' }
if ($Baseline -and ($Test -or $Require -or $ModRoot)) { throw 'Baseline needs the unmodified mod backup' }
if ($Test -eq 2 -and $Require) { throw 'Cannot require the ledger when it is off' }
if ($Extra -eq 'casualties' -and ($Save -or $Phases -ne 1 -or !$Test)) { throw 'Use -Test 1 and a single phase, without -Save, for the post-sample casualty check' }
if ($Extra -eq 'gearread' -and ($OwnerId -lt 0 -or $ItemId -lt 0)) { throw 'Specify -OwnerId and -ItemId from the gear run' }
if ($Extra -eq 'links' -and !$Save) { throw 'Partner regression needs -Save 1' }
if ($Extra -eq 'pairtimer' -and ($Secs -lt 62 -or $Secs -gt 240 -or $Phases -ne 1)) { throw 'Use one phase, 62 to 240 seconds, for two short timer saves' }
if ($Extra -eq 'seasons' -and ($Secs -lt 630 -or $Secs -gt 850 -or $Phases -ne 1 -or $Cap -ne 60)) { throw 'Use -Cap 60 and a single phase of 630 to 850 seconds for two native timer saves' }
if ($Extra -eq 'delayed' -and ($Secs -lt 25 -or $Secs -gt 240 -or $Phases -ne 1)) { throw 'Use one phase for a short timer test' }
if ($Extra -eq 'scheduled' -and ($Secs -lt 310 -or $Secs -gt 570 -or $Phases -ne 1)) { throw 'Use a single phase of 310 to 570 s for one scheduled autosave' }
if ($Extra -eq 'autosave' -and ($Secs -lt 6 -or $Phases -ne 1)) { throw 'Use a single phase of at least 6 s for autosave' }
if ($Extra -and $Test -ne 1) { throw 'Use -Test 1 for validation suites' }
if (Get-Process -Name worldbox -ErrorAction SilentlyContinue) { throw 'WorldBox is already running' }
$Lab=(Resolve-Path -LiteralPath $Lab).ProviderPath.TrimEnd('\')
$game=Join-Path $Lab 'game'
$target=Join-Path $game 'Mods\CK3TabletopMod'
$mod=if ($Baseline) { Join-Path $Lab 'backup\CK3TabletopMod' }
     elseif ($ModRoot) { (Resolve-Path -LiteralPath $ModRoot).ProviderPath.TrimEnd('\') }
     else { (Get-Item -LiteralPath $PSScriptRoot).Parent.Parent.FullName }
$folder=Join-Path $Lab "runs\$Name"
if ($mod -eq $target -or (Test-Path -LiteralPath $folder)) { throw 'Use separate source and a fresh run name' }
foreach ($path in @($Lab,$game,"$game\Mods",$target,"$target\Code","$game\worldbox_Data","$Lab\runs")) {
    $item=Get-Item -LiteralPath $path
    if (!$item.PSIsContainer -or $item.LinkType -or $item.FullName -ne $path) {
        throw "Expected a normal, isolated directory at $path"
    }
}
if (Get-ChildItem -LiteralPath $target -Recurse -Force -Attributes ReparsePoint) {
    throw 'Do not use links into a real mod'
}
$info=Get-Content -LiteralPath "$game\worldbox_Data\app.info"
if ($info[0] -cne 'mkarpenko' -or $info[-1] -cne 'CK3Bench') { throw 'Expected an isolated CK3Bench copy' }
$saves=Join-Path $env:USERPROFILE 'AppData\LocalLow\mkarpenko\CK3Bench\saves'
$slots=if ($Extra -eq 'switch') { @($Slot,2) } else { @($Slot) }
foreach ($n in $slots) {
    $compressed=Test-Path -LiteralPath "$saves\save$n\map.wbox" -PathType Leaf
    $plain=Test-Path -LiteralPath "$saves\save$n\map.wbax" -PathType Leaf
    if ($compressed -eq $plain) { throw "Expected one CK3Bench map file in save$n" }
}
if ($Extra -in @('autosave','scheduled','delayed','pairtimer','seasons')) {
    $auto=Join-Path (Split-Path -Parent $saves) 'autosaves'
    if ((Test-Path -LiteralPath $auto) -and
        ((Get-Item -LiteralPath $auto).LinkType -or
        (Get-ChildItem -LiteralPath $auto -Recurse -Force -Attributes ReparsePoint))) {
        throw "Expected a normal autosave directory in CK3Bench"
    }
}
foreach ($path in @("$mod\Code","$mod\mod.json","$mod\Locales","$mod\default_config.json","$game\worldbox.exe")) {
    if (!(Test-Path -LiteralPath $path)) { throw "Missing $path" }
}
if (!(Test-Path -LiteralPath "$mod\Code\Main.cs") -or
    (Test-Path -LiteralPath "$mod\Code\Benchmark.cs") -or
    (Test-Path -LiteralPath "$mod\Code\Validation.cs")) { throw 'Select a clean CK3TabletopMod source' }
if (!('CK3TestDesktop' -as [type])) {
    Add-Type -TypeDefinition (Get-Content -LiteralPath "$PSScriptRoot\TestDesktop.cs.txt" -Raw)
}
$out=(New-Item -ItemType Directory -Path $folder).FullName
$old=(Resolve-Path -LiteralPath "$target\Code").ProviderPath
if ($old -ne "$Lab\game\Mods\CK3TabletopMod\Code" -or $out -ne "$Lab\runs\$Name") { throw 'Unsafe archive path' }
# Preserve the entire previous code directory. The shipping mod is only ever read.
Move-Item -LiteralPath $old -Destination "$out\previous-Code"
Copy-Item -LiteralPath "$mod\Code" -Destination $target -Recurse
Copy-Item -LiteralPath "$PSScriptRoot\Benchmark.cs.txt" -Destination "$target\Code\Benchmark.cs"
if ($Test -eq 1) {
    # Validation compiles into the same assembly as the candidate. A source
    # comparison needs its own private API, even with the same frame probe.
    $validation = Join-Path $mod 'Tools\PopulationLod\Validation.cs.txt'
    if (!(Test-Path -LiteralPath $validation -PathType Leaf)) {
        $validation = Join-Path $PSScriptRoot 'Validation.cs.txt'
    }
    Copy-Item -LiteralPath $validation -Destination "$target\Code\Validation.cs"
}
$resources=Join-Path $target 'GameResources'
if (Test-Path -LiteralPath $resources) {
    Move-Item -LiteralPath $resources -Destination "$out\previous-GameResources"
}
if (Test-Path -LiteralPath "$mod\GameResources") {
    Copy-Item -LiteralPath "$mod\GameResources" -Destination $target -Recurse
}
# A lighting comparison must not inherit the last run's projection shaders.
$lighting='Data\CK3HouseLighting.bundle'
if (Test-Path -LiteralPath "$target\$lighting" -PathType Leaf) {
    Move-Item -LiteralPath "$target\$lighting" -Destination "$out\previous-CK3HouseLighting.bundle"
}
if (Test-Path -LiteralPath "$mod\$lighting" -PathType Leaf) {
    if (!(Test-Path -LiteralPath "$target\Data")) { New-Item -ItemType Directory -Path "$target\Data" | Out-Null }
    Copy-Item -LiteralPath "$mod\$lighting" -Destination "$target\$lighting"
}
foreach ($file in @('default_config.json','Locales','mod.json')) {
    Copy-Item -LiteralPath "$mod\$file" -Destination $target -Recurse -Force
}
# Hash the actual runtime copy before launch. Keep measurement code separate
# so the product manifest is directly comparable to an installed mod.
$code=[ordered]@{}
$instrumentation=[ordered]@{}
$parts=@('Code','Locales','default_config.json','mod.json')
if (Test-Path -LiteralPath $resources) { $parts+='GameResources' }
if (Test-Path -LiteralPath "$target\$lighting" -PathType Leaf) { $parts+=$lighting }
foreach ($part in $parts) {
    $entries=Get-ChildItem -LiteralPath (Join-Path $target $part) -Recurse -File | Sort-Object FullName
    foreach ($item in $entries) {
        $key=$item.FullName.Substring($target.Length+1)
        $hash=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        if ($key -in @('Code\Benchmark.cs','Code\Validation.cs')) { $instrumentation[$key]=$hash }
        else { $code[$key]=$hash }
    }
}
$maps=[ordered]@{}
foreach ($n in $slots) {
    $map=Get-ChildItem -LiteralPath "$saves\save$n" -File | Where-Object Name -in @('map.wbox','map.wbax')
    $maps["save$n/"+$map.Name]=(Get-FileHash -LiteralPath $map.FullName -Algorithm SHA256).Hash
}
$meta=[ordered]@{
    traceVersion=3; auditReload=$AuditReload.IsPresent; minResidents=$MinResidents; exitRequired=$Wait.IsPresent; speed=$Speed
    seconds=$Secs; warm=$Warm; firstWarm=$FirstWarm; width=$Width; height=$Height; cap=$Cap
    phases=$Phases; circuit=$Circuit.IsPresent; closeOnly=$CloseOnly.IsPresent; test=$Test; extra=$Extra; profile=$Profile
    minPopulation=$Min; requireLod=$Require; save=$Save; baseline=$Baseline.IsPresent
    maps=$maps; product=$code; probes=$instrumentation; ownerId=$OwnerId; itemId=$ItemId
}
$meta | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$out\inputs.json" -Encoding utf8
$vars=@{
    CK3TT_SPEED=$Speed; CK3TT_AUDIT_RELOAD=[int]$AuditReload.IsPresent; CK3TT_BENCH=$folder; CK3TT_SECONDS=$Secs; CK3TT_WARM=$Warm; CK3TT_CAP=$Cap; CK3TT_PHASES=$Phases
    CK3TT_FIRST_WARM=$FirstWarm; CK3TT_REQUIRE=$Require; CK3TT_SAVE=$Save; CK3TT_SLOT=$Slot; CK3TT_MIN=$Min; CK3TT_TEST=$Test
    CK3TT_OWNER_ID=$OwnerId; CK3TT_ITEM_ID=$ItemId
    CK3TT_PROFILE=$Profile; CK3TT_EXTRA=$Extra; CK3TT_CIRCUIT=[int]$Circuit.IsPresent; CK3TT_CLOSE_ONLY=[int]$CloseOnly.IsPresent; SteamAppId='1206560'; SteamGameId='1206560'
}
$prior=@{}
try {
    foreach ($key in $vars.Keys) {
        $prior[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,[string]$vars[$key])
    }
    $arguments="-screen-fullscreen 0 -screen-width $Width -screen-height $Height -force-d3d11 -no-single-instance -nologcrash -logFile ""$folder\Player.log"""
    $processId=[CK3TestDesktop]::Run($game,$arguments)
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
}
$processId | Set-Content -LiteralPath "$folder\pid.txt"
"$Name launched PID $processId"
if ($Wait) {
    # Keep a Windows handle through teardown. A PASS emitted immediately
    # before Application.Quit cannot certify a successful process exit.
    $running=Get-Process -Id $processId -ErrorAction Stop
    try {
        $null=$running.Handle
        $timeout=1000*(360 + $Phases*($Warm+$Secs))
        # Only the isolated process launched above may be cancelled, and
        # only before its first warm-up. Never interrupt an active sample
        # or an auto/manual save. Keep a nonzero exit and fail this run.
        if ($LoadReserveMiB -gt 0) {
            $watch=[Diagnostics.Stopwatch]::StartNew()
            $progress=Join-Path $folder 'run.log'
            while ($watch.ElapsedMilliseconds -lt $timeout -and !$running.WaitForExit(1500)) {
                if ((Test-Path -LiteralPath $progress) -and
                    (Select-String -LiteralPath $progress -Pattern '^(screen=|warm |start |end |FAIL|PASS)' -Quiet)) { break }
                $free=(Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory
                if ($free -ge $LoadReserveMiB*1024) { continue }
                if ($running.HasExited) { break }
                if ($running.Path -cne "$game\worldbox.exe" -or
                    [int](Get-Content -LiteralPath "$folder\pid.txt" -Raw) -ne $running.Id -or
                    (Get-Content -LiteralPath "$game\worldbox_Data\app.info")[-1] -cne 'CK3Bench') { break }
                if ((Test-Path -LiteralPath $progress) -and
                    (Select-String -LiteralPath $progress -Pattern '^(screen=|warm |start |end |FAIL|PASS)' -Quiet)) { break }
                # Atomically close admission before signalling low memory.
                # If the probe got here first, it is safe to sample and the
                # launch guard must leave the process alone for its lifetime.
                $gate=Join-Path $folder 'load-boundary.lock'
                try {
                    $owned=[IO.File]::Open($gate,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                    $owned.Dispose()
                } catch [IO.IOException] {
                    if(Test-Path -LiteralPath $gate -PathType Leaf){break}
                    throw
                }
                "Available commit during load: $free KiB, requested reserve: $LoadReserveMiB MiB" |
                    Set-Content -LiteralPath "$folder\load-pressure.txt" -Encoding utf8
                if (!$running.HasExited) { Stop-Process -InputObject $running -ErrorAction SilentlyContinue }
                break
            }
            $timeout=[Math]::Max(1,([long]$timeout-$watch.ElapsedMilliseconds))
        }
        if(!$running.WaitForExit([int]$timeout)){throw "CK3Bench timed out, PID $processId"}
        $status=$running.ExitCode
        $status | Set-Content -LiteralPath "$folder\exit.txt" -Encoding ascii
        if($null -eq $status -or $status -ne 0){throw "CK3Bench exited with status $status, PID $processId"}
    } finally {
        $running.Dispose()
    }
    $done=Get-Content -LiteralPath "$folder\done.txt" -Raw
    if (!$done.StartsWith('PASS')) { throw $done }
    if (Select-String -LiteralPath "$folder\Player.log" -Pattern 'error CS|Exception:|FAILED:|patch warning' -Quiet) {
        throw "Check $folder\Player.log for errors"
    }
    $done
}
