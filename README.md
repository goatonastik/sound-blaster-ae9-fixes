# Sound Blaster AE-9: sbz-switch “SoundCore not supported” fix

If **Sound Blaster Command Switcher (2026)** or **Sound Blaster Switcher** stops toggling headphones and speakers on a **Creative Sound Blaster AE-9**, first check whether its bundled `sbz-switch.exe` can reach the AE-9 directly. This repository provides an [AE-9 patch for sbz-switch v4.1.0](sbz-switch/sbz-switch-ae9.patch) and a [standalone Windows playback and recording default lock](#windows-keeps-changing-the-default-audio-device).

## What the failure looks like

The original tray app can show this notification after you double-click its icon or press **Ctrl+Alt+numpad ***. A timestamp may appear before `CRIT`.

```text
Sound Blaster Switcher
sbz-switch returned exit code 1.
CRIT Unexpected error: SoundCore not supported, module: sbz_switch:172
```

Windows may still show **Speakers (Sound Blaster AE-9)** or **Speakers (2- Sound Blaster AE-9)**, and the headphones/speakers toggle in Creative Sound Blaster Command may still work. The error comes from the command-line helper used by the tray app.

## Diagnose the AE-9 before patching

Open PowerShell in the folder that contains the copy of `sbz-switch.exe` you want to test. These commands only read audio settings.

```powershell
.\sbz-switch.exe --version
.\sbz-switch.exe list-devices
.\sbz-switch.exe dump
```

In `list-devices`, look for the record whose interface name is **Sound Blaster AE-9**, optionally prefixed by a number such as **2-**, and whose description is **Speakers**. The similarly named **Sound Blaster AE-9s** record for **Digital Audio (S/PDIF)** is a different endpoint. Copy the entire value shown after `id =`, including both sets of braces.

```powershell
$ae9 = 'PASTE_THE_FULL_AE9_SPEAKERS_ENDPOINT_ID_HERE'
.\sbz-switch.exe dump --device $ae9
```

| Result | What to try |
| --- | --- |
| Plain `dump` fails, but `dump --device $ae9` works | The helper can control the AE-9 when explicitly targeted. Use `--device` for direct commands. The original tray app still follows the Windows default, so select the AE-9 in Windows if you want to keep using that app. Virtual audio devices such as Voicemeeter, monitor audio, and controller audio can all become the Windows default. |
| Targeting the AE-9 Speakers endpoint still gives `SoundCore not supported` with v4.1.0 | Try the [AE-9 SoundCore redirect patch](sbz-switch/sbz-switch-ae9.patch). The affected Creative driver exposed a redirect flag on the active AE-9 endpoint where v4.1.0 expected a SoundCore class ID. The patch recognizes that flag for the AE-9 and loads the installed Creative control component. |
| The analog AE-9 Speakers endpoint is missing from `list-devices` | Check that it is present and enabled in the Windows Sound Control Panel (`Win+R` → `mmsys.cpl` → **Playback**) and that the card is available in Creative Sound Blaster Command. The patch applies to an active endpoint. |

## Build and use the AE-9 patch

Tested on Windows 10 with a Sound Blaster AE-9. The patch targets [sbz-switch v4.1.0](https://github.com/mdonoughe/sbz-switch/releases/tag/v4.1.0). Building requires Git, Rust, and the Visual Studio C++ build tools with a Windows SDK. Build the helper as **32-bit x86** for the Creative control component.

From the root of this repository, with the sibling destination available:

```powershell
$patch = (Resolve-Path '.\sbz-switch\sbz-switch-ae9.patch').Path
git clone --branch v4.1.0 https://github.com/mdonoughe/sbz-switch.git ..\sbz-switch-ae9
Set-Location ..\sbz-switch-ae9
git apply --check $patch
git apply $patch
rustup target add i686-pc-windows-msvc
cargo build --release --locked --target i686-pc-windows-msvc
```

Test the built helper against your analog endpoint before replacing any files. A successful dump includes `SelectOutput` under `[creative."Device Control"]`. Here, `0` means headphones and `1` means speakers.

```powershell
$helper = '.\target\i686-pc-windows-msvc\release\sbz-switch.exe'
& $helper dump --device $ae9
```

To control the AE-9 regardless of the current Windows default playback device, pass the same endpoint ID to every command. These two examples **change** the active AE-9 output:

```powershell
& $helper set --device $ae9 -i 'Device Control' SelectOutput 0  # Headphones
& $helper set --device $ae9 -i 'Device Control' SelectOutput 1  # Speakers
```

To use the patched helper with AVDEV78's original tray app, quit the app and back up the `sbz-switch.exe` beside the running copy of `SoundBlasterSwitcher.exe`. Replace that helper with the build above, then relaunch the app. If the tray app continues to fail while the explicit command works, recheck the Windows default playback device. This repository contains the helper patch and the separate audio lock. The original installer and tray app are available from AVDEV78.

## Windows keeps changing the default audio device

If plugging in a USB controller, headset, monitor, or other audio device changes your default **speakers** or **microphone**, the standalone lock can reselect the playback and recording devices you save. This addresses Windows default routing separately from the AE-9 headphones/speakers setting. It also works independently of `sbz-switch` and the tray app.

In **Windows PowerShell 5.1**, select your preferred devices in Windows first (`mmsys.cpl` → **Playback** and **Recording**). Then save and start the lock from this repository:

```powershell
powershell.exe -NoProfile -STA -File .\AudioDefaultLock.ps1 -SavePlayback -SaveRecording
powershell.exe -NoProfile -STA -File .\AudioDefaultLock.ps1
```

- Use only `-SavePlayback` or `-SaveRecording` if you want to lock one direction. Saved selections apply to the default and default communications roles in that direction.
- Close the running lock before changing its saved devices. Use `-ClearPlayback` or `-ClearRecording` to remove a saved lock. Start it again after changing the configuration.
- Use `-ProtectNewDevices` when starting the script to restore defaults in unlocked directions if a newly active endpoint takes over.
- Keep the script running for protection. Windows may switch briefly before the script restores your selection. If the saved device is unavailable, Windows can use a fallback until it returns.

The lock listens for Core Audio notifications and uses Windows' undocumented audio policy interface to set defaults. [Microsoft's explanation of default audio endpoint selection](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/default-audio-endpoint-selection)

## Reporting a problem

Include your Windows version, Sound Blaster model, `sbz-switch --version`, and the exact error from both the plain and explicitly targeted `dump` commands. If possible, say which device Windows chose for playback and which interface the AE-9 showed in `list-devices`. You can replace endpoint GUIDs with placeholders when posting output publicly.

## Credits

- [AVDEV78](https://github.com/avdev78-creator) wrote the original [Sound Blaster Command Switcher tray app](https://github.com/avdev78-creator/Sound-Blaster-Command-Switcher) that motivated this work. Obtain the original application from its [SourceForge project](https://sourceforge.net/projects/sound-blaster-command-switcher/).
- [Matthew Donoughe and the sbz-switch contributors](https://github.com/mdonoughe/sbz-switch) created the command-line helper. Its upstream [Apache 2.0](sbz-switch/LICENSE-APACHE.txt) and [MIT](sbz-switch/LICENSE-MIT.txt) license texts are included with the patch.
- The [AudioEndPointController policy declarations](https://github.com/DanStevens/AudioEndPointController/blob/master/EndPointController/PolicyConfig.h) served as a reference for the Windows default endpoint interface.
