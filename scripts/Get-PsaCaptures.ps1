# Run as the same Windows user who installed and used the lab.
$ErrorActionPreference = 'Stop'
$package = Get-AppxPackage -Name 'Octronic.PrintCaptureLab' | Select-Object -First 1
if ($null -eq $package) { throw 'OCTRONIC Capture Lab package is not installed for this user.' }
$state = Join-Path (Join-Path (Join-Path $env:LOCALAPPDATA 'Packages') $package.PackageFamilyName) 'LocalState'
$root = Join-Path $state 'Captures'
if (-not (Test-Path -LiteralPath $root)) {
    Write-Host 'No capture folder yet.'
} else {
    Get-ChildItem -LiteralPath $root -Directory -Filter '*.ready' | ForEach-Object {
        $document = Get-ChildItem -LiteralPath $_.FullName -File | Where-Object { $_.Name -in 'document.oxps','document.pdf' } | Select-Object -First 1
        if ($document) {
            [pscustomobject]@{
                Id = $_.BaseName
                Format = $document.Extension
                Bytes = $document.Length
                SHA256 = (Get-FileHash -LiteralPath $document.FullName -Algorithm SHA256).Hash
                HasTicket = Test-Path -LiteralPath (Join-Path $_.FullName 'print-ticket.xml')
            }
        }
    } | Format-Table -AutoSize
}
$log = Join-Path $state 'capture-errors.log'
if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 10 }
