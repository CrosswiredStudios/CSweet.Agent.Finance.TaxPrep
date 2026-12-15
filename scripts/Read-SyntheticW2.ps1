# Windows PowerShell 5.1 test adapter for the repository's fixed synthetic fixture.
# Never accepts user document paths. Each set of coordinates belongs to one fixed specimen.
param([ValidateSet(2025,2026)][int]$Year = 2025, [switch]$LinkedHousehold)
$layout = if ($LinkedHousehold) {
    if ($Year -ne 2025) {throw 'No linked household specimen for this edition.'}
    @{ File='synthetic-wages-linked-2025.png'
       Federal=@(615,99,857,123); FederalTax=@(860,99,1101,123)
       State=@(25,554,73,579); StateWages=@(343,554,510,579); StateTax=@(515,554,669,579) }
} elseif ($Year -eq 2025) {
    @{ File='synthetic-wages-2025.png'; Year=@(1050,30,1220,95)
       Federal=@(50,215,610,300); FederalTax=@(625,215,1205,300)
       State=@(60,390,262,490); StateWages=@(268,390,612,490); StateTax=@(625,390,1205,490) }
} else {
    @{ File='synthetic-wages.png'; Year=@(615,12,720,70)
       Federal=@(36,193,571,270); FederalTax=@(603,193,1120,270)
       State=@(36,330,210,407); StateWages=@(233,330,650,407); StateTax=@(709,330,1120,407) }
}
$path = Join-Path $PSScriptRoot '..\tests\CSweet.Agent.Finance.TaxPrep.Tests' | Join-Path -ChildPath $layout.File
$path = (Resolve-Path -LiteralPath $path).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Storage.Streams.IRandomAccessStreamWithContentType,Windows.Storage.Streams,ContentType=WindowsRuntime]
$await=[System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {$_.Name -eq 'AsTask' -and $_.GetParameters().Length -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'} | Select-Object -First 1
function Wait-WindowsOperation($operation, [type]$type) {
    $task=$await.MakeGenericMethod($type).Invoke($null,@($operation))
    if (!$task.Wait(20000)) { throw "OCR timed out" }
    $task.Result
}
$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if (!$engine) {throw "This system has no OCR language installed"}
$file=Wait-WindowsOperation ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
$stream=Wait-WindowsOperation ($file.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType])
try {
    $decoder=Wait-WindowsOperation ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap=Wait-WindowsOperation ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    try {
        $result=Wait-WindowsOperation ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        $words = @($result.Lines | ForEach-Object { $_.Words })
        function Read-SpecimenField([string]$box) {
            $x,$y,$right,$bottom = $layout[$box]
            $values = @($words | Where-Object {
                $b=$_.BoundingRect
                $b.X -ge $x -and $b.Y -ge $y -and $b.X -lt $right -and $b.Y -lt $bottom
            } | Sort-Object { $_.BoundingRect.X } | ForEach-Object { $_.Text })
            if ($values.Length -lt 1) { throw 'OCR missed a specimen field.' }
            return ($values -join '')
        }
        function Read-SpecimenAmount([string]$box) {
            $text = Read-SpecimenField $box
            if ($text -notmatch '^(?:\d{1,7}|\d{1,3}(?:,\d{3}){1,2})\.\d\d$') { throw 'Unexpected amount in OCR output.' }
            [decimal]::Parse($text, [Globalization.CultureInfo]::InvariantCulture)
        }
        $digest=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        if ($LinkedHousehold) {
            # The year on Copy C is stylized. Only the reviewed specimen may
            # use the fixture year. All dollar amounts and the state use OCR.
            if ($digest -cne "3A72F313DA46B5121A359C7523743731CDE3B7E59CA69382FC6FEFC8360F5A13" -or
                $result.Text -notmatch 'Wage and Tax Statement') { throw 'Unrecognized linked specimen.' }
            $scannedYear = $Year
        } else {
            if ($result.Text -notmatch 'Form W-2') { throw 'Missing W-2 heading' }
            $scannedYear = [int](Read-SpecimenField 'Year')
            if ($scannedYear -ne $Year) { throw 'Specimen year mismatch.' }
        }
        $state = Read-SpecimenField 'State'
        if ($state -cnotmatch '^[A-Z]{2}$') { throw 'Unclear state in the specimen.' }
        [ordered]@{
            digest=$digest
            proposal=[ordered]@{
                form='W-2'
                taxYear=$scannedYear
                wages=Read-SpecimenAmount 'Federal'
                withheld=Read-SpecimenAmount 'FederalTax'
                states=@([ordered]@{
                    code=$state
                    wages=Read-SpecimenAmount 'StateWages'
                    withheld=Read-SpecimenAmount 'StateTax'
                })
                unclear=$false
            }
        } | ConvertTo-Json -Compress -Depth 5
    } finally { $bitmap.Dispose() }
} finally { $stream.Dispose() }
