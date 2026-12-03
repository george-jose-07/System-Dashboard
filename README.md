<img width="200" height="200" alt="Icon" src="https://github.com/user-attachments/assets/8a2f23ac-f2c6-4ba6-afaf-f24e5774e909" />


# System Dashboard

A small, always-available system monitor for Windows 10 and 11. It floats on your screen as a compact card, expands
into a full dashboard, and can also live on the taskbar or on the desktop as a thin strip. It is a native
program (one `SystemDashboard.exe`), light on CPU and memory, and keeps its data in plain files next to it.

## Quick start

1. Double-click `build.bat`. Nothing needs to be installed: Windows already contains the .NET Framework 4.8 and its
   C# compiler.
2. Run the `SystemDashboard.exe` that appears in the same folder.
3. Everything is controlled from the window itself: the sliders button in the title bar opens **Settings**.


## What you get

### The window
- **Small view:** a CPU ring, GPU / RAM / Disk readouts, network speed and the connection. Text is measured and
  shortened with "..." when space runs out, so nothing overlaps at any size.
- **Expanded view:** three tabs, **System**, **Network** and **About**. If the window is short, the System and Network
  tabs scroll with the mouse wheel or touchpad and a thin scroll bar appears; the bottom buttons stay in place.
- **Status line:** a green, amber or red lamp at the top says "All systems normal" or names what needs attention.
- Drag any edge to resize (each view remembers its own size), snap to screen corners, stay on top, hide while a
  full-screen app or game runs, click-through mode, and pause when you are away from the PC.
- Themes: several dark themes, Light, and **Auto** (follows Windows light / dark mode).
- No right-click menu on the dashboard: everything is on the pages and in Settings.

### System tab
CPU / GPU and memory graphs for the last 2 minutes, NVIDIA GPU temperature, power and clocks, uptime, one bar per CPU
core, drives (and battery on laptops), the top processes by CPU and by RAM, and the buttons **View history** and
**Alerts log**.

### Network tab
- The connection: Ethernet or Wi-Fi name, signal, band, channel, adapter, IP and gateway.
- Router and internet ping (a web check is used when ping is blocked), and outages with a red banner while the
  internet is down.
- **Data since** the start of your billing period (download, upload, today, and your monthly limit if you set one).
- Traffic graph, and four panels:
  - **Devices:** what is on your network, with name, IP, a maker guess and "new" for the last 24 hours. Click one to
    give it your own name.
  - **Wi-Fi:** nearby networks with band, channel and signal, and the quietest channels.
  - **DNS:** each DNS server of your connection, whether it answers and how fast.
  - **Speed:** the last result, the next automatic test, and recent results (red below your slow limit).
- Buttons: **Run speed test** and **Dashboard** (a web page of your network history).

### About tab
A spec sheet of this PC: maker and model, processor, graphics with driver and display, memory modules, disks,
Windows, motherboard and BIOS. It is read once and saved, so it costs nothing afterwards. **Rescan** reads it again and
**Copy details** puts it on the clipboard. Serial numbers are not read.

### Alerts
High CPU, GPU and memory use, low disk space, low battery, internet back after an outage, slow internet, a new
device on your network, DNS not answering, and your monthly data limit at 80% and 100%.
- Alerts are saved to `alerts.csv` and shown as a popup that never steals focus.
- Turn popups off and alerts are still saved; turn alerts off and nothing is saved.
- Popup sound: Off, Soft, or a louder tone for red alerts.

### Taskbar mini widget
A small see-through readout on the taskbar (status dot, CPU, RAM; "NET down" in red when the internet is down) that
adapts to a light or dark taskbar. Click to open or minimize the dashboard, right-click for a short menu, and rest
the mouse on it for a hover card with the key numbers. It hides while a full-screen program runs.

### Desktop widget
A thin strip on the desktop with CPU, GPU, RAM, download, upload, date and time. It stays above the wallpaper and
below every program, never shows in the taskbar, and can be **Panel** or **Transparent**. Hold the dots at its left
end to move it. Turn it on in Settings.

### History and reports
Usage is recorded every 5 seconds into monthly files. Web pages built from them open in your browser: **View history**,
**Network dashboard**, **Provider report** and **Alerts log**. You can keep history always or for 3 months to 2 years;
older months are compressed or deleted.

## Settings
Theme, refresh rate, GPU sensors, every alert switch and threshold, popup sound, automatic speed test, desktop
widget, taskbar widget position, always on top, start with Windows, keep running when closed, window size and reset,
history and reports, log detail, network monitoring on / off, the data folder, and Exit.

## Your data
Everything is stored in the `MonitorData` folder next to the .exe, as plain files you can open or delete:

| File | Contents |
|---|---|
| `settings.json` | Your settings |
| `alerts.csv` | Alerts that were raised |
| `outages.csv` | Internet outages |
| `speedtests.csv` | Speed test results |
| `usage.json` | Data used per billing period |
| `devices.json`, `device-events.csv` | Named devices and new-device events |
| `device-info.json` | The saved PC spec sheet |
| `history-YYYY-MM.csv`, `network-YYYY-MM.csv` | Monthly history |
| `widget.log` | Troubleshooting log |

Nothing is sent anywhere; the only network activity is the pings, DNS checks and speed tests you see in the app.

## Not included yet
A full connection test with traceroute, DNS shield (it changes DNS settings and needs administrator rights), frosted
glass behind the window, buttons inside popups, and the expand / collapse animation.

## Project layout
| Path | Purpose |
|---|---|
| `build.bat` | Builds `SystemDashboard.exe` with the compiler that ships with Windows |
| `SystemDashboard.csproj` | Optional, for Visual Studio 2022 or `dotnet build` |
| `app.manifest`, `app.ico` | Windows manifest (DPI, compatibility) and the app icon |
| `src\` | The C# source (window, drawing, sampling, network, alerts, taskbar and desktop widgets, history) |
| `web\` | The history page template and the maker lookup table, both embedded in the .exe |

Requirements: Windows 10 or 11. NVIDIA details need an NVIDIA driver; everything else works on any hardware.



<img width="320" alt="Screenshot 2026-12-03 202606" src="https://github.com/user-attachments/assets/21a175c4-1371-463e-94a4-cc0090281e65" />
<img width="320" alt="Screenshot 2026-12-03 202634" src="https://github.com/user-attachments/assets/3e2f7f11-b796-4f0c-a177-c0749e315d65" />
<img width="320" alt="Screenshot 2026-12-03 202658" src="https://github.com/user-attachments/assets/1528891f-f40d-4b12-983c-8a7849853aab" />
<img width="320" alt="Screenshot 2026-12-03 202713" src="https://github.com/user-attachments/assets/a718d187-26e8-4687-a0fe-58c96d7ce11d" />
<img width="320" alt="Screenshot 2026-12-03 202727" src="https://github.com/user-attachments/assets/042c0fc2-7d60-41d3-a827-50fd15befcd4" />
<img width="320" alt="Screenshot 2026-12-03 202741" src="https://github.com/user-attachments/assets/f02db910-7c72-4395-8e33-8ba40cd1e000" />

<img width="1920" height="1080" alt="Screenshot 2026-12-03 203030" src="https://github.com/user-attachments/assets/f48fbe04-909c-4fe7-b5b2-59287cd4d88a" />

<img width="1920" height="1080" alt="Screenshot 2026-12-03 203040" src="https://github.com/user-attachments/assets/2b5ed2b5-6616-4811-b86c-663c02fb988c" />

<img width="1920" height="1080" alt="Screenshot 2026-12-03 203049" src="https://github.com/user-attachments/assets/40992a71-699b-4f51-b023-ecbeca15eda4" />

<img width="1920" height="1080" alt="Screenshot 2026-12-03 203100" src="https://github.com/user-attachments/assets/461bcf09-7b88-49e9-a66e-b3505bac10e0" />


