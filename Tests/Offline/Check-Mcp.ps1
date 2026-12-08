param([string]$UnityEditorPath='D:\Program Files\Unity\2021.3.45f2\Editor',[switch]$OsuImport,[switch]$ChartAi)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$suite=if($ChartAi){'ChartAi'}elseif($OsuImport){'OsuImport'}else{'Mcp'}
$checkRoot=Join-Path $projectRoot ('Temp\Offline'+$suite)
$unityData=Join-Path $UnityEditorPath 'Data'
New-Item -ItemType Directory -Path $checkRoot -Force | Out-Null
Push-Location $projectRoot
try {
    $originalRsp=Join-Path $projectRoot 'Library\Bee\artifacts\1900b0aE.dag\Assembly-CSharp.rsp'
    $references=Get-Content -LiteralPath $originalRsp | Where-Object {
        $_ -notmatch '^-(out|refout|target):' -and
        $_ -notmatch '^"Assets/.+\.cs"$' -and
        $_ -notmatch '^/additionalfile:'
    }
    $runtime=Join-Path $checkRoot 'Assembly-CSharp.dll'
    $sources=Get-ChildItem -LiteralPath (Join-Path $projectRoot 'Assets\GCEditor\Runtime') -Recurse -Filter '*.cs' |
        ForEach-Object { '"'+$_.FullName+'"' }
    $runtimeArgs=$references+@('-target:library',('-out:"'+$runtime+'"'))+$sources
    $runtimeRsp=Join-Path $checkRoot 'runtime.rsp'
    $runtimeArgs | Set-Content -LiteralPath $runtimeRsp -Encoding utf8
    & (Join-Path $unityData 'NetCoreRuntime\dotnet.exe') (Join-Path $unityData 'DotNetSdkRoslyn\csc.dll') ('@'+$runtimeRsp)
    if($LASTEXITCODE -ne 0){throw 'Runtime compilation failed'}
    $test=Join-Path $checkRoot ($suite+'Regression.exe')
    $testArgs=$references+@('-target:exe',('-out:"'+$test+'"'),('"'+(Join-Path $PSScriptRoot ($suite+'Regression.cs'))+'"'))
    if($suite -eq 'Mcp'){$testArgs+=$sources}else{$testArgs+=('-r:"'+$runtime+'"')}
    $testRsp=Join-Path $checkRoot 'tests.rsp'
    $testArgs | Set-Content -LiteralPath $testRsp -Encoding utf8
    & (Join-Path $unityData 'NetCoreRuntime\dotnet.exe') (Join-Path $unityData 'DotNetSdkRoslyn\csc.dll') ('@'+$testRsp)
    if($LASTEXITCODE -ne 0){throw "$suite test compilation failed"}
    $previousMonoPath=$env:MONO_PATH
    try {
        $env:MONO_PATH=@($checkRoot,
            (Join-Path $projectRoot 'Build\GCEditor\GCEditor_Data\Managed'),
            (Join-Path $unityData 'Managed'),(Join-Path $unityData 'Managed\UnityEngine')) -join ';'
        & (Join-Path $unityData 'MonoBleedingEdge\bin\mono.exe') $test (Join-Path $checkRoot 'data')
        if($LASTEXITCODE -ne 0){throw "$suite regression failed"}
    } finally {$env:MONO_PATH=$previousMonoPath}
} finally {Pop-Location}
