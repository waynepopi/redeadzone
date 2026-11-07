# Third-Party Notices

Deadzone makes use of the following third-party libraries and components.
These notices are provided as required by the respective licenses.

---

## HIDMaestro

**Project:** [hifihedgehog/HIDMaestro](https://github.com/hifihedgehog/HIDMaestro)  
**Version:** 2.0.3  
**License:** MIT  
**Official source:** https://github.com/hifihedgehog/HIDMaestro

Deadzone distributes `HIDMaestro.Core.dll` from the official HIDMaestro v2.0.3 release.
The vendored binary is located at `lib/HIDMaestro/2.0.3/HIDMaestro.Core.dll`.

**SHA-256 (HIDMaestro.Core.dll):**
```
3DF800C35DE6724508F02A56BC4243A0B4DA6D13355BDE20881DCCB56C932218
```

A copy of the upstream HIDMaestro license is included at `lib/HIDMaestro/2.0.3/LICENSE` and shipped alongside `HIDMaestro.Core.dll` in both the release ZIP and installer.

HIDMaestro is not affiliated with or endorsed by Deadzone.

---

## ppy.SDL3-CS

**Project:** [ppy/SDL3-CS](https://github.com/ppy/SDL3-CS)  
**Version:** 2026.722.0  
**License:** MIT  
**Official source:** https://github.com/ppy/SDL3-CS

ppy.SDL3-CS provides managed C# bindings for SDL3.
It is referenced as a NuGet package and is not modified by Deadzone.

ppy.SDL3-CS is not affiliated with or endorsed by Deadzone.

---

## SDL3 (Simple DirectMedia Layer)

**Project:** [libsdl-org/SDL](https://github.com/libsdl-org/SDL)  
**License:** zlib License  
**Official project:** https://github.com/libsdl-org/SDL

SDL3 is the underlying native library used for physical game controller input.
The SDL3 native binaries are distributed as part of the ppy.SDL3-CS NuGet package.

The zlib License permits use, modification, and redistribution of SDL3 in
binary and source form provided the following conditions are met:
1. The origin of this software must not be misrepresented.
2. Altered source versions must be plainly marked as such.
3. This notice may not be removed or altered from any source distribution.

SDL3 is not affiliated with or endorsed by Deadzone.

---

These third-party projects retain their respective copyrights and licenses.
Deadzone does not claim ownership of any third-party library included herein.
