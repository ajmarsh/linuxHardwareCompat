# Linux Hardware Compatibility Checker

A standalone Windows `.exe` that scans Device Manager via WMI and reports how well your hardware is supported under Linux. No installation required.

![.NET 4.8](https://img.shields.io/badge/.NET-4.8-blue)
![Platform](https://img.shields.io/badge/platform-Windows-lightgrey)

## Features

- **Hardware Inventory** — full device tree pulled from WMI (CPU, GPU, RAM, storage, network, Wi-Fi, audio, Bluetooth, USB, battery, and more)
- **Linux Compatibility ratings** — color-coded per device (Excellent / Good / Moderate / Poor) with driver notes
- **hw-probe report** — formatted output with PCI/USB vendor:device IDs, copyable and saveable, compatible with [linux-hardware.org](https://linux-hardware.org)
- **Distro Recommendations** — scored suggestions (Ubuntu, Linux Mint, Pop!_OS, Fedora, openSUSE, EndeavourOS) tuned to your specific hardware

## Download

Grab the latest signed release from the [Releases](../../releases/latest) page.

## Building from source

Requires .NET SDK 8+ (for MSBuild) and .NET Framework 4.8 (included in Windows 10/11):

```powershell
dotnet build LinuxHardwareCompat.csproj --configuration Release
```

Or use the legacy script (no SDK needed — uses the built-in .NET 4 compiler):

```powershell
.\build.ps1
```

---

## Setting up Automated Signing (SignPath)

The GitHub Actions workflow in `.github/workflows/build-sign-release.yml` builds the exe, submits it to [SignPath.io](https://signpath.io) for code signing, and publishes a GitHub Release — all automatically when you push a version tag.

### Step 1 — Apply for free open-source signing

1. Go to [signpath.io/product/open-source](https://signpath.io/product/open-source)
2. Click **Apply now** and fill in the form — link to this GitHub repo
3. Approval usually takes 1–3 business days

### Step 2 — Configure your SignPath project

Once approved, in your SignPath dashboard:

1. **Create a Project** named `linuxhardwarecompat` (must match `project-slug` in the workflow)
2. **Create an Artifact Configuration** named `exe-authenticode`:
   - Add a **PE file** (`.exe`) signing step with the **Authenticode** method
3. **Create a Signing Policy** named `release-signing`:
   - Set it to use your issued certificate
   - Enable **GitHub Actions** as a trusted build system and point it at `ajmarsh/linuxHardwareCompat`

### Step 3 — Add secrets to GitHub

In your repo → **Settings → Secrets and variables → Actions**:

| Type | Name | Value |
|------|------|-------|
| Secret | `SIGNPATH_API_TOKEN` | CI User API token from SignPath → Settings → API tokens |
| Variable | `SIGNPATH_ORG_ID` | Your Organization ID from SignPath → Settings (looks like a UUID) |

### Step 4 — Trigger a release

Push a version tag — the workflow runs automatically:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The Actions tab will show three jobs: **Build → Sign → Release**. When complete, a signed `.exe` appears under [Releases](../../releases).

---

## How the compatibility ratings work

| Rating | Meaning |
|--------|---------|
| **Excellent** | Out-of-the-box support, driver in mainline kernel |
| **Good** | Works well, may need a firmware package from the distro repo |
| **Moderate** | Driver exists but may need manual installation or a proprietary package |
| **Poor** | Limited or no Linux driver — verify at [linux-hardware.org](https://linux-hardware.org) |

The overall score weights GPU and Wi-Fi 3× more heavily than other devices, since they are the most common Linux compatibility pain points.
