using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Management;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;

namespace LinuxHardwareCompat
{
    // ─── Data Model ────────────────────────────────────────────────────────────

    enum CompatLevel { Excellent, Good, Moderate, Poor, Unknown }

    class HardwareDevice
    {
        public string Category    = "";
        public string Name        = "";
        public string VendorId    = "";
        public string DeviceId    = "";
        public string DriverName  = "";
        public string RawDeviceId = "";
        public CompatLevel Compat = CompatLevel.Unknown;
        public string CompatNote  = "";
        public string HwProbeId   = "";
    }

    class DistroRecommendation
    {
        public string Name        = "";
        public string Description = "";
        public int    Score;
        public string Reason      = "";
        public string Website     = "";
        public Color  BadgeColor  = Color.Gray;
    }

    class CompatResult
    {
        public int    Score;
        public string Label = "";
        public Color  Color = Color.Gray;
    }

    // ─── WMI Hardware Collector ────────────────────────────────────────────────

    static class HardwareCollector
    {
        static string WmiGet(ManagementObject mo, string prop)
        {
            try { var v = mo[prop]; return v == null ? "" : v.ToString().Trim(); }
            catch { return ""; }
        }

        static string ParseVenDev(string deviceId, out string ven, out string dev)
        {
            ven = ""; dev = "";
            if (string.IsNullOrEmpty(deviceId)) return "";
            var upper = deviceId.ToUpperInvariant();
            int vi = upper.IndexOf("VEN_");
            int di = upper.IndexOf("DEV_");
            if (vi >= 0) ven = upper.Substring(vi + 4, Math.Min(4, upper.Length - vi - 4)).Split('&')[0];
            if (di >= 0) dev = upper.Substring(di + 4, Math.Min(4, upper.Length - di - 4)).Split('&')[0];
            return (ven.Length == 4 && dev.Length == 4) ? ven + ":" + dev : "";
        }

        public static List<HardwareDevice> Collect()
        {
            var devices = new List<HardwareDevice>();
            devices.AddRange(CollectCpu());
            devices.AddRange(CollectMemory());
            devices.AddRange(CollectGpu());
            devices.AddRange(CollectStorage());
            devices.AddRange(CollectNetwork());
            devices.AddRange(CollectAudio());
            devices.AddRange(CollectUsb());
            devices.AddRange(CollectPci());
            devices.AddRange(CollectBattery());
            devices.AddRange(CollectMotherboard());
            return devices;
        }

        static IEnumerable<HardwareDevice> CollectCpu()
        {
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_Processor"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name = WmiGet(mo, "Name");
                    var mfr  = WmiGet(mo, "Manufacturer");
                    CompatLevel compat; string note;
                    if (name.Contains("Intel") || mfr.Contains("Intel"))
                    { compat = CompatLevel.Excellent; note = "Intel CPUs have excellent Linux support"; }
                    else if (name.Contains("AMD") || mfr.Contains("AMD"))
                    { compat = CompatLevel.Excellent; note = "AMD CPUs have excellent Linux support"; }
                    else
                    { compat = CompatLevel.Good; note = "Most modern CPUs work well under Linux"; }

                    yield return new HardwareDevice
                    {
                        Category   = "CPU",
                        Name       = name,
                        DriverName = WmiGet(mo, "Description"),
                        Compat     = compat,
                        CompatNote = note,
                        HwProbeId  = "cpu:" + name.Replace(" ", "_")
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectMemory()
        {
            long total = 0;
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_PhysicalMemory"))
                foreach (ManagementObject mo in s.Get())
                    try { total += Convert.ToInt64(mo["Capacity"]); } catch { }

            if (total > 0)
                yield return new HardwareDevice
                {
                    Category   = "Memory",
                    Name       = "RAM " + (total / (1024*1024*1024)) + " GB",
                    Compat     = CompatLevel.Excellent,
                    CompatNote = "RAM is universally supported",
                    HwProbeId  = "mem:" + (total / (1024*1024*1024)) + "GB"
                };
        }

        static IEnumerable<HardwareDevice> CollectGpu()
        {
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_VideoController"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name = WmiGet(mo, "Name");
                    if (string.IsNullOrEmpty(name)) continue;
                    CompatLevel compat; string note;
                    var up = name.ToUpperInvariant();
                    if (up.Contains("NVIDIA"))
                    { compat = CompatLevel.Good; note = "NVIDIA works with the proprietary driver or nouveau. Install nvidia-driver package for best performance."; }
                    else if (up.Contains("AMD") || up.Contains("RADEON") || up.Contains("ATI"))
                    { compat = CompatLevel.Excellent; note = "AMD/Radeon GPUs have excellent open-source (amdgpu/radeon) support built into the Linux kernel."; }
                    else if (up.Contains("INTEL"))
                    { compat = CompatLevel.Excellent; note = "Intel integrated graphics have excellent out-of-the-box Linux support."; }
                    else
                    { compat = CompatLevel.Moderate; note = "GPU compatibility may require checking linux-hardware.org for driver availability."; }

                    var devId = WmiGet(mo, "PNPDeviceID");
                    string ven, dev;
                    var probeId = ParseVenDev(devId, out ven, out dev);

                    yield return new HardwareDevice
                    {
                        Category    = "GPU",
                        Name        = name,
                        VendorId    = ven,
                        DeviceId    = dev,
                        RawDeviceId = devId,
                        Compat      = compat,
                        CompatNote  = note,
                        HwProbeId   = string.IsNullOrEmpty(probeId) ? "gpu:" + up.Split(' ')[0] : "pci:" + probeId
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectStorage()
        {
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name  = WmiGet(mo, "Model");
                    var iface = WmiGet(mo, "InterfaceType");
                    var sizeB = WmiGet(mo, "Size");
                    long sizeGB = 0;
                    try { sizeGB = Convert.ToInt64(sizeB) / (1024L*1024*1024); } catch { }

                    CompatLevel compat; string note;
                    if (iface == "SCSI" || iface == "IDE" || iface == "USB")
                    { compat = CompatLevel.Excellent; note = iface + " storage is universally supported in Linux."; }
                    else if (name.ToUpperInvariant().Contains("NVME"))
                    { compat = CompatLevel.Excellent; note = "NVMe drives are natively supported since Linux kernel 3.3."; }
                    else
                    { compat = CompatLevel.Good; note = "Most SATA/NVMe drives work out of the box in Linux."; }

                    yield return new HardwareDevice
                    {
                        Category   = "Storage",
                        Name       = name + (sizeGB > 0 ? " (" + sizeGB + " GB)" : ""),
                        DriverName = iface,
                        Compat     = compat,
                        CompatNote = note,
                        HwProbeId  = "disk:" + name.Replace(" ", "_")
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectNetwork()
        {
            var seen = new HashSet<string>();
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_NetworkAdapter WHERE PhysicalAdapter=True"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name  = WmiGet(mo, "Name");
                    var devId = WmiGet(mo, "PNPDeviceID");
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;

                    string ven, dev;
                    var probeId = ParseVenDev(devId, out ven, out dev);
                    var up = name.ToUpperInvariant();

                    CompatLevel compat; string note;
                    if (up.Contains("INTEL"))
                    { compat = CompatLevel.Excellent; note = "Intel NICs/Wi-Fi are excellently supported (e1000e, iwlwifi drivers)."; }
                    else if (up.Contains("REALTEK") || up.Contains("RTL"))
                    { compat = CompatLevel.Good; note = "Realtek adapters are generally well supported (r8169, rtl8xxxu drivers)."; }
                    else if (up.Contains("BROADCOM") || up.Contains("BCM"))
                    { compat = CompatLevel.Moderate; note = "Broadcom may need proprietary firmware (broadcom-sta). Check linux-hardware.org."; }
                    else if (up.Contains("MEDIATEK") || up.Contains("MT76") || up.Contains("RALINK"))
                    { compat = CompatLevel.Moderate; note = "MediaTek/Ralink adapters have varying support. Check linux-hardware.org for your specific model."; }
                    else if (up.Contains("QUALCOMM") || up.Contains("ATHEROS") || up.Contains("QCA"))
                    { compat = CompatLevel.Good; note = "Qualcomm/Atheros adapters are generally well supported (ath9k, ath10k, ath11k drivers)."; }
                    else if (up.Contains("MARVELL"))
                    { compat = CompatLevel.Good; note = "Marvell adapters have decent Linux support."; }
                    else
                    { compat = CompatLevel.Moderate; note = "Check linux-hardware.org for driver availability."; }

                    bool isWifi = up.Contains("WIRELESS") || up.Contains("WI-FI") || up.Contains("WIFI") || up.Contains("802.11");
                    yield return new HardwareDevice
                    {
                        Category    = isWifi ? "Wi-Fi" : "Network",
                        Name        = name,
                        VendorId    = ven,
                        DeviceId    = dev,
                        RawDeviceId = devId,
                        Compat      = compat,
                        CompatNote  = note,
                        HwProbeId   = string.IsNullOrEmpty(probeId) ? "net:" + name.Replace(" ","_") : "pci:" + probeId
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectAudio()
        {
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_SoundDevice"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name = WmiGet(mo, "Name");
                    if (string.IsNullOrEmpty(name)) continue;
                    var up = name.ToUpperInvariant();
                    CompatLevel compat; string note;
                    if (up.Contains("INTEL") || up.Contains("HDA") || up.Contains("HIGH DEFINITION"))
                    { compat = CompatLevel.Excellent; note = "Intel HDA audio is universally supported via the snd-hda-intel driver."; }
                    else if (up.Contains("REALTEK"))
                    { compat = CompatLevel.Excellent; note = "Realtek HD Audio is well supported via ALSA/snd-hda-intel."; }
                    else if (up.Contains("AMD") || up.Contains("RADEON"))
                    { compat = CompatLevel.Excellent; note = "AMD audio (HDMI/DP) is well supported via the amdgpu driver."; }
                    else if (up.Contains("NVIDIA"))
                    { compat = CompatLevel.Good; note = "NVIDIA HDMI audio works with the proprietary driver or snd-hda-codec-hdmi."; }
                    else if (up.Contains("USB") || up.Contains("AUDIO CLASS"))
                    { compat = CompatLevel.Excellent; note = "USB audio class devices are universally supported."; }
                    else
                    { compat = CompatLevel.Good; note = "Most audio devices are supported via ALSA."; }

                    yield return new HardwareDevice
                    {
                        Category   = "Audio",
                        Name       = name,
                        Compat     = compat,
                        CompatNote = note,
                        HwProbeId  = "audio:" + name.Replace(" ","_")
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectUsb()
        {
            var seen = new HashSet<string>();
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_USBHub"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name  = WmiGet(mo, "Description");
                    var devId = WmiGet(mo, "DeviceID");
                    if (!seen.Add(devId)) continue;
                    string ven, dev;
                    var probeId = ParseVenDev(devId, out ven, out dev);
                    if (string.IsNullOrEmpty(ven)) continue;
                    yield return new HardwareDevice
                    {
                        Category    = "USB",
                        Name        = string.IsNullOrEmpty(name) ? "USB Hub" : name,
                        VendorId    = ven,
                        DeviceId    = dev,
                        RawDeviceId = devId,
                        Compat      = CompatLevel.Good,
                        CompatNote  = "USB controllers are generally well supported in Linux.",
                        HwProbeId   = string.IsNullOrEmpty(probeId) ? "usb:hub" : "usb:" + probeId
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectPci()
        {
            var seen = new HashSet<string>();
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'PCI\\\\%'"))
                foreach (ManagementObject mo in s.Get())
                {
                    var devId = WmiGet(mo, "PNPDeviceID");
                    var name  = WmiGet(mo, "Name");
                    var cls   = WmiGet(mo, "PNPClass");
                    if (!seen.Add(devId)) continue;
                    string ven, dev;
                    var probeId = ParseVenDev(devId, out ven, out dev);
                    if (string.IsNullOrEmpty(probeId)) continue;

                    var up = (cls + name).ToUpperInvariant();
                    if (up.Contains("VIDEO") || up.Contains("DISPLAY") || up.Contains("AUDIO") ||
                        up.Contains("NETWORK") || up.Contains("ETHERNET") || up.Contains("WIRELESS") ||
                        up.Contains("PROCESSOR") || up.Contains("DISK") || up.Contains("USB"))
                        continue;

                    CompatLevel compat; string note;
                    if (up.Contains("BLUETOOTH"))
                    { compat = CompatLevel.Good; note = "Bluetooth support varies; Intel/Realtek modules usually work out of the box."; }
                    else if (up.Contains("FINGERPRINT") || up.Contains("BIOMETRIC"))
                    { compat = CompatLevel.Poor; note = "Fingerprint readers often lack Linux drivers. Check linux-hardware.org."; }
                    else if (up.Contains("TOUCHPAD") || up.Contains("TRACKPAD"))
                    { compat = CompatLevel.Good; note = "Most touchpads work with the libinput driver."; }
                    else if (up.Contains("THUNDERBOLT"))
                    { compat = CompatLevel.Good; note = "Thunderbolt is supported since Linux kernel 4.13."; }
                    else if (up.Contains("CARD READER") || up.Contains("SD CARD") || up.Contains("MEMORY CARD"))
                    { compat = CompatLevel.Good; note = "SD card readers typically work via the sdhci driver."; }
                    else if (up.Contains("CAMERA") || up.Contains("WEBCAM"))
                    { compat = CompatLevel.Moderate; note = "Webcam support varies; most USB webcams work, some IR/depth cameras may not."; }
                    else
                    { compat = CompatLevel.Moderate; note = "Check linux-hardware.org for driver availability."; }

                    string category;
                    if (up.Contains("BLUETOOTH")) category = "Bluetooth";
                    else if (up.Contains("FINGERPRINT") || up.Contains("BIOMETRIC")) category = "Biometric";
                    else if (up.Contains("TOUCHPAD")) category = "Input";
                    else if (up.Contains("THUNDERBOLT")) category = "Thunderbolt";
                    else if (up.Contains("CARD READER") || up.Contains("SD")) category = "Card Reader";
                    else if (up.Contains("CAMERA") || up.Contains("WEBCAM")) category = "Camera";
                    else if (up.Contains("CHIPSET") || up.Contains("SYSTEM")) category = "Chipset";
                    else category = "Other";

                    yield return new HardwareDevice
                    {
                        Category    = category,
                        Name        = name,
                        VendorId    = ven,
                        DeviceId    = dev,
                        RawDeviceId = devId,
                        Compat      = compat,
                        CompatNote  = note,
                        HwProbeId   = "pci:" + probeId
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectBattery()
        {
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_Battery"))
                foreach (ManagementObject mo in s.Get())
                {
                    var name = WmiGet(mo, "Name");
                    if (string.IsNullOrEmpty(name)) yield break;
                    yield return new HardwareDevice
                    {
                        Category   = "Battery",
                        Name       = name,
                        Compat     = CompatLevel.Good,
                        CompatNote = "Laptop batteries are generally supported via ACPI.",
                        HwProbeId  = "bat:" + name.Replace(" ","_")
                    };
                }
        }

        static IEnumerable<HardwareDevice> CollectMotherboard()
        {
            string board = "", vendor = "";
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_BaseBoard"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        vendor = WmiGet(mo, "Manufacturer");
                        board  = WmiGet(mo, "Product");
                    }
            }
            catch { }
            if (!string.IsNullOrEmpty(board))
                yield return new HardwareDevice
                {
                    Category   = "Motherboard",
                    Name       = (vendor + " " + board).Trim(),
                    Compat     = CompatLevel.Good,
                    CompatNote = "Motherboard features (USB, SATA, PCIe) are generally well supported in Linux.",
                    HwProbeId  = "board:" + board.Replace(" ","_")
                };
        }
    }

    // ─── Compatibility Scorer ─────────────────────────────────────────────────

    static class CompatChecker
    {
        public static CompatResult OverallScore(List<HardwareDevice> devices)
        {
            if (devices.Count == 0) return new CompatResult { Score = 0, Label = "Unknown", Color = Color.Gray };
            var weights = new Dictionary<CompatLevel, int>
            {
                { CompatLevel.Excellent, 100 },
                { CompatLevel.Good,       80  },
                { CompatLevel.Moderate,   50  },
                { CompatLevel.Poor,       20  },
                { CompatLevel.Unknown,    50  }
            };
            int total = 0, count = 0;
            foreach (var d in devices)
            {
                int w = 1;
                if (d.Category == "GPU" || d.Category == "Wi-Fi" || d.Category == "Network") w = 3;
                else if (d.Category == "CPU" || d.Category == "Audio") w = 2;
                total += weights[d.Compat] * w;
                count += w;
            }
            int score = count > 0 ? total / count : 0;
            string label;
            Color color;
            if (score >= 90) { label = "Excellent"; color = Color.FromArgb(34,139,34); }
            else if (score >= 75) { label = "Good"; color = Color.FromArgb(0,128,0); }
            else if (score >= 55) { label = "Moderate"; color = Color.FromArgb(200,140,0); }
            else { label = "Poor"; color = Color.FromArgb(180,0,0); }
            return new CompatResult { Score = score, Label = label, Color = color };
        }
    }

    // ─── Distro Recommender ───────────────────────────────────────────────────

    static class DistroRecommender
    {
        public static List<DistroRecommendation> Recommend(List<HardwareDevice> devices)
        {
            bool hasNvidia   = devices.Any(d => d.Category == "GPU" && d.Name.ToUpperInvariant().Contains("NVIDIA"));
            bool hasAmd      = devices.Any(d => d.Category == "GPU" && (d.Name.ToUpperInvariant().Contains("AMD") || d.Name.ToUpperInvariant().Contains("RADEON")));
            bool hasIntelGpu = devices.Any(d => d.Category == "GPU" && d.Name.ToUpperInvariant().Contains("INTEL"));
            bool hasBroadcom = devices.Any(d => (d.Category == "Wi-Fi" || d.Category == "Network") && d.Name.ToUpperInvariant().Contains("BROADCOM"));
            bool hasBattery  = devices.Any(d => d.Category == "Battery");

            var recs = new List<DistroRecommendation>();

            // Ubuntu
            int ubuntuScore = 88;
            var ubuntuReasons = new List<string> { "Best hardware support ecosystem and largest driver database" };
            if (hasNvidia) { ubuntuScore += 5; ubuntuReasons.Add("excellent NVIDIA driver installation wizard"); }
            if (hasBroadcom) { ubuntuScore += 3; ubuntuReasons.Add("includes proprietary Broadcom firmware"); }
            recs.Add(new DistroRecommendation
            {
                Name        = "Ubuntu 24.04 LTS",
                Score       = Math.Min(ubuntuScore, 99),
                Description = "Most beginner-friendly with the largest hardware support ecosystem.",
                Reason      = string.Join("; ", ubuntuReasons),
                Website     = "https://ubuntu.com",
                BadgeColor  = Color.FromArgb(233, 84, 32)
            });

            // Linux Mint
            recs.Add(new DistroRecommendation
            {
                Name        = "Linux Mint 22",
                Score       = 87,
                Description = "Ubuntu-based with a familiar Windows-like desktop and excellent driver support.",
                Reason      = "Built on Ubuntu's hardware support; multimedia codecs pre-installed; great for Windows switchers",
                Website     = "https://linuxmint.com",
                BadgeColor  = Color.FromArgb(134, 184, 116)
            });

            // Pop!_OS
            int popScore = 82;
            var popReasons = new List<string> { "System76's distro with polished hardware support" };
            if (hasNvidia) { popScore = 92; popReasons.Insert(0, "ships separate NVIDIA ISO with drivers pre-installed — best NVIDIA experience"); }
            if (hasBattery) popReasons.Add("excellent laptop power management");
            recs.Add(new DistroRecommendation
            {
                Name        = "Pop!_OS 24.04",
                Score       = popScore,
                Description = "Ubuntu-based distro by System76 with exceptional hardware support.",
                Reason      = string.Join("; ", popReasons),
                Website     = "https://pop.system76.com",
                BadgeColor  = Color.FromArgb(72, 185, 199)
            });

            // Fedora
            int fedoraScore = 83;
            var fedoraReasons = new List<string> { "Latest kernel means best support for newer hardware" };
            if (hasAmd) { fedoraScore += 5; fedoraReasons.Add("excellent AMD GPU support with up-to-date mesa/amdgpu"); }
            if (hasIntelGpu) { fedoraScore += 3; fedoraReasons.Add("Intel GPU support is always cutting-edge on Fedora"); }
            recs.Add(new DistroRecommendation
            {
                Name        = "Fedora 41 Workstation",
                Score       = Math.Min(fedoraScore, 97),
                Description = "Cutting-edge hardware support with the latest kernel and mesa drivers.",
                Reason      = string.Join("; ", fedoraReasons),
                Website     = "https://fedoraproject.org",
                BadgeColor  = Color.FromArgb(60, 110, 180)
            });

            // openSUSE
            recs.Add(new DistroRecommendation
            {
                Name        = "openSUSE Tumbleweed",
                Score       = 80,
                Description = "Rolling release with comprehensive driver and firmware repositories.",
                Reason      = "Access to Packman repos for proprietary drivers/codecs; YaST hardware configuration tool",
                Website     = "https://www.opensuse.org",
                BadgeColor  = Color.FromArgb(115, 186, 37)
            });

            // EndeavourOS
            recs.Add(new DistroRecommendation
            {
                Name        = "EndeavourOS (Arch-based)",
                Score       = 76,
                Description = "Arch Linux with a friendly installer — latest drivers, AUR for anything missing.",
                Reason      = "AUR provides drivers for almost any hardware; rolling release keeps drivers current; large wiki",
                Website     = "https://endeavouros.com",
                BadgeColor  = Color.FromArgb(126, 65, 152)
            });

            recs.Sort((a, b) => b.Score.CompareTo(a.Score));
            return recs;
        }
    }

    // ─── hw-probe Report Generator ────────────────────────────────────────────

    static class HwProbeFormatter
    {
        public static string Generate(List<HardwareDevice> devices)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Linux Hardware Probe Report");
            sb.AppendLine("# Generated by Linux Hardware Compatibility Checker");
            sb.AppendLine("# Upload this report at: https://linux-hardware.org/?view=howto");
            sb.AppendLine("# Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine();

            string compName = "", osVer = "";
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_ComputerSystem"))
                    foreach (ManagementObject mo in s.Get())
                    { var v = mo["DNSHostName"]; if (v != null) compName = v.ToString(); }
                using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_OperatingSystem"))
                    foreach (ManagementObject mo in s.Get())
                    { var v = mo["Caption"]; if (v != null) osVer = v.ToString(); }
            }
            catch { }

            sb.AppendLine("[System]");
            sb.AppendLine("Hostname=" + compName);
            sb.AppendLine("CurrentOS=" + osVer);
            sb.AppendLine("ProbeDate=" + DateTime.Now.ToString("yyyy-MM-dd"));
            sb.AppendLine();

            var groups = devices.GroupBy(d => d.Category).OrderBy(g => g.Key);
            foreach (var cat in groups)
            {
                sb.AppendLine("[" + cat.Key + "]");
                foreach (var d in cat)
                {
                    sb.AppendLine("Device=" + d.Name);
                    if (!string.IsNullOrEmpty(d.VendorId) && !string.IsNullOrEmpty(d.DeviceId))
                        sb.AppendLine("HardwareID=" + d.VendorId + ":" + d.DeviceId);
                    if (!string.IsNullOrEmpty(d.HwProbeId))
                        sb.AppendLine("ProbeID=" + d.HwProbeId);
                    if (!string.IsNullOrEmpty(d.RawDeviceId))
                        sb.AppendLine("PnPID=" + d.RawDeviceId);
                    sb.AppendLine("LinuxCompat=" + d.Compat);
                    sb.AppendLine();
                }
            }

            sb.AppendLine("# ── PCI/USB Device Table (hw-probe format) ──");
            sb.AppendLine("# VendorID:DeviceID  Category        Name");
            foreach (var d in devices.Where(d => !string.IsNullOrEmpty(d.VendorId)))
                sb.AppendLine(d.VendorId + ":" + d.DeviceId + "  " + d.Category.PadRight(16) + "  " + d.Name);

            sb.AppendLine();
            sb.AppendLine("# To generate a full hw-probe on Linux, run:");
            sb.AppendLine("#   sudo -E hw-probe -all -upload");
            sb.AppendLine("# Or use the live ISO: https://linux-hardware.org/?view=download");

            return sb.ToString();
        }
    }

    // ─── Main Form ────────────────────────────────────────────────────────────

    class MainForm : Form
    {
        List<HardwareDevice> _devices = new List<HardwareDevice>();
        TabControl   _tabs;
        Label        _statusLabel;
        Button       _scanBtn;
        Panel        _scorePanel;
        Label        _scoreLabel;
        ProgressBar  _scoreBar;

        public MainForm()
        {
            Text          = "Linux Hardware Compatibility Checker";
            Size          = new Size(1000, 720);
            MinimumSize   = new Size(800, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor     = Color.FromArgb(245, 245, 248);
            Font          = new Font("Segoe UI", 9f, FontStyle.Regular);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildLayout();
        }

        void BuildLayout()
        {
            // ── Header ──
            var header = new Panel
            {
                Dock      = DockStyle.Top,
                Height    = 90,
                BackColor = Color.FromArgb(30, 60, 120),
                Padding   = new Padding(16, 10, 16, 10)
            };

            var titleLabel = new Label
            {
                Text      = "Linux Hardware Compatibility Checker",
                ForeColor = Color.White,
                Font      = new Font("Segoe UI", 16f, FontStyle.Bold),
                AutoSize  = true,
                Location  = new Point(16, 12)
            };
            var subtitleLabel = new Label
            {
                Text      = "Analyzes your hardware against Linux driver compatibility data",
                ForeColor = Color.FromArgb(180, 210, 255),
                Font      = new Font("Segoe UI", 9f),
                AutoSize  = true,
                Location  = new Point(18, 44)
            };
            _scanBtn = new Button
            {
                Text      = "Scan Hardware",
                Size      = new Size(140, 36),
                BackColor = Color.FromArgb(0, 170, 120),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font      = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor    = Cursors.Hand
            };
            _scanBtn.FlatAppearance.BorderSize = 0;
            _scanBtn.Click += ScanBtn_Click;
            header.Controls.AddRange(new Control[] { titleLabel, subtitleLabel, _scanBtn });
            header.Resize += (s2, e2) =>
                _scanBtn.Location = new Point(header.Width - _scanBtn.Width - 16, (header.Height - _scanBtn.Height) / 2);

            // ── Score bar ──
            _scorePanel = new Panel
            {
                Dock      = DockStyle.Top,
                Height    = 52,
                BackColor = Color.FromArgb(220, 230, 245),
                Padding   = new Padding(16, 8, 16, 8),
                Visible   = false
            };
            var scoreTitleLabel = new Label
            {
                Text      = "Overall Linux Compatibility:",
                ForeColor = Color.FromArgb(40, 40, 80),
                Font      = new Font("Segoe UI", 9f, FontStyle.Bold),
                AutoSize  = true,
                Location  = new Point(16, 16)
            };
            _scoreBar = new ProgressBar
            {
                Size     = new Size(350, 22),
                Location = new Point(220, 14),
                Maximum  = 100,
                Style    = ProgressBarStyle.Continuous
            };
            _scoreLabel = new Label
            {
                Text      = "",
                ForeColor = Color.FromArgb(40, 40, 80),
                Font      = new Font("Segoe UI", 10f, FontStyle.Bold),
                AutoSize  = true,
                Location  = new Point(582, 16)
            };
            _scorePanel.Controls.AddRange(new Control[] { scoreTitleLabel, _scoreBar, _scoreLabel });

            // ── Status ──
            _statusLabel = new Label
            {
                Text      = "Click 'Scan Hardware' to begin analysis.",
                Dock      = DockStyle.Bottom,
                Height    = 24,
                BackColor = Color.FromArgb(235, 235, 240),
                ForeColor = Color.FromArgb(80, 80, 100),
                Font      = new Font("Segoe UI", 8f),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding   = new Padding(8, 0, 0, 0)
            };

            // ── Tabs ──
            _tabs = new TabControl
            {
                Dock    = DockStyle.Fill,
                Padding = new Point(12, 6),
                Font    = new Font("Segoe UI", 9f)
            };
            _tabs.TabPages.Add(new TabPage("  Hardware Inventory  "));
            _tabs.TabPages.Add(new TabPage("  Linux Compatibility  "));
            _tabs.TabPages.Add(new TabPage("  hw-probe Report  "));
            _tabs.TabPages.Add(new TabPage("  Distro Recommendations  "));
            foreach (TabPage tp in _tabs.TabPages)
            {
                tp.BackColor = Color.FromArgb(252, 252, 254);
                tp.Padding   = new Padding(4);
            }

            Controls.Add(_tabs);
            Controls.Add(_scorePanel);
            Controls.Add(header);
            Controls.Add(_statusLabel);
        }

        void ScanBtn_Click(object sender, EventArgs e)
        {
            _scanBtn.Enabled  = false;
            _scanBtn.Text     = "Scanning...";
            _statusLabel.Text = "Scanning hardware via WMI — please wait...";
            Application.DoEvents();

            _devices = HardwareCollector.Collect();

            PopulateTabs();
            _scanBtn.Enabled  = true;
            _scanBtn.Text     = "Re-Scan";
            _statusLabel.Text = "Scan complete — " + _devices.Count + " hardware devices found.";
        }

        void PopulateTabs()
        {
            var result = CompatChecker.OverallScore(_devices);
            _scorePanel.Visible = true;
            _scoreBar.Value     = result.Score;
            _scoreLabel.Text    = result.Score + "/100 — " + result.Label;
            _scoreLabel.ForeColor = result.Color;

            BuildInventoryTab();
            BuildCompatibilityTab();
            BuildHwProbeTab();
            BuildDistroTab();
        }

        // ── Tab 1: Hardware Inventory ──
        void BuildInventoryTab()
        {
            var page = _tabs.TabPages[0];
            page.Controls.Clear();

            var tree = new TreeView
            {
                Dock          = DockStyle.Fill,
                Font          = new Font("Segoe UI", 9f),
                BackColor     = Color.White,
                BorderStyle   = BorderStyle.None,
                ShowLines     = true,
                ShowPlusMinus = true,
                FullRowSelect = true,
                Indent        = 20
            };

            foreach (var cat in _devices.GroupBy(d => d.Category).OrderBy(g => g.Key))
            {
                var catNode = new TreeNode(cat.Key + " (" + cat.Count() + ")");
                catNode.NodeFont = new Font("Segoe UI", 9f, FontStyle.Bold);
                foreach (var d in cat)
                {
                    var devNode = new TreeNode(d.Name);
                    if (!string.IsNullOrEmpty(d.VendorId))
                        devNode.Nodes.Add("Hardware ID: " + d.VendorId + ":" + d.DeviceId);
                    if (!string.IsNullOrEmpty(d.RawDeviceId))
                        devNode.Nodes.Add("PnP ID: " + d.RawDeviceId);
                    if (!string.IsNullOrEmpty(d.HwProbeId))
                        devNode.Nodes.Add("hw-probe ID: " + d.HwProbeId);
                    catNode.Nodes.Add(devNode);
                }
                catNode.Expand();
                tree.Nodes.Add(catNode);
            }

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            panel.Controls.Add(tree);
            page.Controls.Add(panel);
        }

        // ── Tab 2: Compatibility Grid ──
        void BuildCompatibilityTab()
        {
            var page = _tabs.TabPages[1];
            page.Controls.Clear();

            var grid = new DataGridView
            {
                Dock              = DockStyle.Fill,
                ReadOnly          = true,
                AllowUserToAddRows = false,
                RowHeadersVisible  = false,
                BorderStyle        = BorderStyle.None,
                BackgroundColor    = Color.White,
                GridColor          = Color.FromArgb(220, 220, 230),
                Font               = new Font("Segoe UI", 9f),
                AutoSizeRowsMode   = DataGridViewAutoSizeRowsMode.AllCells,
                SelectionMode      = DataGridViewSelectionMode.FullRowSelect,
                CellBorderStyle    = DataGridViewCellBorderStyle.SingleHorizontal
            };
            grid.ColumnHeadersDefaultCellStyle.Font      = new Font("Segoe UI", 9f, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 60, 120);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            grid.EnableHeadersVisualStyles = false;

            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Category",      Width = 110 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Device",        AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Compatibility", Width = 100 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Linux Notes",   Width = 360 });
            ((DataGridViewTextBoxColumn)grid.Columns[1]).DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            ((DataGridViewTextBoxColumn)grid.Columns[3]).DefaultCellStyle.WrapMode = DataGridViewTriState.True;

            var sortedDevices = _devices.OrderBy(d => (int)d.Compat).ThenBy(d => d.Category).ToList();
            foreach (var d in sortedDevices)
            {
                int idx = grid.Rows.Add(d.Category, d.Name, d.Compat.ToString(), d.CompatNote);
                var row = grid.Rows[idx];
                Color bg, fg;
                if      (d.Compat == CompatLevel.Excellent) { bg = Color.FromArgb(230,255,235); fg = Color.FromArgb(0,120,30); }
                else if (d.Compat == CompatLevel.Good)      { bg = Color.FromArgb(240,255,230); fg = Color.FromArgb(30,140,0); }
                else if (d.Compat == CompatLevel.Moderate)  { bg = Color.FromArgb(255,248,220); fg = Color.FromArgb(160,110,0); }
                else if (d.Compat == CompatLevel.Poor)      { bg = Color.FromArgb(255,228,225); fg = Color.FromArgb(180,0,0); }
                else                                         { bg = Color.White;                 fg = Color.DimGray; }

                row.Cells[2].Style.BackColor  = bg;
                row.Cells[2].Style.ForeColor  = fg;
                row.Cells[2].Style.Font       = new Font("Segoe UI", 9f, FontStyle.Bold);
                row.Cells[2].Style.Alignment  = DataGridViewContentAlignment.MiddleCenter;
            }

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            panel.Controls.Add(grid);
            page.Controls.Add(panel);
        }

        // ── Tab 3: hw-probe Report ──
        void BuildHwProbeTab()
        {
            var page = _tabs.TabPages[2];
            page.Controls.Clear();

            var report = HwProbeFormatter.Generate(_devices);

            var toolbar = new Panel
            {
                Dock      = DockStyle.Top,
                Height    = 40,
                BackColor = Color.FromArgb(240, 240, 245),
                Padding   = new Padding(8, 6, 8, 6)
            };

            var copyBtn = new Button
            {
                Text      = "Copy to Clipboard",
                Size      = new Size(145, 28),
                Location  = new Point(8, 6),
                BackColor = Color.FromArgb(30, 60, 120),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor    = Cursors.Hand
            };
            copyBtn.FlatAppearance.BorderSize = 0;

            var saveBtn = new Button
            {
                Text      = "Save Report...",
                Size      = new Size(120, 28),
                Location  = new Point(162, 6),
                BackColor = Color.FromArgb(60, 130, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor    = Cursors.Hand
            };
            saveBtn.FlatAppearance.BorderSize = 0;

            var linkLbl = new Label
            {
                Text      = "Upload at: https://linux-hardware.org/?view=howto",
                ForeColor = Color.FromArgb(0, 80, 180),
                Font      = new Font("Segoe UI", 9f, FontStyle.Underline),
                AutoSize  = true,
                Location  = new Point(294, 12),
                Cursor    = Cursors.Hand
            };
            linkLbl.Click += (s2, e2) => { try { Process.Start("https://linux-hardware.org/?view=howto"); } catch { } };

            toolbar.Controls.AddRange(new Control[] { copyBtn, saveBtn, linkLbl });

            var txt = new RichTextBox
            {
                Dock        = DockStyle.Fill,
                Text        = report,
                Font        = new Font("Consolas", 9f),
                BackColor   = Color.FromArgb(30, 30, 40),
                ForeColor   = Color.FromArgb(200, 220, 255),
                BorderStyle = BorderStyle.None,
                ReadOnly    = true,
                ScrollBars  = RichTextBoxScrollBars.Both,
                WordWrap    = false
            };

            copyBtn.Click += (s2, e2) => { Clipboard.SetText(report); _statusLabel.Text = "Report copied to clipboard."; };
            saveBtn.Click += (s2, e2) =>
            {
                using (var dlg = new SaveFileDialog { Filter = "Text files|*.txt|All files|*.*", FileName = "hw-probe-report.txt" })
                    if (dlg.ShowDialog() == DialogResult.OK)
                        File.WriteAllText(dlg.FileName, report);
            };

            var container = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
            container.Controls.Add(txt);
            container.Controls.Add(toolbar);
            page.Controls.Add(container);
        }

        // ── Tab 4: Distro Recommendations ──
        void BuildDistroTab()
        {
            var page = _tabs.TabPages[3];
            page.Controls.Clear();

            var recs = DistroRecommender.Recommend(_devices);

            var scroll = new Panel
            {
                Dock       = DockStyle.Fill,
                AutoScroll = true,
                Padding    = new Padding(12)
            };

            int y = 12;
            foreach (var rec in recs)
            {
                var recCopy = rec;
                var card = new Panel
                {
                    Bounds      = new Rectangle(12, y, scroll.ClientSize.Width - 28, 115),
                    BackColor   = Color.White,
                    BorderStyle = BorderStyle.FixedSingle,
                    Cursor      = Cursors.Hand
                };
                card.Tag = recCopy.Website;

                var badge = new Panel { Width = 8, Dock = DockStyle.Left, BackColor = recCopy.BadgeColor };

                var scorePanel = new Panel { Width = 76, Dock = DockStyle.Left, BackColor = Color.White };
                var recScore   = recCopy.Score;
                var recColor   = recScore >= 90 ? Color.FromArgb(34,139,34) :
                                 recScore >= 80 ? Color.FromArgb(0,150,50)  :
                                 recScore >= 70 ? Color.FromArgb(200,140,0) : Color.FromArgb(180,0,0);
                scorePanel.Paint += (s2, e2) =>
                {
                    var g  = e2.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    var rc = new Rectangle(10, 22, 52, 52);
                    using (var pen = new Pen(recColor, 5)) g.DrawEllipse(pen, rc);
                    using (var br  = new SolidBrush(recColor))
                    using (var sf  = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(recScore.ToString(), new Font("Segoe UI", 13f, FontStyle.Bold), br, rc, sf);
                };

                var textPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(8, 6, 8, 4) };

                var nameLabel = new Label
                {
                    Text      = recCopy.Name,
                    Font      = new Font("Segoe UI", 11f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(20, 40, 100),
                    AutoSize  = false,
                    Width     = 700,
                    Height    = 22,
                    Location  = new Point(8, 6)
                };
                var descLabel = new Label
                {
                    Text      = recCopy.Description,
                    Font      = new Font("Segoe UI", 9f),
                    ForeColor = Color.FromArgb(60, 60, 80),
                    AutoSize  = false,
                    Width     = 720,
                    Height    = 18,
                    Location  = new Point(8, 30)
                };
                var reasonLabel = new Label
                {
                    Text      = "Why: " + recCopy.Reason,
                    Font      = new Font("Segoe UI", 8.5f, FontStyle.Italic),
                    ForeColor = Color.FromArgb(80, 100, 140),
                    AutoSize  = false,
                    Width     = 720,
                    Height    = 34,
                    Location  = new Point(8, 50)
                };
                var urlLabel = new Label
                {
                    Text      = recCopy.Website,
                    Font      = new Font("Segoe UI", 8.5f, FontStyle.Underline),
                    ForeColor = Color.FromArgb(0, 80, 180),
                    AutoSize  = true,
                    Location  = new Point(8, 86),
                    Cursor    = Cursors.Hand
                };
                urlLabel.Click += (s2, e2) => { try { Process.Start(recCopy.Website); } catch { } };

                textPanel.Controls.AddRange(new Control[] { nameLabel, descLabel, reasonLabel, urlLabel });
                card.Controls.Add(textPanel);
                card.Controls.Add(scorePanel);
                card.Controls.Add(badge);

                card.MouseEnter += (s2, e2) => ((Panel)s2).BackColor = Color.FromArgb(248, 250, 255);
                card.MouseLeave += (s2, e2) => ((Panel)s2).BackColor = Color.White;
                card.Click += (s2, e2) => { var url = ((Panel)s2).Tag as string; if (!string.IsNullOrEmpty(url)) { try { Process.Start(url); } catch { } } };

                scroll.Controls.Add(card);
                var cardRef = card;
                scroll.Resize += (s2, e2) => { cardRef.Width = scroll.ClientSize.Width - 28; };
                y += 126;
            }

            page.Controls.Add(scroll);
        }
    }

    // ─── Entry Point ─────────────────────────────────────────────────────────

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
