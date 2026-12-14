# Windows PowerShell 5.1 test adapter for the repository's fixed synthetic fixture.
# Never accepts user document paths. The bounding boxes describe only this specimen.
$path = Join-Path $PSScriptRoot '..\tests\CSweet.Agent.Finance.TaxPrep.Tests\synthetic-wages-2025.png'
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
        function Read-SpecimenField([int]$x, [int]$y, [int]$right, [int]$bottom) {
            $values = @($words | Where-Object {
                $b=$_.BoundingRect
                $b.X -ge $x -and $b.Y -ge $y -and $b.X -lt $right -and $b.Y -lt $bottom
            } | Sort-Object { $_.BoundingRect.X } | ForEach-Object { $_.Text })
            if ($values.Length -lt 1) { throw 'OCR missed a specimen field.' }
            return ($values -join '')
        }
        function Read-SpecimenAmount([int]$x, [int]$y, [int]$right, [int]$bottom) {
            $text = Read-SpecimenField $x $y $right $bottom
            if ($text -notmatch '^\d{1,3}(,\d{3})*\.\d\d$') { throw 'Unexpected amount in OCR output.' }
            [decimal]::Parse($text, [Globalization.CultureInfo]::InvariantCulture)
        }
        if ($result.Text -notmatch 'Form W-2') { throw 'Missing W-2 heading' }
        [ordered]@{
            digest=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
            proposal=[ordered]@{
                form='W-2'
                taxYear=[int](Read-SpecimenField 1050 30 1220 95)
                wages=Read-SpecimenAmount 50 215 610 300
                withheld=Read-SpecimenAmount 625 215 1205 300
                states=@([ordered]@{
                    code=Read-SpecimenField 60 390 262 490
                    wages=Read-SpecimenAmount 268 390 612 490
                    withheld=Read-SpecimenAmount 625 390 1205 490
                })
                unclear=$false
            }
        } | ConvertTo-Json -Compress -Depth 5
    } finally { $bitmap.Dispose() }
} finally { $stream.Dispose() }
