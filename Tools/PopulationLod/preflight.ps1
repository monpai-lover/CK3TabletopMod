#requires -Version 7.0
# Fast checks only. Use run.ps1 for timing inside WorldBox and for actual saves.
[CmdletBinding()]
param(
    [string]$Managed='D:\SteamLibrary\steamapps\common\worldbox\worldbox_Data\Managed',
    [string]$JsonDll="$env:USERPROFILE\.nuget\packages\newtonsoft.json\13.0.3\lib\net45\Newtonsoft.Json.dll",
    [string]$ModDll,
    [string]$Publicized,
    [switch]$SkipWriter
)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $PSScriptRoot).Parent.Parent.FullName
if (!$ModDll) { $ModDll=Join-Path $root 'bin\Release\net48\CK3TabletopMod.dll' }

function Test-ResidentCode([string]$Part,[string]$File,[string]$Imports,[string]$Class) {
    $code=$Imports+[Environment]::NewLine+(Get-Content -LiteralPath "$PSScriptRoot\Test$Part.cs.txt" -Raw)
    $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\$File.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
    if ($Part -eq 'Chronicle') {
        $code+=[Environment]::NewLine+(Get-Content -LiteralPath "$root\Code\Population\ResidentDigits.cs" -Raw)
        $code=$code.Replace('CK3TabletopMod','ChronicleChecks')
    }
    if ($Part -eq 'Blast') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace BlastTests')
    }
    if ($Part -eq 'SpriteBands') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace SpriteBandTests')
    }
    if ($Part -eq 'Trails') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace TrailChecks')
    }
    if ($Part -eq 'Acres') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace AcreChecks')
    }
    if ($Part -eq 'Ray') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace RayChecks')
    }
    if ($Part -eq 'Vocabulary') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace VocabularyChecks')
    }
    if ($Part -eq 'Cover') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace ShelterTests')
    }
    if ($Part -eq 'Distance') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3DistanceTests')
    }
    if ($Part -eq 'StatRows') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace StatTests')
    }
    if ($Part -eq 'Housing') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\ResidentTenants.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
        $code=$code.Replace('namespace CK3TabletopMod','namespace HousingTests')
    }
    if ($Part -eq 'TileLists') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace ListSwapTests')
    }
    if ($Part -eq 'Favorites') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3FavoriteTests')
    }
    if ($Part -eq 'Viewport') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3ViewTests')
    }
    if ($Part -eq 'Shore') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace ShoreTests')
    }
    if ($Part -eq 'Crops') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3CropTests')
    }
    if ($Part -eq 'Roster') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3RosterTests')
    }
    if ($Part -eq 'Claims') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace ClaimTests')
    }
    if ($Part -eq 'Buffers') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace BufferTests')
    }
    if ($Part -eq 'Slots') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace BuildingSequenceTests')
    }
    if ($Part -eq 'Tenants') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace TenantChecks')
    }
    if ($Part -eq 'Flash') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace FlashChecks')
    }
    if ($Part -eq 'Crowd') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CrowdCheck')
    }
    if ($Part -eq 'Entries') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace EntryCheck')
    }
    if ($Part -eq 'Lineage') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace LineageTests')
    }
    if ($Part -in 'KinArchive','KinLinks') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\CK3KinIndex.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
    }
    if ($Part -eq 'KinArchive') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace ArchiveTests')
    }
    if ($Part -eq 'KinLayout') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\CK3Pedigree.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
        $code=$code.Replace('namespace CK3TabletopMod','namespace TreeLayoutTests')
    }
    if ($Part -eq 'Materials') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace MaterialsTests')
    }
    if ($Part -eq 'Council') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CouncilTests')
    }
    if ($Part -eq 'BattleRanks') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3BattleTests')
    }
    if ($Part -eq 'Muster') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace MusterTest')
    }
    if ($Part -eq 'Candidates') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CandidateCheck')
    }
    if ($Part -eq 'Nearby') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace LocalSiteTests')
    }
    if ($Part -eq 'Post') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace PostTests')
    }
    if ($Part -eq 'Anchors') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace AnchorTests')
    }
    if ($Part -eq 'Motion') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace MotionTest')
    }
    if ($Part -eq 'Borders') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\ResidentDistanceOrder.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
        $code=$code.Replace('namespace CK3TabletopMod','namespace BorderTests')
    }
    if ($Part -eq 'Calendar') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3CalendarTests')
    }
    if ($Part -eq 'Camp') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3CampFixture')
    }
    if ($Part -eq 'Storage') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\ResidentMortality.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
    }
    if ($Part -eq 'Mortality') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace MortalityTests')
    }
    if ($Part -eq 'Counts') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3Counts')
    }
    if ($Part -eq 'Siege') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\ResidentOccupationInk.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
        $code=$code.Replace('namespace CK3TabletopMod','namespace SiegeTest')
    }
    if ($Part -eq 'Meta') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3MetaChecks')
    }
    if ($Part -eq 'Handles') {
        $code=$code.Replace('namespace CK3TabletopMod','namespace CK3HandleTests')
    }
    if ($Part -eq 'Storage') {
        $code+=[Environment]::NewLine+((Get-Content -LiteralPath "$root\Code\Population\ResidentHandles.cs" -Raw) -replace '(?m)^using [^;\r\n]+;\r?$','')
    }
    Add-Type -TypeDefinition $code
    $type=$Class -as [type]
    $type::Check()
}

Push-Location -LiteralPath $PSScriptRoot
try {
    python -B -m unittest -v test_tools
    if ($LASTEXITCODE) { throw 'Python fixture or archive checks failed' }
    $menu=Get-Content -Raw -LiteralPath "$root\default_config.json" | ConvertFrom-Json -AsHashtable
    $callbacks=Get-Content -Raw -LiteralPath "$root\Code\TabletopConfig.cs"
    $options=@($menu.CK3TabletopGeneral | Where-Object Id -like 'CK3TT_POPULATION_*')
    if ($options.Count -ne 3) { throw 'Missing population switch' }
    foreach ($opt in $options) {
        $key=$opt.Id
        $method=($opt.Callback -split ':')[-1]
        if ($opt.Type -ne 'SWITCH' -or !$opt.BoolVal -or !$callbacks.Contains("public static void $method(bool value)")) {
            throw "Check $key callback and default"
        }
        foreach ($language in 'ch','cz','en') {
            $text=Get-Content -Raw -LiteralPath "$root\Locales\$language.json" | ConvertFrom-Json -AsHashtable
            if (!$text[$key] -or !$text["$key Description"]) { throw "Missing $language text for $key" }
        }
    }
    'PASS configuration, 3 callbacks and all labels'
    Test-ResidentCode Viewport ResidentViewport '' CK3ViewTests.VisibleTest
    Test-ResidentCode Blast ResidentBlastLosses '' BlastTests.Checks
    Test-ResidentCode Ray ResidentRay '' RayChecks.RayTests
    Test-ResidentCode SpriteBands ResidentSpriteBands '' SpriteBandTests.CheckBands
    Test-ResidentCode Trails ResidentTrails '' TrailChecks.TrailsTest
    Test-ResidentCode Acres ResidentAcres '' AcreChecks.VerifyFields
    Test-ResidentCode Vocabulary ResidentVocabulary '' VocabularyChecks.VocabularyTests
    Test-ResidentCode Cover ResidentShelterTable '' ShelterTests.CoverTests
    $matchesFound=@(Get-ChildItem -File "$root\Code\Population\*.cs" |Select-String -Pattern '\[HarmonyPatch\(typeof\(City\),\s*"sortZonesByDistanceToCenter"\)\]')
    if($matchesFound.Count -ne 1){ throw "Expected exactly one CK3 city distance sort, got $($matchesFound.Count)" }
    'PASS one city sort'
    Test-ResidentCode Distance ResidentDistanceOrder '' CK3DistanceTests.DistrictTests
    Test-ResidentCode Zones ResidentZoneOrder '' ZoneTests
    Test-ResidentCode Prepared ResidentPrepared '' PreparedTests
    Test-ResidentCode Palette ResidentPalette '' PaletteTests
    Test-ResidentCode WarmTables ResidentWarmTables '' WarmTableTests
    Test-ResidentCode SaveJob ResidentSaveJob '' SaveJobTests
    Test-ResidentCode Digits ResidentDigits '' NumberTests
    Test-ResidentCode Chronicle ResidentChronicle '' ChronicleTests
    Test-ResidentCode StatRows ResidentStatRows '' StatTests.VerifyRows
    Test-ResidentCode TileLists ResidentTileLists '' ListSwapTests.TileChecks
    Test-ResidentCode Housing ResidentHousing '' HousingTests.Checks
    Test-ResidentCode Index ResidentIndex '' IndexTests
    Test-ResidentCode Cursor ResidentCursor '' CursorTests
    Test-ResidentCode Camp ResidentCampClasses '' CK3CampFixture.CampFixture
    Test-ResidentCode Mortality ResidentMortality '' MortalityTests.CheckMortality
    Test-ResidentCode Handles ResidentHandles '' CK3HandleTests.HandleCheck
    Test-ResidentCode Storage ResidentStorage '' StorageTests
    Test-ResidentCode Favorites ResidentFavorites '' CK3FavoriteTests.FavoriteChecks
    Test-ResidentCode Spread ResidentSpread '' SpreadTests
    Test-ResidentCode Crops ResidentVegetation '' CK3CropTests.CropTest
    Test-ResidentCode Shore ResidentCoast '' ShoreTests.Reference
    Test-ResidentCode Roster ResidentRoster '' CK3RosterTests.RosterCheck
    Test-ResidentCode Anchors ResidentAnchors '' AnchorTests.VerifyAnchors
    Test-ResidentCode Motion ResidentMotion '' MotionTest.CheckMotion
    Test-ResidentCode Borders ResidentBorders '' BorderTests.BorderCheck
    Test-ResidentCode Counts ResidentSaveCounts '' CK3Counts.CountsCheck
    Test-ResidentCode Calendar ResidentCalendar '' CK3CalendarTests.QueueTest
    Test-ResidentCode Headroom ResidentHeadroom '' HeadroomChecks
    Test-ResidentCode Workers ResidentWorkers 'using System.Runtime.ExceptionServices;' StreetWorkerTests
    Test-ResidentCode ReaderLife ResidentReaderLife '' ReaderLifeTests
    Test-ResidentCode PixelBuffer ResidentPixelBuffer '' PreviewBufferTest
    Test-ResidentCode PreviewRows ResidentPreviewRows '' PreviewRowsTest
    Test-ResidentCode Depth ResidentSurfaceDepth 'using System.Runtime.CompilerServices;' DepthTest
    Test-ResidentCode ClosedNodes ResidentClosedNodes '' StepTest.CleanSteps
    Test-ResidentCode Slots ResidentBuildingSlots '' BuildingSequenceTests.VerifySlots
    Test-ResidentCode Tenants ResidentTenants '' TenantChecks.CheckTenants
    Test-ResidentCode Flash ResidentFlashRegions '' FlashChecks.Compare
    Test-ResidentCode Crowd ResidentCrowd '' CrowdCheck.ScreenLimit
    Test-ResidentCode Entries ResidentEntries '' EntryCheck.Validate
    Test-ResidentCode Lineage '../CK3Pedigree' '' LineageTests.VerifyRoots
    Test-ResidentCode KinArchive '../CK3KinArchive' '' ArchiveTests.VerifyArchive
    # Measure on the mod's target runtime in its own fresh process.
    # An Add-Type runspace occasionally charges unrelated allocations to
    # this counter. Keep the same 2000 writes, 512 B limit and negative cases.
    $literalCsc=if($IsWindows){Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'}
    if($literalCsc -and (Test-Path -LiteralPath $literalCsc -PathType Leaf)){
        $literalExe=Join-Path ([IO.Path]::GetTempPath()) ('CK3Literal-'+[guid]::NewGuid().ToString('N')+'.exe')
        try {
            & $literalCsc /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$literalExe" "$PSScriptRoot\TestLiteral.cs.txt" "$root\Code\Population\ResidentLiteral.cs"
            if ($LASTEXITCODE) { throw 'Literal test failed to build' }
            & $literalExe
            if ($LASTEXITCODE) { throw 'Literal writer test failed' }
        } finally {
            if (Test-Path -LiteralPath $literalExe -PathType Leaf) { Remove-Item -LiteralPath $literalExe }
        }
    } else {
        Test-ResidentCode Literal ResidentLiteral '' CK3TabletopMod.CheckLiteral
    }
    Test-ResidentCode HistoryStrings ResidentHistoryStrings '' CK3TabletopMod.HistoryTests
    Test-ResidentCode KinLinks '../CK3KinLinks' '' CK3TabletopMod.CheckLinks
    Test-ResidentCode KinWords '../CK3KinRelations' '' CK3TabletopMod.CheckKinWords
    Test-ResidentCode Inherit '../CK3KinNames' '' CK3TabletopMod.CheckInherit
    Test-ResidentCode KinLayout '../CK3KinLayout' '' TreeLayoutTests.LayoutChecks
    Test-ResidentCode Materials ResidentMaterials '' MaterialsTests.Tests
    Test-ResidentCode Council ResidentCouncil '' CouncilTests.Tests
    Test-ResidentCode Muster ResidentFormation '' MusterTest.Tests
    Test-ResidentCode BattleRanks BattleRanks '' CK3BattleTests.FormationTests
    Test-ResidentCode Candidates ResidentCandidates '' CandidateCheck.Verify
    Test-ResidentCode RenderSlices ResidentRenderSlices '' CK3TabletopMod.CheckSlices
    Test-ResidentCode Nearby ResidentNearby '' LocalSiteTests.LocalTests
    Test-ResidentCode Post ResidentPost '' PostTests.CheckPost
    Test-ResidentCode Decision ResidentDecisionBuffers '' DecisionRangeTests
    Test-ResidentCode Forage ResidentForageList '' ForageListTests
    Test-ResidentCode Removals ResidentRemovals 'using System.Reflection;' OrderedRemovalChecks
    Test-ResidentCode SlotOrder ResidentSlotList '' SlotOrderChecks
    Test-ResidentCode Buffers ResidentBuffers '' BufferTests.CheckBuffers
    Test-ResidentCode Meta ResidentMetaLists '' CK3MetaChecks.MetaCheck
    Test-ResidentCode Claims ResidentClaims '' ClaimTests.CheckClaims
    Test-ResidentCode Siege ResidentSiegeMask '' SiegeTest.CheckSiege
    Test-ResidentCode Pacing ResidentTimer 'using System.Runtime.InteropServices;' PacingTests
    if (!$SkipWriter) {
        & "$PSScriptRoot\TestXia.ps1" -ModDll $ModDll
        if (!$Publicized) {
            $Publicized=Join-Path (Split-Path -Parent $Managed) 'StreamingAssets\mods\NML\Assembly-CSharp-Publicized.dll'
        }
        $gameReference=(Resolve-Path -LiteralPath $Publicized).Path
        # Use NML's game reference to mirror the visibility of native tables.
        # Use the Windows CLR's normal Newtonsoft.Json assembly for this host.
        # Validate Unity's own serializer separately with "-Extra writer".
        $clr=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
        $scratch=Join-Path $env:TEMP ('CK3Writer-'+[guid]::NewGuid().ToString('N'))
        $runtime=Join-Path $scratch 'section.runtimeconfig.json'
        $jsonCore=Join-Path (Split-Path -Parent (Split-Path -Parent $JsonDll)) 'net6.0/Newtonsoft.Json.dll'
        New-Item -Path $scratch -ItemType Directory | Out-Null
        $exe=Join-Path $scratch 'writer-test.exe'
        $json=Join-Path $scratch 'Newtonsoft.Json.dll'
        $comparison=Join-Path $scratch 'native-extensions.json'
        try {
            Copy-Item -LiteralPath $JsonDll -Destination $json
            & "$clr\csc.exe" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" "/reference:$gameReference" "/reference:$Managed\C5.dll" "/reference:$json" "/reference:$clr\netstandard.dll" "$PSScriptRoot\TestWriter.cs.txt"
            if ($LASTEXITCODE) { throw 'Writer test failed to build' }
            $dll=(Resolve-Path -LiteralPath $ModDll).Path
            $game=(Resolve-Path -LiteralPath $Managed).Path
            & $exe $game $dll (Join-Path $game 'Assembly-CSharp.dll') $comparison
            if ($LASTEXITCODE) { throw 'Native writer test failed' }
            & $exe $game $dll $gameReference $comparison compare
            if ($LASTEXITCODE) { throw 'Mod extension table comparison failed' }
            # Some game interfaces referenced by CityResources use default
            # interface methods, which require a modern CLR for reflection.
            if (!(Test-Path -LiteralPath $jsonCore)) { throw "Need the net6.0 build of Newtonsoft.Json at $jsonCore" }
            Copy-Item -LiteralPath $jsonCore -Destination $json -Force
            '{"runtimeOptions":{"tfm":"net6.0","rollForward":"LatestMajor","framework":{"name":"Microsoft.NETCore.App","version":"6.0.0"}}}' |
                Set-Content -LiteralPath $runtime -Encoding utf8
            & dotnet exec --runtimeconfig $runtime $exe $game $dll (Join-Path $game 'Assembly-CSharp.dll') sections
            if ($LASTEXITCODE) { throw 'Native snapshot data comparison failed' }
            & dotnet exec --runtimeconfig $runtime $exe $game $dll $gameReference pages
            if ($LASTEXITCODE) { throw 'Independent actor data comparison failed' }
        } finally {
            foreach ($f in $exe,$json,$comparison,$runtime) {
                if (Test-Path -LiteralPath $f -PathType Leaf) { Remove-Item -LiteralPath $f }
            }
            if (!(Get-ChildItem -LiteralPath $scratch -Force)) { Remove-Item -LiteralPath $scratch }
        }
    }
} finally {
    Pop-Location
}

$reunionSource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../Code/CavalryReunion.cs'))
$reunionTests = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestReunion.cs.txt')).Replace('using System;','')
Add-Type -TypeDefinition ($reunionSource + [Environment]::NewLine + $reunionTests)
[CK3TabletopMod.ReunionCases]::Check()

$riderSource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../Code/RiderClearance.cs'))
$riderTests = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestRiderClearance.cs.txt')).Replace('using System;','')
Add-Type -TypeDefinition ($riderSource + [Environment]::NewLine + $riderTests)
[CK3TabletopMod.RiderClearanceCases]::Check()

$patrolSource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../Code/PatrolSight.cs'))
$patrolTests = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestPatrol.cs.txt'))
Add-Type -TypeDefinition (("using System;"+[Environment]::NewLine)+$patrolSource + [Environment]::NewLine + $patrolTests.Replace('using System;',''))
[CK3TabletopMod.PatrolCases]::Check()

$seedWalkSource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../Code/Population/ResidentSeedWalk.cs'))
$seedWalkTests = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestSeedWalk.cs.txt')).Replace('using System;','')
Add-Type -TypeDefinition ($seedWalkSource + [Environment]::NewLine + $seedWalkTests)
[CK3TabletopMod.SeedWalkCases]::Check()
