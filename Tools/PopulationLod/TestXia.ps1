#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ModDll)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $PSScriptRoot).Parent.Parent.FullName
# Run the pure functions from the shipped build without starting Unity.
$mod=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $ModDll).Path))
$binding=$mod.GetType('CK3TabletopMod.CK3CultureBinding',$true)
$dynasty=$mod.GetType('CK3TabletopMod.CK3DynastySystem',$true)
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$allocate=$binding.GetMethod('ForFounder',$flags)
$allowed=$binding.GetMethod('Allows',$flags)
$species=$binding.GetMethod('ForStyle',$flags)
$style=$dynasty.GetMethod('ArchStyleToNamingStyle',$flags)
$arch=$dynasty.GetMethod('NamingStyleToArchStyle')
$names=@('EastAsia','Japanese','SEAsia','Western','Byzantine','MENA','Indian','Steppe')
$styles=@(0,4,7,1,2,3,6,5)
for($i=0;$i -lt $names.Count;$i++) {
    $s=$style.Invoke($null,@($i))
    $id=if($i -lt 3){'Xia'}else{'human'}
    if($s -ne $styles[$i] -or $i -ne $arch.Invoke($null,@($s)) -or $species.Invoke($null,@($s)) -cne $id) {
        throw "Invalid culture mapping for $($names[$i])"
    }
}
foreach($id in 'Xia','human','elf') {
    $pool=switch($id) { 'Xia' {0,4,7} 'human' {1,2,3,5,6} 'elf' {0..7} }
    $seen=@{}
    foreach($wanted in -1..8) {
        $valid=$pool -contains $wanted
        if($allowed.Invoke($null,@($id,$wanted)) -ne $valid){throw "Eligibility $id $wanted"}
        foreach($seed in 0..31) {
            $parameters=@($id,$wanted,[uint64]$seed)
            $assigned=$allocate.Invoke($null,$parameters)
            if($assigned -notin $pool -or ($valid -and $assigned -ne $wanted) -or
                $assigned -ne $allocate.Invoke($null,$parameters)){throw "Assignment $id $wanted $seed"}
            if($wanted -eq -1){$seen[$assigned]=$true}
        }
    }
    if($seen.Count -ne $pool.Count){throw "Unreachable culture for $id"}
}
$marks=Get-Content -LiteralPath "$root\Data\ck3_world_bookmarks.json" -Raw|ConvertFrom-Json -AsHashtable
$realms=$marks.bookmarks.Values.realms
if(!$realms.Count){throw 'No historical realms'}
foreach($r in $realms) {
    if($r.arch -cnotin $names){throw "Unknown architecture $($r.arch) in $($r.key)"}
}
"PASS Xia and human culture pools, deterministic inheritance, $($realms.Count) historical realm definitions"

$resources="$root\GameResources"
$skins=@('child','king','leader_1')
foreach($prefix in 'male','female','warrior'){foreach($i in 1..10){$skins+="$prefix"+"_$i"}}
foreach($skin in $skins) {
    $folder="$resources\actors\species\civs\Xia\$skin"
    $spec=Get-Content -LiteralPath "$folder\sprites.json" -Raw|ConvertFrom-Json -AsHashtable
    foreach($file in @($spec.Specific.Path)+@(0..3|ForEach-Object {"walk_$_.png";"swim_$_.png"})) {
        if(!$file -or !(Test-Path -LiteralPath "$folder\$file" -PathType Leaf)){throw "Missing $skin/$file"}
    }
}
foreach($path in 'ui/Icons/iconXias.png','actors/species/civs/Xia/male_4/head_male.png',
    'actors/species/civs/Xia/heads_special/head_king/head_0.png',
    'banners_kingdoms/Xia/icon/*.png','banners_kingdoms/Xia/background/*.png') {
    if(!(Test-Path -Path "$resources\$path" -PathType Leaf)){throw "Missing $path"}
}
foreach($language in 'ch','cz','en') {
    $text=Get-Content -LiteralPath "$root\Locales\$language.json" -Raw|ConvertFrom-Json -AsHashtable
    if(!$text['xia'] -or !$text['xia_description']){throw "Missing Xia translation for $language"}
}
'PASS Xia skins, animation frames, portrait heads, banners, icon and three locales'
