# SysFetch

A small, fast system-info window for Windows. Think Speccy meets fastfetch, but as a real desktop app: one compact, fixed-size window with your hardware at a glance, live CPU/RAM/GPU meters, a built-in download speed test and themes made to match your wallpaper.

![SysFetch — Neon Prism theme](docs/screenshot.png)

## Features

- **Hardware at a glance:** OS and build, motherboard, BIOS, CPU (cores, threads and socket), every GPU with VRAM and driver version, memory per slot (size, speed, brand and part number), every disk (size and NVMe/SATA/SSD/HDD), active network adapter (link speed and IP), uptime and process count.
- **Live meters:** CPU, RAM, GPU load and temperature, and VRAM, refreshed every second. Collapse them to a one-line summary or expand them to full bars. NVIDIA cards are read through NVML; other GPUs use Windows GPU counters.
- **Download speed gauge:** a speedometer-style gauge with a **TEST** button. It runs 6 parallel streams for about 8 seconds, ignores the slow-start ramp-up, measures ping, and remembers the last result.
- **Themes:** five built-in themes, each tinting the Windows 11 title bar and border to match.
- **Privacy blur:** blur your `user@PC` name with one click before taking screenshots.
- **Adjustable text size:** the window always resizes to fit its content.
- **Copy info:** puts the whole readout on the clipboard as plain text.
- **No install:** a single ~75 KB `.exe` that runs on the .NET Framework 4.8 built into Windows 10/11.

## Themes

![Themes](docs/themes.png)

| Theme | Look |
|---|---|
| **Neon Prism** | Navy-to-azure gradient, neon pink labels, a pink→peach glowing gauge and a pink window outline |
| **Sage Drift** | Near-black greens with sage and jade highlights |
| **Midnight Teal** | The original SysFetch look: deep teal with tan and orange |
| **Graphite** | Neutral dark grey with blue and amber |
| **Amber CRT** | Old-school amber monitor |

Click the palette icon (top right), right-click → **Theme**, or press **Ctrl+T** to cycle through them.

## Speed test servers

Right-click → **Speed test** to choose a server. All of them are free public endpoints that need no account or key.

| Server | Endpoint |
|---|---|
| Auto · Cloudflare (default) | `speed.cloudflare.com/__down`, which routes to the nearest Cloudflare edge |
| Leaseweb · Washington DC | `speedtest.wdc2.us.leaseweb.net` |
| Leaseweb · New York | `speedtest.nyc1.us.leaseweb.net` |
| Hetzner · Ashburn VA | `ash-speed.hetzner.com` |
| Linode · Newark NJ | `speedtest.newark.linode.com` |

On a gigabit connection one test downloads roughly 1 GB.

## Controls

| Action | How |
|---|---|
| Bigger / smaller text | **Ctrl +** / **Ctrl −**, Ctrl+scroll wheel, or the A buttons |
| Reset text size | **Ctrl+0** |
| Blur / show name | **Ctrl+B** or the eye icon |
| Live meters open / closed | **Ctrl+L** or click **LIVE** |
| Next theme | **Ctrl+T** |
| Refresh hardware info | **F5** |
| Copy everything as text | **Ctrl+C** |
| Everything else | Right-click anywhere |

Settings (theme, text size, blur, window position, speed server and last result) are saved to `%AppData%\SysFetch\settings.ini`.

## Download

Get `SysFetch.exe` from the [Releases](../../releases) page and run it. The exe isn't code-signed, so the first time Windows SmartScreen may show a warning. Click **More info → Run anyway**.

## Building from source

Requires the .NET SDK (6 or newer).

```
dotnet build -c Release -o out
```

The project targets .NET Framework 4.8 (`net48`, x64), so the output is a plain Windows exe with no runtime to ship. On Windows the reference assemblies come from NuGet automatically. On Linux it can also build offline against Mono's `4.8-api` reference assemblies (`apt install mono-devel`).

| File | What it does |
|---|---|
| `SysInfo.cs` | Hardware collection: WMI, registry and Storage APIs |
| `LiveSampler.cs` | Background live meters: performance counters and NVML |
| `SpeedTest.cs` | Multi-stream download test and server list |
| `Theme.cs` | Theme palettes |
| `MainForm.cs` | Layout, drawing, gauge, menus and input |
| `Settings.cs` | `settings.ini` persistence |
