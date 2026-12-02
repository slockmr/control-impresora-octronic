# Simplify the prepared Microsoft sample to a capture-only UWP lab.
# Close Visual Studio before running. No printer or system changes.
[CmdletBinding()]
param([string]$LabPath = 'C:\Dev\octronic-psa-lab')
$ErrorActionPreference = 'Stop'
$root = Join-Path $LabPath 'PSASamples\UWP\CSharp'
$app = Join-Path $root 'PrintSupportApp'
$manifestPath = Join-Path $app 'Package.appxmanifest'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
$identity = $manifest.SelectSingleNode("//*[local-name()='Identity']")
if ($identity.GetAttribute('Name') -ne 'Octronic.PrintCaptureLab') {
    throw 'Not an OCTRONIC prepared lab. Run Prepare-PsaLab.ps1 first.'
}
$tasks = Join-Path $root 'Tasks'
foreach ($projectPath in @((Join-Path $app 'PrintSupportApp.csproj'), (Join-Path $tasks 'Tasks.csproj'))) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $isApp = $projectPath -like '*PrintSupportApp.csproj'
    $allowed = if ($isApp) { @('App.xaml.cs', 'Properties\AssemblyInfo.cs') } else { @('VirtualPrinterBackgroundTask.cs', 'Properties\AssemblyInfo.cs') }
    foreach ($node in @($project.SelectNodes("//*[local-name()='Compile' or local-name()='Page' or local-name()='ProjectReference' or local-name()='None' or local-name()='PackageReference']"))) {
        $include = $node.GetAttribute('Include')
        $remove = ($node.LocalName -eq 'Compile' -and $include -notin $allowed) -or
            ($node.LocalName -eq 'Page') -or
            ($node.LocalName -in @('ProjectReference','None') -and $include -like '*XpsUtil*') -or
            ($node.LocalName -eq 'PackageReference' -and $include -eq 'Microsoft.UI.Xaml')
        if ($remove) { [void]$node.ParentNode.RemoveChild($node) }
    }
    $project.Save($projectPath)
}
@'
<Application x:Class="PrintSupportApp.App"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
'@ | Set-Content -LiteralPath (Join-Path $app 'App.xaml') -Encoding UTF8
@'
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace PrintSupportApp
{
    sealed partial class App : Application
    {
        public App() { InitializeComponent(); }
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            Window.Current.Content = new TextBlock
            {
                Text = "OCTRONIC Capture Lab - Print a test document to the virtual printer.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24)
            };
            Window.Current.Activate();
        }
    }
}
'@ | Set-Content -LiteralPath (Join-Path $app 'App.xaml.cs') -Encoding UTF8
$sln = Join-Path $app 'PrintSupportApp.sln'
$lines = Get-Content -LiteralPath $sln
$skip = $false
$result = foreach ($line in $lines) {
    if ($line -match '^Project\(.+\) = "XpsUtil",') { $skip = $true; continue }
    if ($skip) { if ($line -eq 'EndProject') { $skip = $false }; continue }
    if ($line -match '7B77CF65-1283-4417-8BE7-299651392E71') { continue }
    $line
}
$result | Set-Content -LiteralPath $sln -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\lab\psa\VirtualPrinterBackgroundTask.cs') -Destination (Join-Path $tasks 'VirtualPrinterBackgroundTask.cs') -Force
# Remove only generated output within the two verified lab project folders.
foreach ($folder in @($app, $tasks)) {
    foreach ($name in @('bin','obj')) {
        $path = Join-Path $folder $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
}
Write-Host 'OCTRONIC capture-only lab updated. XpsUtil removed from solution and project references.'
Write-Host "Open $sln and build Debug | x64."
