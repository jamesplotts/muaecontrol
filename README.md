# Multi-Unit AE Control

A Railroader 0.6+ mod that adds dedicated **Diesel-only Master/Slave Multi-Unit (MU) and DPU control** with full **Auto Engineer (Waypoint mode)** support.

![MU Engineer tab in the Car Inspector](docs/mu-engineer-tab.jpg)

## Features

- **MU Engineer Tab** in the Car Inspector for Diesel locomotives (Steam locomotives are excluded):
  - Choose between **MU Control Disabled**, **Master Unit**, and **Slave Unit**.
  - **Slave Unit** is only selectable when another Diesel in the coupled consist is already set as **Master Unit**.
  - A **Master Unit** cannot be switched directly to **Slave Unit**.
  - Setting another Diesel in the consist to **Master Unit** automatically switches the previous Master to **Slave Unit**.
- **Distributed Power (DPU) Support**: Slave units work anywhere in the coupled train, whether directly behind the Master (F7-A + F7-B, GP9 + SD7) or mid-train / rear helpers.
- **Auto-Slave on Coupling**: Coupling another Diesel locomotive into a consist that already has a Master automatically switches the newly coupled Diesel into **Slave Unit** mode.
- **Safe Reset on Uncoupling**: Uncoupling a Slave unit from its Master automatically resets it to **MU Control Disabled**, sets throttle to Idle, reverser to Neutral, and applies the locomotive brake so it stops safely.
- **Clean UI**: Hides the vanilla `MU` checkbox on Diesel locomotives so there is only one place to manage MU control.
- **Full Auto Engineer Integration**: Integrates with Railroader's `AutoEngineer` and `LocomotiveAirSystem` so Waypoint mode accurately accounts for combined tractive effort and independent braking across the Master and all Slaves.

## Installation

1. Enable **Preferences > Features > Experimental > Allow Unsafe DLL Mods**.
2. Install with [Switchyard](https://github.com/jamesplotts/switchyard) or unzip `MuAeControl_<version>.zip` into `Documents/Railroader/Mods/`.
3. Enable **Multi-Unit AE Control** on the main menu's **Mods** screen.

## Changelog

### 0.1.0 (2026-12-28)
- Initial release: Diesel-only MU Engineer tab in Car Inspector with Master/Slave/Disabled dropdown, DPU support, auto-slave on coupling, safe idle/brake reset on uncoupling, Master transfer, and Auto Engineer Waypoint mode integration.
