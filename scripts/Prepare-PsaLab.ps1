# Prepares a separate, pinned copy of the official Microsoft sample.
# Does not install a package, create a queue, or modify printer permissions.
[CmdletBinding()]
param([string]$LabPath)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($LabPath)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $LabPath = Join-Path (Split-Path -Parent $repoRoot) 'octronic-psa-lab'
}
$LabPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($LabPath)
$revision = '652343e4980cc962fb099496125cf749aee51c71'
if (Test-Path -LiteralPath $LabPath) { throw "Lab path already exists: $LabPath. Use a new path." }
git clone --no-checkout https://github.com/microsoft/print-oem-samples.git $LabPath
if ($LASTEXITCODE -ne 0) { throw 'Clone failed.' }
git -C $LabPath checkout --detach $revision
if ($LASTEXITCODE -ne 0) { throw 'Pinned checkout failed.' }
$root = Join-Path $LabPath 'PSASamples\UWP\CSharp'
$manifestPath = Join-Path $root 'PrintSupportApp\Package.appxmanifest'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
$ns.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$ns.AddNamespace('p2', 'http://schemas.microsoft.com/appx/manifest/printsupport/windows10/2')
$identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
$identity.SetAttribute('Name', 'Octronic.PrintCaptureLab')
$manifest.SelectSingleNode('/f:Package/f:Properties/f:DisplayName', $ns).InnerText = 'OCTRONIC Capture Lab'
$extensions = $manifest.SelectSingleNode('//f:Application/f:Extensions', $ns)
$all = @($extensions.ChildNodes | Where-Object { $_.NodeType -eq 'Element' })
$kept = @($all | Where-Object { $_.GetAttribute('Category') -eq 'windows.printSupportVirtualPrinterWorkflow' })
if ($kept.Count -lt 1) { throw 'Virtual printer extension missing.' }
$selected = $kept[0]
foreach ($node in $all) {
    if (-not [object]::ReferenceEquals($node, $selected)) { [void]$extensions.RemoveChild($node) }
}
$printer = $selected.SelectSingleNode('p2:PrintSupportVirtualPrinter', $ns)
if ($null -eq $printer) { throw 'Virtual printer declaration missing.' }
$printer.SetAttribute('DisplayName', 'OCTRONIC Capture Lab')
$printer.SetAttribute('PrinterUri', 'octronic:lab')
$printer.SetAttribute('PreferredInputFormat', 'application/oxps')
$printer.RemoveAttribute('OutputFileTypes')
$manifest.Save($manifestPath)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\lab\psa\VirtualPrinterBackgroundTask.cs') -Destination (Join-Path $root 'Tasks\VirtualPrinterBackgroundTask.cs') -Force
# Replace the upstream hard-coded output directory and make local development x64 only.
$projectPath = Join-Path $root 'PrintSupportApp\PrintSupportApp.csproj'
[xml]$project = Get-Content -LiteralPath $projectPath -Raw
foreach ($node in $project.SelectNodes("//*[local-name()='AppxPackageDir']")) {
    $node.InnerText = 'AppPackages\'
}
foreach ($node in $project.SelectNodes("//*[local-name()='AppxBundle']")) {
    $node.InnerText = 'Never'
}
$project.Save($projectPath)
& (Join-Path $PSScriptRoot "Update-PsaLab.ps1") -LabPath $LabPath
Write-Host "Prepared lab: $root"
Write-Host "Open $(Join-Path $root 'PrintSupportApp\PrintSupportApp.sln') in Visual Studio 2022 with UWP tools and SDK 26100."
Write-Host 'Select Debug / x64 (or another supported architecture), then deploy the project locally.'
Write-Host 'No printers were changed by this preparation script.'
