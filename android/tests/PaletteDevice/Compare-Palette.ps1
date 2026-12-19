param(
    [Parameter(Mandatory)][string] $DeviceReport,
    [Parameter(Mandatory)][string] $WindowsJson
)

$ErrorActionPreference = 'Stop'
$lines = Get-Content -LiteralPath $DeviceReport
$reference = (Get-Content -LiteralPath $WindowsJson -Raw | ConvertFrom-Json).rows
$expected = $reference.Count + 13
if (!$reference.Count -or !($lines -match "^PASS $expected covers")) {
    throw 'Incomplete test run or mismatched sample count'
}
$samples = @{}
foreach ($row in ($lines | Where-Object { $_ -match '^(id,|[ST][0-9].*,#)' } | ConvertFrom-Csv)) {
    $samples.Add($row.id, $row)
}
if ($samples.Count -ne $expected) { throw 'Missing device results' }

foreach ($item in $reference) {
    $actual = $samples[$item.id]
    if (!$actual) { throw "Missing cover $($item.id)" }
    $delta = 0
    foreach ($index in 1,3,5) {
        $delta += [Math]::Abs([Convert]::ToInt32($item.live.Substring($index,2),16) -
            [Convert]::ToInt32($actual.background.Substring($index,2),16))
    }
    [pscustomobject]@{
        id = $item.id
        android = $actual.background
        windows = $item.live
        deltaRGB = $delta
        androidSubdued = $actual.subdued
        windowsSubdued = $item.liveSubdued
        ms = [double]$actual.ms
        legacy = $actual.legacy
    }
}
