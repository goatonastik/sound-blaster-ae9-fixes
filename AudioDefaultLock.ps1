#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(Mandatory, ParameterSetName='List')][switch]$ShowDefaults,
    [Parameter(ParameterSetName='Save')][switch]$SavePlayback,
    [Parameter(ParameterSetName='Save')][switch]$SaveRecording,
    [Parameter(ParameterSetName='Save')][switch]$ClearPlayback,
    [Parameter(ParameterSetName='Save')][switch]$ClearRecording,
    [Parameter(ParameterSetName='Run')][switch]$ProtectNewDevices
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    throw 'Run with Windows PowerShell 5.1 using powershell.exe -STA.'
}
if (($SavePlayback -and $ClearPlayback) -or ($SaveRecording -and $ClearRecording)) {
    throw 'For each direction, choose either Save or Clear.'
}

Add-Type -AssemblyName System.Windows.Forms
if (-not ('WindowsAudioDefaultLock.AudioDefaultGuard' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'AudioDefaultGuard.cs') -ReferencedAssemblies @(
        'System.dll', 'System.Core.dll', 'System.Windows.Forms.dll'
    )
}

$key = 'HKEY_CURRENT_USER\Software\Windows Audio Default Lock'
$names = @('PlaybackEndpoint', 'RecordingEndpoint')
$guard = New-Object WindowsAudioDefaultLock.AudioDefaultGuard
try {
    if ($ShowDefaults) {
        [pscustomobject]@{
            Playback = $guard.GetCurrentDefault(0)
            Recording = $guard.GetCurrentDefault(1)
        }
        return
    }

    if ($PSCmdlet.ParameterSetName -eq 'Save') {
        $save = @($SavePlayback.IsPresent, $SaveRecording.IsPresent)
        $clear = @($ClearPlayback.IsPresent, $ClearRecording.IsPresent)
        $values = @('', '')
        for ($flow = 0; $flow -lt 2; $flow++) {
            if ($save[$flow]) {
                $values[$flow] = $guard.GetCurrentDefault($flow)
                if (-not $values[$flow]) {
                    throw "No current default endpoint for $($names[$flow])."
                }
            }
        }
        for ($flow = 0; $flow -lt 2; $flow++) {
            if ($save[$flow] -or $clear[$flow]) {
                [Microsoft.Win32.Registry]::SetValue(
                    $key, $names[$flow], $values[$flow],
                    [Microsoft.Win32.RegistryValueKind]::String
                )
            }
        }
        return
    }

    $playback = [Microsoft.Win32.Registry]::GetValue($key, $names[0], '')
    $recording = [Microsoft.Win32.Registry]::GetValue($key, $names[1], '')
    if (-not ($playback -or $recording -or $ProtectNewDevices)) {
        throw 'Save a default device first, or start with -ProtectNewDevices.'
    }
    $guard.ProtectNewDevices = $ProtectNewDevices.IsPresent
    $guard.SetLockedDevice(0, $playback)
    $guard.SetLockedDevice(1, $recording)
    $guard.add_Failed({
        param($sender, $eventArgs)
        [Console]::Error.WriteLine($eventArgs.Message)
    })
    Write-Host 'Windows audio protection is running. Close this window to stop it.'
    [System.Windows.Forms.Application]::Run()
}
finally {
    $guard.Dispose()
}