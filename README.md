# Sound Blaster AE-9 fixes

This repository collects an AE-9 compatibility patch for `sbz-switch` and a standalone Windows audio default lock for playback and recording.

## AE-9 compatibility patch

The patch adds support for an AE-9 playback endpoint that exposes Creative's SoundCore redirect flag. It applies to `sbz-switch` v4.1.0. Build the 32-bit helper on Windows with Rust and the Visual Studio C++ build tools.

```powershell
git clone --branch v4.1.0 https://github.com/mdonoughe/sbz-switch.git
Set-Location sbz-switch
git apply C:\path\to\sound-blaster-ae9-fixes\sbz-switch\sbz-switch-ae9.patch
rustup target add i686-pc-windows-msvc
cargo build --release --locked --target i686-pc-windows-msvc
.\target\i686-pc-windows-msvc\release\sbz-switch.exe list-devices
```

Pass the analog AE-9 playback endpoint's ID from `list-devices` as `--device` when running `dump` or `set`. This keeps the helper pointed at the AE-9 when Windows uses another default device. With the original tray app, replacing its adjacent helper adds redirect support. The original tray app still follows the Windows default endpoint.

## Lock Windows audio defaults

Requires Windows PowerShell 5.1. Select your preferred playback and recording devices in Windows first, then save and start the lock from this directory.

```powershell
powershell.exe -NoProfile -STA -File .\AudioDefaultLock.ps1 -SavePlayback -SaveRecording
powershell.exe -NoProfile -STA -File .\AudioDefaultLock.ps1
```

Use one save switch to lock only playback or recording. Close the running instance before changing saved devices. Use `-ClearPlayback` or `-ClearRecording` to remove a saved lock. Use `-ProtectNewDevices` when starting the script to protect unlocked directions against newly active devices without locking them to a particular endpoint. The script applies each saved device to all Windows audio roles for its direction, including communications.

Windows can briefly select another device before the lock restores your selection. When a locked device is unavailable, Windows can use a fallback until the device returns. The script uses the documented Core Audio notifications and Windows' undocumented audio policy interface to set defaults.

## Credits

- [AVDEV78](https://github.com/avdev78-creator) wrote the original [Sound Blaster Command Switcher tray app](https://github.com/avdev78-creator/Sound-Blaster-Command-Switcher) that motivated this work. Obtain the original application from its [SourceForge project](https://sourceforge.net/projects/sound-blaster-command-switcher/).
- [Matthew Donoughe and the sbz-switch contributors](https://github.com/mdonoughe/sbz-switch) created the command-line helper. Its upstream Apache 2.0 and MIT license texts are included with the patch.
- The [AudioEndPointController policy declarations](https://github.com/DanStevens/AudioEndPointController/blob/master/EndPointController/PolicyConfig.h) served as a reference for the Windows default endpoint interface.