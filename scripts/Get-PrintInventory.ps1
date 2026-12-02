# Read-only Windows host inventory. Do not commit its output.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Import-Module PrintManagement
$os = Get-CimInstance Win32_OperatingSystem
$printers = @(Get-Printer -Full | ForEach-Object {
    [pscustomobject]@{
        Name = $_.Name
        Driver = $_.DriverName
        Port = $_.PortName
        Shared = $_.Shared
        ShareName = $_.ShareName
        PermissionSDDL = $_.PermissionSDDL
        Status = [string]$_.PrinterStatus
    }
})
[pscustomobject]@{
    Computer = $env:COMPUTERNAME
    Windows = $os.Caption
    Build = $os.BuildNumber
    VirtualPrinterApiMinimumBuildMet = ([int]$os.BuildNumber -ge 26100)
    Printers = $printers
} | ConvertTo-Json -Depth 5
