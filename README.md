<div align="center">
  <img src="docs/assets/icon.png" alt="ChargeHold Logo" width="88" height="88" />
  <h1>ChargeHold — Universal Laptop Battery Charge Limiter for Windows</h1>
  <p>
    <strong>Free, open-source Windows 10 &amp; Windows 11 utility to cap laptop battery charging at 80% directly in BIOS/EC firmware — without manufacturer bloatware.</strong>
  </p>

  <p>
    <a href="https://github.com/softwarebrotherhood/ChargeHold/releases/latest"><img src="https://img.shields.io/github/v/release/softwarebrotherhood/ChargeHold?style=for-the-badge&color=10b981&label=Latest%20Release" alt="Latest Release" /></a>
    <a href="https://github.com/softwarebrotherhood/ChargeHold/releases"><img src="https://img.shields.io/github/downloads/softwarebrotherhood/ChargeHold/total?style=for-the-badge&color=0078d4&label=Downloads" alt="Total Downloads" /></a>
    <a href="https://softwarebrotherhood.github.io/ChargeHold/"><img src="https://img.shields.io/badge/Website-ChargeHold-10b981?style=for-the-badge&logo=googlechrome&logoColor=white" alt="Official Website" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=for-the-badge" alt="MIT License" /></a>
    <a href="https://ko-fi.com/softwarebrotherhood"><img src="https://img.shields.io/badge/Donate-Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Donate on Ko-fi" /></a>
  </p>
</div>

---

**ChargeHold** is a lightweight (< 20 MB RAM), zero-telemetry battery health manager for Windows laptops built with **.NET 9** and **Windows 11 Fluent UI**. Keeping a lithium-ion laptop battery constantly plugged in at 100% (4.20V+ per cell) accelerates chemical wear and battery swelling. ChargeHold communicates directly with your laptop's hardware ACPI/BIOS controller to cap charging at healthy thresholds (such as 80%) and run on **AC passthrough (0.0 W)** — replacing heavy OEM suites.

- **Download Latest Release (Installer & Portable `.exe`):** [github.com/softwarebrotherhood/ChargeHold/releases/latest](https://github.com/softwarebrotherhood/ChargeHold/releases/latest)
- **Official Website & Interactive Preview:** [softwarebrotherhood.github.io/ChargeHold](https://softwarebrotherhood.github.io/ChargeHold/)

---

## Screenshots

<div align="center">
<table>
  <tr>
    <td align="center">
      <img src="docs/assets/screenshots/dashboard-dark.png" alt="ChargeHold Dashboard in Dark Mode showing 80% BIOS Hardware Control, battery health, voltage, and cycle count" width="340" /><br />
      <sub><strong>Dashboard (Dark Mode)</strong> — 80% BIOS Hold &amp; Presets</sub>
    </td>
    <td align="center">
      <img src="docs/assets/screenshots/power-graph-dark.png" alt="ChargeHold Travel Mode and live Power and Drain Telemetry graph showing 0.0 W AC passthrough" width="340" /><br />
      <sub><strong>Travel Mode &amp; Live Power Graph</strong> — AC Passthrough (0.0 W)</sub>
    </td>
  </tr>
  <tr>
    <td align="center">
      <img src="docs/assets/screenshots/battery-alerts-dark.png" alt="ChargeHold Settings showing Start minimized to system tray and configurable 20% Low Battery Warning slider" width="340" /><br />
      <sub><strong>Startup &amp; Battery Alerts</strong> — Silent Tray &amp; Low Battery Guard</sub>
    </td>
    <td align="center">
      <img src="docs/assets/screenshots/dashboard-light.png" alt="ChargeHold Dashboard in native Windows 11 Light Mode" width="340" /><br />
      <sub><strong>Dashboard (Light Mode)</strong> — Native Windows 11 Fluent UI</sub>
    </td>
  </tr>
</table>
</div>

---

## Supported Laptop Brands & Hardware Control

| Laptop Brand | Hardware Interface | Supported Limits | Notes |
| :--- | :--- | :--- | :--- |
| **HP** *(ProBook, EliteBook, ZBook, Pavilion, Envy)* | `root\HP\InstrumentedBIOS` | `80%`, `85%` (Adaptive), `100%` | Battery Health Manager & legacy Battery Care Function |
| **Lenovo ThinkPad** *(T440, T480, X1, P-Series, etc.)* | `\\.\IBMPmDrv` + `PWRMGRV` | Custom `40%–100%` + Start Hysteresis | **Single & Dual-Battery (Power Bridge)** support, persists across reboots |
| **Lenovo IdeaPad / Legion / Yoga / ThinkBook** | `\\.\EnergyDrv` (`AcpiVpc`) | Conservation (`60–80%`), `100%` | Works without Lenovo Vantage installed |
| **ASUS** *(ROG, TUF, ZenBook, VivoBook)* | `\\.\ATKACPI` (G-Helper protocol) + WMNB | Custom `40%–100%` | Direct ACPI control without Armoury Crate / MyASUS |
| **Dell** *(XPS, Latitude, Precision, Inspiron)* | `root\dcim\sysman` (`DCIM_BIOSService`) | Custom `55%–100%`, AC Use, Adaptive | Supports Dell Command \| Monitor custom start/stop thresholds |
| **Acer** *(Swift, Aspire, Nitro, Predator)* | `root\wmi:BatteryControl` | `80%`, `100%` | Native Acer Care Center / AcerSense hardware cap |
| **Samsung** *(Galaxy Book)* | Samsung Battery Life Extender | `80%`, `85%`, `100%` | Hardware protection mode |
| **Microsoft Surface** | `root\surface` UEFI Limit | `50%`, `80%`, `100%` | Kiosk/dock & smart charging thresholds |
| **LG Gram** | `root\WMI:LG_BatteryManagement` | `80%`, `100%` | LG Battery Care extender mode |
| **All Other Windows Laptops** | Persistent Smart Alert Monitor | Custom `40%–100%` | Windows tray alerts & optional sound chime |

---

## Key Features

- **Clean Dashboard + Settings & Advanced View:** Everyday charge presets, Travel Mode, and live telemetry graph upfront; custom sliders, hysteresis, dual-battery targeting, startup options, and diagnostics tucked neatly inside **Settings & Advanced**.
- **Dual-Battery Support:** Detects both internal and external packs simultaneously (e.g., ThinkPad T440/T480), showing per-battery health & charge cards and independent target controls.
- **Real-Time Power & Drain Graphs:** Hardware-accelerated vector graph showing charger input (`+W`), discharge drain (`-W`), `0.0 W` AC passthrough, cell voltage (`V`), and cycle counts.
- **Smart Battery & Charger Notifications:** Configurable **Low Battery warning** (default `20%`, adjustable `10%–40%`), **Charge Limit Reached** notifications (`80%`, `100%`, or custom), and instant **AC charger plug / unplug** alerts.
- **Smart Travel Mode (100% Top-Up):** Temporarily charges to 100% for travel and automatically restores your 80% health limit as soon as you unplug AC power.
- **Start Minimized to System Tray:** Silent background boot (`--minimized`) with a color-coded live percentage ring in the Windows taskbar tray and single-instance wakeup.
- **Native Dark & Light Fluent Theme:** Automatically adapts in real time to your Windows 10/11 system theme.
- **100% Private & Lightweight:** Under 20 MB RAM, zero ads, zero accounts, zero telemetry, with verifiable `SHA256SUMS.txt` on every release.

---

## Quick Install

### Option 1: Windows Setup Installer or Portable `.exe` (Recommended)
1. Download **`ChargeHold-Setup-v1.6.0.exe`** (Windows 10/11 64-bit Installer with optional silent tray startup) or **`ChargeHold-Portable-v1.6.0.exe`** (single-file portable binary, no install needed) from [GitHub Releases](https://github.com/softwarebrotherhood/ChargeHold/releases/latest).
2. Run as Administrator for BIOS/EC hardware threshold writes (or click **Restart as Admin** inside *Settings & Advanced*).

### Option 2: Build & Test From Source (.NET 9 SDK)
```powershell
git clone https://github.com/softwarebrotherhood/ChargeHold.git
cd ChargeHold

# Build and run unit tests
dotnet build ChargeHold.sln
dotnet test ChargeHold.sln

# Launch ChargeHold
dotnet run --project src/ChargeHold.UI/ChargeHold.UI.csproj

# Package local Windows Installer (.exe) & Portable executable
.\build-installer.ps1
```

---

## Frequently Asked Questions

**Does limiting battery charge to 80% really extend laptop battery life?**  
Yes. Lithium-ion batteries degrade fastest when held at 100% charge (~4.20V/cell) while warm on AC power. Capping at 80% (~4.05V/cell) switches power to AC passthrough and can extend usable cycle lifespan by 2–3×.

**Will my charge limit persist after restarting Windows?**  
Yes. Hardware thresholds are written directly to BIOS/EC NVRAM (and ThinkPad `PWRMGRV` registry keys), and all app preferences (including Smart Alert thresholds, theme, and Travel Mode restore limits) are persisted locally in `%LocalAppData%\ChargeHold\settings.json`.

**My laptop isn't changing hardware limits — how do I report it?**  
Open **Settings & Advanced → Copy Info** to copy a sanitized hardware summary (manufacturer, model, detected driver, battery count — no personal data) and open a [GitHub Issue](https://github.com/softwarebrotherhood/ChargeHold/issues).

---

## Disclaimer & Limitation of Liability

**ChargeHold** is free, open-source software provided **"AS IS"**, without warranty of any kind, express or implied, under the [MIT License](LICENSE). Because ChargeHold interfaces with low-level hardware power management drivers, ACPI/WMI interfaces, Windows Registry keys, and laptop BIOS/Embedded Controller settings, you use this software **strictly at your own risk**.

The author (**SoftwareBrotherHood**) and contributors assume **no responsibility or liability** for any hardware damage, battery wear, firmware/BIOS issues, data loss, warranty impact, or unexpected system behavior resulting from the use or misuse of this application. Always verify compatibility with your laptop manufacturer's guidelines before modifying power or BIOS settings.

---

## Changelog & Support

- See [CHANGELOG.md](CHANGELOG.md) for release history.
- If **ChargeHold** helps protect your laptop battery, consider supporting independent open-source development:

[![Donate on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/softwarebrotherhood)
