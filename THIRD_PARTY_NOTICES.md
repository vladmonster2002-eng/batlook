# Third-party notices

BatLook's own code is written from scratch. Some device knowledge comes from other open-source projects:

## HaloBattery — MIT License

https://github.com/HeyOkay/HaloBattery

Protocol facts and model tables, re-implemented in C# in `src/Vendors.cs`:
Xenta/BK3633 model codes (Attack Shark X11, X3 Max, R1/X6, Inphic In9 Pro, Delux M900 Pro),
the CompX power query and receiver names (Attack Shark R11 Ultra, IO Aurora, LAMZU Thorn),
the DriverCore battery request (Attack Shark R5 Ultra, Arbiter Studio Akitsu),
the Sonix X66 battery request, and the "hours of use" drain-rate method in `src/History.cs`.

```
MIT License

Copyright (c) 2026 Halo Battery contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Protocol facts only (no code used)

- Solaar (GPL-2.0) — Logitech HID++ features (incl. 0x1F20 ADC measurement of headsets), battery notifications, voltage curve
- OpenRazer (GPL-2.0) — Razer report layout, models with a battery
- HeadsetControl (GPL-3.0), cloud3s-web-control — headset requests (HyperX, SteelSeries Arctis), Logitech headset HID++ interface
- rivalcfg (WTFPL) — SteelSeries Aerox / Prime / Rival wireless battery queries
- attack-shark-x11-driver — Attack Shark X11 event format
- Linux kernel `hid-kysona`, `hid-pulsar` — CompX commands
- LGS Tray Battery (GPL-3.0) — polling advice (poll rarely, retry when asleep)
