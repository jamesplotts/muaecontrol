# Multi-Unit AE Control

A Railroader 0.6+ mod that adds dedicated **Master/Slave Multi-Unit (MU) and DPU control** for **Diesel and Steam locomotives** (including mixed consists) with full **Auto Engineer (Waypoint mode)** support.

![Double-headed steam locomotives under Multi-Unit AE Control](docs/steam-doubleheader.jpg)

![MU Engineer tab in the Car Inspector](docs/mu-engineer-tab.jpg)

![Double-headed steam freight running under Auto Engineer Waypoint mode](docs/steam-doubleheader-road.jpg)

## Features

- **MU Engineer Tab** in the Car Inspector for all locomotives (Diesel and Steam):
  - Choose between **MU Control Disabled**, **Master Unit**, and **Slave Unit**.
  - **Slave Unit** is only selectable when another locomotive in the coupled consist is already set as **Master Unit**.
  - A **Master Unit** cannot be switched directly to **Slave Unit**.
  - Setting another locomotive in the consist to **Master Unit** automatically switches the previous Master to **Slave Unit**.
- **Distributed Power (DPU) & Mixed Consists**: Slave units work anywhere in the coupled train, whether directly behind the Master (F7-A + F7-B, GP9 + SD7, steam double-headers, or mixed steam/diesel) or mid-train / rear helpers. Steam slaves automatically adjust cutoff for their current speed.
- **Auto-Slave on Coupling**: Coupling another locomotive into a consist that already has a Master automatically switches the newly coupled locomotive into **Slave Unit** mode.
- **Safe Reset on Uncoupling**: Uncoupling a Slave unit from its Master automatically resets it to **MU Control Disabled**, sets throttle to Idle, reverser to Neutral, and applies the locomotive brake so it stops safely.
- **Clean UI**: Hides the vanilla `MU` checkbox on locomotives so there is only one place to manage MU control.
- **Full Auto Engineer Integration**: Integrates with Railroader's `AutoEngineer` and `LocomotiveAirSystem` so Waypoint mode accurately accounts for combined tractive effort and independent braking across the Master and all Slaves.

## Installation

1. Enable **Preferences > Features > Experimental > Allow Unsafe DLL Mods**.
2. Install with [Switchyard](https://github.com/jamesplotts/switchyard) or unzip `MuAeControl_<version>.zip` into `Documents/Railroader/Mods/`.
3. Enable **Multi-Unit AE Control** on the main menu's **Mods** screen.

## Changelog

### 0.3.1 (2027-01-02)
- Fixed an interaction with WaypointQueue / WaypointQueuePlus where a locomotive that coupled onto an MU consist via a coupling waypoint kept that stale waypoint in its queue and tried to back off and recouple after being disconnected. Becoming an MU Slave or uncoupling from a Master now clears any queued waypoints for that locomotive.

### 0.3.0 (2026-12-30)
- Added **MU Slave** mode option to the Selected Loco HUD mode selector dropdown (available whenever another locomotive in the consist is set as Master).
- While in **MU Slave** mode, replaces the right-hand HUD sliders/controls with a **Select Master Unit** button and displays the MU Master's name underneath; switching to another mode in the dropdown exits MU Slave mode cleanly.

### 0.2.0 (2026-12-28)
- Added full support for Steam locomotives (including articulated steam and mixed Diesel/Steam consists), with automatic speed-balanced cutoff on Steam slave units.

### 0.1.0 (2026-12-28)
- Initial release: Diesel-only MU Engineer tab in Car Inspector with Master/Slave/Disabled dropdown, DPU support, auto-slave on coupling, safe idle/brake reset on uncoupling, Master transfer, and Auto Engineer Waypoint mode integration.
