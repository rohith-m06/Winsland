<div align="center">

# Winsland (WinIsland)

**A lightweight, non-intrusive Dynamic Island for Windows 11.**

![Platform](https://img.shields.io/badge/Platform-Windows%2011-0078D4?style=for-the-badge&logo=windows11&logoColor=white)
![Framework](https://img.shields.io/badge/.NET%208-WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![Idle CPU](https://img.shields.io/badge/Idle%20CPU-0%25-00E676?style=for-the-badge)
![Focus](https://img.shields.io/badge/Focus-Zero%20Stealing-38BDF8?style=for-the-badge)

</div>

---

## How It Works

```mermaid
flowchart LR
    N["🌙 Semicircle Notch (Idle)"] -->|Hover| C{"Active Modules?"}
    C -->|None| I["🕒 Minimal Time & Battery Pill"]
    C -->|1+ Active| P["🎵 Media / 💬 WhatsApp Postcard"]
    P <-->|Mouse Wheel Scroll| S["🔵 Dynamic Page Dots"]
    E["⚡ Power / 🎵 Track / 💬 Message"] -->|Auto-Trigger| P
```

---

## At a Glance

| Surface | Trigger | What You Get |
| :--- | :--- | :--- |
| **Minimal Idle Pill** | Hover notch when idle | Current time + color-coded vector battery |
| **Media Postcard** | Playback or notch hover | Album art, live timeline scrub, `±10s` circular skip, Play/Pause |
| **WhatsApp & Beta** | Incoming toast notification | Auto-detects WhatsApp / Beta, message preview, manual reply |
| **Power Alert** | Charger plugged / low battery | Color-coded vector battery fill (`Green` / `Sky` / `Amber` / `Red`) |

---

## Explore Features

<details>
<summary><b>🎨 Obsidian Fluent Design & Organic Aurora</b></summary>

- **Semicircle Notch:** Sits cleanly at the top-center edge (`36×18`) until needed.
- **Drifting Aurora Wash:** Two soft sky-blue and navy radial clouds meander inside the capsule (paused automatically when hidden).
- **Hairline Separation:** Deep charcoal surface (`#F2101013`) with a `1px` border so it stays crisp on both light and dark wallpapers.

</details>

<details>
<summary><b>🎵 Smart Media Controls & YouTube Filtering</b></summary>

- **Compact Pill & Expanded Postcard:** Shows live track info, `Segoe UI` typography, and top-left time + top-right dynamic battery in the postcard header.
- **Quiet During Ads & Previews:** Filters out YouTube ad strings and debounces `1.2s` on browser media so quick YouTube Home thumbnail hovers don't pop up the island.

</details>

<details>
<summary><b>💬 Unified WhatsApp & WhatsApp Beta</b></summary>

- **Auto-Detection:** Hooks whichever edition (`WhatsApp` or `WhatsApp Beta`) is active via Windows toast notifications.
- **Manual Reply:** Type directly in the postcard reply box to copy your reply, dismiss the toast, and jump straight to the active WhatsApp window.

</details>

<details>
<summary><b>⚡ Zero Focus Stealing & 0% Idle CPU</b></summary>

- **Never Interrupts Typing:** Uses `WS_EX_NOACTIVATE` and `MA_NOACTIVATE` so clicking Play/Pause, scrubbing, or scrolling cards never steals focus from your active app (activating only when you click the WhatsApp reply box).
- **True Zero Idle CPU:** All timers, marquee animations, and aurora layers halt completely whenever the island collapses back into the notch.

</details>

<details>
<summary><b>🖱️ Scrollable Active Stack</b></summary>

- **One Scroll = Next Card:** Scroll the mouse wheel over an open island to slide smoothly between active modules, with dynamic page-indicator dots on the right edge when 2+ islands are active.

</details>
