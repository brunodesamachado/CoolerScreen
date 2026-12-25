# Compara o Protocol.cs com a referência em Python, byte a byte. Não precisa de SDK nem da tela.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\src\CoolerScreen\Protocol.cs"
$P = [CoolerScreen.Protocol]
function New-Values($h) { $d = New-Object 'System.Collections.Generic.Dictionary[int,int]'; foreach ($k in $h.Keys) { $d[$k] = $h[$k] }; , $d }
function Get-Hex($b) { ([BitConverter]::ToString($b) -replace '-').ToLower() }
$actual = @(
    Get-Hex ($P::Telemetry([datetime]'2026-12-23T00:30:05', (New-Values @{1=55;3=12;10=16384;12=50}), 100, 5))
    Get-Hex ($P::Telemetry([datetime]'2026-12-27T23:59:59', (New-Values @{21=-5;19=32767}), 0, 30))
    Get-Hex ($P::Telemetry([datetime]'2028-02-29T12:00:00', (New-Values @{}), 40, 0))
    Get-Hex ($P::EmptyWidgets())
)
$expected = @(python "$PSScriptRoot\reference.py")
if ($expected.Count -ne $actual.Count) { throw "referência devolveu $($expected.Count) pacotes" }
for ($i = 0; $i -lt $actual.Count; $i++) {
    if ($actual[$i] -ne $expected[$i]) { throw "pacote $i difere:`n$($actual[$i])`n$($expected[$i])" }
}
"OK: $($actual.Count) pacotes iguais"
