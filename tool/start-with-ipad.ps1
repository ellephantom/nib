# Makes Windows start Nib whenever the iPad is plugged in (not at sign-in: nothing runs until the iPad connects).
# It's a scheduled task for your user that watches for the log entry Windows writes when an "Apple iPad" connects
# (Microsoft-Windows-WPD-MTPClassDriver/Operational, event 1005, Model = Apple iPad) and then runs Nib.
# If Nib is already running, the new copy simply quits.
#   tool\start-with-ipad.ps1            add (or update) the task
#   tool\start-with-ipad.ps1 -Remove    take it away again
param([switch]$Remove, [string]$Exe = 'D:\Tools\Nib\Nib.exe')
$ErrorActionPreference = 'Stop'
$name = 'Nib - start when the iPad is plugged in'

if ($Remove) {
    if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
        Write-Host 'Removed: Nib no longer starts when the iPad is plugged in.'
    } else { Write-Host 'There was nothing to remove.' }
    return
}

if (-not (Test-Path $Exe)) { throw "Nib isn't installed at $Exe yet. Run tool\install.ps1 first." }
$user = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$dir = Split-Path $Exe
$query = "<QueryList><Query Id=`"0`" Path=`"Microsoft-Windows-WPD-MTPClassDriver/Operational`"><Select Path=`"Microsoft-Windows-WPD-MTPClassDriver/Operational`">*[System[Provider[@Name='Microsoft-Windows-WPD-MTPClassDriver'] and EventID=1005]] and *[EventData[Data[@Name='Model']='Apple iPad']]</Select></Query></QueryList>"
$escaped = [Security.SecurityElement]::Escape($query)
$xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Author>Nib</Author>
    <Description>Starts Nib (iPad pen tablet) when the iPad is plugged in. Remove with tool\start-with-ipad.ps1 -Remove.</Description>
  </RegistrationInfo>
  <Triggers>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>$escaped</Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>$user</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>$Exe</Command>
      <WorkingDirectory>$dir</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"@
Register-ScheduledTask -TaskName $name -Xml $xml -Force | Out-Null
Write-Host "Added: Windows will start Nib when the iPad is plugged in."
Write-Host "To undo it: tool\start-with-ipad.ps1 -Remove"
