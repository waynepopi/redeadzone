# Third-party notices

Deadzone is distributed under the MIT license in [LICENSE](LICENSE).
Keep this file, the accompanying license files and the `licenses` directory
with the application. The ZIP and the installed app use the same files.

## Controller input and output

| Component | Use | License and attribution |
| --- | --- | --- |
| [ppy.SDL3-CS 2026.722.0](https://www.nuget.org/packages/ppy.SDL3-CS/2026.722.0) | Managed SDL bindings, `SDL3-CS.dll` | [Upstream MIT license](https://github.com/ppy/SDL3-CS/blob/7f836c9f21dad8ee68e70432e5b7d38ceae47eaa/LICENCE) and [local copy](licenses/MIT-components.txt) |
| [Simple DirectMedia Layer](https://github.com/libsdl-org/SDL/blob/main/LICENSE.txt) | Native `SDL3.dll` from the Windows x64 assets of the same package, file version 3.5.0.0 | [zlib license](licenses/LICENSE-SDL3.txt), copyright 1997–2026 Sam Lantinga |
| [HIDMaestro 2.0.3](https://github.com/hifihedgehog/HIDMaestro/releases/tag/v2.0.3) | Virtual controller output through `HIDMaestro.Core.dll` | [MIT license](https://github.com/hifihedgehog/HIDMaestro/blob/v2.0.3/LICENSE) in `LICENSE-HIDMaestro.txt` alongside the app, from the source tree's `lib/HIDMaestro/2.0.3/LICENSE` |

The vendored HIDMaestro DLL has SHA-256
`3DF800C35DE6724508F02A56BC4243A0B4DA6D13355BDE20881DCCB56C932218`.
It also contains material from [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2)
(BSD 2-Clause) and [DsHidMini](https://github.com/nefarius/DsHidMini)
(BSD 3-Clause). The [included notices](licenses/HIDMaestro-THIRD-PARTY-NOTICES.txt)
come directly from the DLL's [embedded resource](https://github.com/hifihedgehog/HIDMaestro/blob/v2.0.3/sdk/HIDMaestro.Core/THIRD-PARTY-NOTICES.txt).

## Windows and .NET

In 2.1.2, Deadzone uses the Windows Configuration Manager APIs in
`cfgmgr32.dll` to check device ancestry and identify HIDMaestro outputs.
Windows supplies this system library. The app uses the existing .NET runtime
to hash controller serials for profile matching. Multi-controller support
adds no third-party libraries or drivers.

Self-contained releases include the .NET 10 runtime and Windows Desktop runtime
for WPF. The publish process copies their MIT licenses and third-party notices
from the selected runtime packs into `licenses/LICENSE-DotNet.txt`,
`licenses/LICENSE-WindowsDesktop.txt` and `licenses/DotNet-THIRD-PARTY-NOTICES.txt`.
See `Deadzone.runtimeconfig.json` for the runtime versions in a given release.

The [Windows SDK targeting pack](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref)
provides `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll`. Microsoft
Corporation retains its rights under the [Windows SDK terms](https://aka.ms/WinSDKLicenseURL).
The [C#/WinRT MIT notice](https://github.com/microsoft/CsWinRT/blob/master/LICENSE)
is also included in [MIT-components.txt](licenses/MIT-components.txt).

## Visual identity

The Deadzone symbol, wordmark, Windows icon and repository banner are
project artwork. The logo uses vector outlines. The Windows UI uses installed
system fonts and the tray reads the window icon through User32. The banner
uses [Inter](https://rsms.me/inter/) as rendered lettering. Inter is available
under the [SIL Open Font License 1.1](https://github.com/rsms/inter/blob/master/LICENSE.txt).
The app distributes no font files and the brand update adds no runtime library.

## Optional installer components

The setup program bundles the unmodified [HidHide 1.5.230 x64 installer](https://github.com/nefarius/HidHide/releases/tag/v1.5.230.0)
as an optional driver for preventing duplicate input. Installation is opt-in.
The standalone ZIP omits this installer. See the [HidHide license](https://github.com/nefarius/HidHide/blob/v1.5.230.0/LICENSE)
and [local MIT notice](licenses/MIT-components.txt).

[Inno Setup 7](https://jrsoftware.org/isinfo.php) builds the Windows installer.
The [Inno Setup license](https://jrsoftware.org/files/is/license.txt) covers its
installer engine, copyright 1997–2026 Jordan Russell, portions copyright 2000–2026
Martijn Laan.

## Test tools

The test project uses [Microsoft.NET.Test.Sdk 17.14.1](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.1)
(MIT), [xUnit 2.9.3](https://www.nuget.org/packages/xunit/2.9.3)
and [xunit.runner.visualstudio 2.8.2](https://www.nuget.org/packages/xunit.runner.visualstudio/2.8.2)
(Apache-2.0). They are excluded from application releases.
