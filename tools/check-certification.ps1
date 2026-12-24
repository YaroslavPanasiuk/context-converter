# Runs Microsoft's Windows App Certification Kit, which the Store uses too, on the package that check-package.ps1 signed.
# Needs administrator rights, so it runs on GitHub. The full report ends up in artifacts\certification.xml.
$ErrorActionPreference = 'Stop'
trap { "::error::$($_.Exception.Message -replace '\s+', ' ')"; break } # GitHub shows this on the build's page
$root = Split-Path $PSScriptRoot
$report = "$root\artifacts\certification.xml"
$kit = "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe"
if (-not (Test-Path $kit)) { throw 'The Windows App Certification Kit was not found.' }
if (Test-Path $report) { Remove-Item $report }

& $kit reset | Out-Null
& $kit test -appxpackagepath "$root\artifacts\signed-for-this-check.msix" -reportoutputpath $report | Select-Object -Last 5
if (-not (Test-Path $report)) { throw 'The kit made no report.' }

[xml]$result = Get-Content $report -Raw
foreach ($test in $result.SelectNodes('//TEST')) {
    $outcome = "$($test.RESULT.InnerText)".Trim()
    if ($outcome -ne 'PASS') {
        "$outcome$(if ($test.OPTIONAL -eq 'TRUE') { ' (optional)' }): $($test.NAME)"
        $test.SelectNodes('.//MESSAGE') | Select-Object -First 8 | ForEach-Object { "    $($_.TEXT)" }
    }
}
"Overall: $($result.REPORT.OVERALL_RESULT)"
if ($result.REPORT.OVERALL_RESULT -eq 'FAIL') { throw 'The package failed the certification kit.' }
