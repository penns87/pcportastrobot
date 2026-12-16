using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Management;
using System.Runtime.InteropServices;
using AstroHybrid.App.Models;

namespace AstroHybrid.App.Services
{
    public class ControllerDetector
    {
        internal const string SteamControllerType = "Steam Controller";

        // Valve's second Steam Controller on USB, Bluetooth or its wireless puck. Windows writes
        // VID_28DE&PID_1304 for USB devices and VID&0228DE_PID&1303 for Bluetooth ones.
        private static readonly Regex SteamControllerId =
            new Regex("vid[_&](?:02)?28de[_&]pid[_&]130[2-5]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public List<ControllerInfo> DetectControllers()
        {
            var controllers = new List<ControllerInfo>();

            // Keep WMI, WinMM, and XInput isolated so a WMI failure (e.g. under Wine - #59, #61)
            // never prevents WinMM and XInput detection from running.
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, Name, PNPDeviceID, Status FROM Win32_PnPEntity WHERE (PNPClass = 'GameController' OR PNPClass = 'HIDClass') AND Status = 'OK'");

                var devices = new List<(string Name, string DeviceId, string PnpId)>();
                foreach (var obj in searcher.Get())
                {
                    devices.Add((obj["Name"]?.ToString() ?? "", obj["DeviceID"]?.ToString() ?? "",
                        obj["PNPDeviceID"]?.ToString() ?? ""));
                }
                controllers.AddRange(ControllersFromDevices(devices));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WMI controller detection error: {ex.Message}");
            }

            try
            {
                var probe = new ProcessStartInfo(typeof(ControllerDetector).Assembly.Location,
                    "--probe-legacy-controllers");
                foreach (var controller in ReadLegacyProbe(probe, 5000))
                {
                    if (!controllers.Any(c => !string.IsNullOrEmpty(c.Type) && c.Type == controller.Type ||
                        string.Equals(c.Name, controller.Name, StringComparison.OrdinalIgnoreCase)))
                        controllers.Add(controller);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WinMM controller detection error: {ex.Message}");
            }

            try
            {
                DetectXInputControllers(controllers);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"XInput controller detection error: {ex.Message}");
            }

            // If no controllers found, add a generic entry
            if (controllers.Count == 0)
            {
                controllers.Add(new ControllerInfo
                {
                    Name = "No controller detected",
                    Type = "None",
                    InstanceId = "",
                    IsConnected = false
                });
            }

            return controllers;
        }

        // Windows lists every HID collection of every input device here: mice, keyboards, headsets,
        // receivers, and four to ten entries for one controller. Keep the game controllers, once each.
        internal static List<ControllerInfo> ControllersFromDevices(IEnumerable<(string Name, string DeviceId, string PnpId)> devices)
        {
            var controllers = new List<ControllerInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, deviceId, pnpId) in devices)
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                var controller = ClassifyController(name.Trim(), deviceId, pnpId, 0, 0);
                if (string.IsNullOrEmpty(controller.Type) || IsListedSteamController(controllers, controller))
                    continue;
                // One physical pad: its interfaces and collections share the vendor and product ids.
                string key = TryReadVidPid(pnpId, out ushort vid, out ushort pid)
                    ? $"{controller.Type}|{vid:X4}:{pid:X4}"
                    : $"{controller.Type}|{controller.Name}";
                if (seen.Add(key))
                    controllers.Add(controller);
            }
            return controllers;
        }

        // One Steam Controller is about ten Windows devices: a puck has a set for each of its four slots.
        internal static bool IsListedSteamController(List<ControllerInfo> controllers, ControllerInfo controller) =>
            controller.Type == SteamControllerType && controllers.Any(c => c.Type == SteamControllerType);

        // USB ids read VID_054C&PID_0CE6; Bluetooth ones put a source prefix before the vendor, as in
        // VID&0228DE_PID&1303 or VID&0002054C_PID&0CE6.
        private static readonly Regex VidPidId =
            new Regex("vid[_&](?:[0-9a-f]{4}|[0-9a-f]{2})?([0-9a-f]{4})[_&]pid[_&]([0-9a-f]{4})",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool TryReadVidPid(string pnpId, out ushort vid, out ushort pid)
        {
            vid = pid = 0;
            var match = VidPidId.Match(pnpId ?? "");
            if (!match.Success)
                return false;
            vid = Convert.ToUInt16(match.Groups[1].Value, 16);
            pid = Convert.ToUInt16(match.Groups[2].Value, 16);
            return true;
        }

        private static readonly HashSet<ushort> DualSensePids = new HashSet<ushort> { 0x0CE6, 0x0DF2 };
        private static readonly HashSet<ushort> DualShock4Pids = new HashSet<ushort> { 0x05C4, 0x09CC, 0x0BA0, 0x0BA1 };

        // Returns the device with an empty Type when it is not a game controller.
        internal static ControllerInfo ClassifyController(string name, string instanceId, string pnpId, ushort vid, ushort pid)
        {
            var controller = new ControllerInfo
            {
                Name = name,
                InstanceId = instanceId,
                IsConnected = true
            };

            var nameLower = name.ToLowerInvariant();
            var pnpLower = pnpId.ToLowerInvariant();
            if (vid == 0)
                TryReadVidPid(pnpId, out vid, out pid);
            // WinMM lists joysticks only, so everything it reports is a controller.
            bool joystick = instanceId.StartsWith("WINMM\\", StringComparison.OrdinalIgnoreCase);
            // Software buses and other system devices, not pads.
            bool systemDevice = nameLower.Contains(" bus") || nameLower.Contains("system controller") ||
                                nameLower.Contains("virtual hid framework");

            if (vid == 0x28DE && pid >= 0x1302 && pid <= 0x1305 || SteamControllerId.IsMatch(pnpId))
            {
                controller.Name = SteamControllerType;
                controller.Type = SteamControllerType;
                controller.HasHaptics = true;
                controller.HasMotionSensors = true;
            }
            else if (vid == 0x054C && DualSensePids.Contains(pid) ||
                nameLower.Contains("dualsense") || nameLower.Contains("dual sense") ||
                // Both PlayStation pads call themselves "Wireless Controller" on Bluetooth.
                nameLower.Contains("wireless controller") && !(vid == 0x054C && DualShock4Pids.Contains(pid)) ||
                pnpLower.Contains("sony") && (pnpLower.Contains("dualsense") || pnpLower.Contains("ps5")))
            {
                controller.Type = "DualSense";
                controller.HasHaptics = true;
                controller.HasTriggerEffects = true;
                controller.HasMotionSensors = true;
            }
            // Sony also makes headsets and receivers: only its controllers count.
            else if (vid == 0x054C && (DualShock4Pids.Contains(pid) || joystick || nameLower.Contains("controller")) ||
                     nameLower.Contains("dualshock 4") || nameLower.Contains("dualshock4") ||
                     pnpLower.Contains("sony") && pnpLower.Contains("dualshock"))
            {
                controller.Type = "DualShock 4";
                controller.HasHaptics = true;
                controller.HasMotionSensors = true;
            }
            else if (vid == 0x057E ||
                     nameLower.Contains("switch") || nameLower.Contains("pro controller") ||
                     pnpLower.Contains("nintendo"))
            {
                controller.Type = "Switch Pro";
                controller.HasHaptics = true;
                controller.HasMotionSensors = true;
            }
            // Microsoft also makes mice and keyboards: only pads, by name or XInput interface.
            else if (!systemDevice && (
                     vid == 0x045E && (joystick || pnpLower.Contains("&ig_") || nameLower.Contains("controller") ||
                                       nameLower.Contains("gamepad")) ||
                     nameLower.Contains("xbox") || nameLower.Contains("xinput") ||
                     pnpLower.Contains("microsoft") && (pnpLower.Contains("xbox") || pnpLower.Contains("xinput"))))
            {
                controller.Type = "Xbox";
                controller.HasHaptics = true;
                controller.HasMotionSensors = false;
                // Windows calls an Xbox pad on Bluetooth "Bluetooth LE XINPUT compatible input device".
                if (nameLower.Contains("xinput compatible"))
                    controller.Name = "Xbox Wireless Controller";
            }
            // Valve's other pads (the first Steam Controller, Steam Deck, Steam Input's virtual pad).
            else if (vid == 0x28DE || joystick ||
                     !systemDevice && (nameLower.Contains("gamepad") || nameLower.Contains("joystick") ||
                                       nameLower.Contains("game controller") || nameLower.Contains("controller")))
            {
                controller.Type = "Generic";
            }

            return controller;
        }

        internal static List<ControllerInfo> ReadLegacyProbe(ProcessStartInfo start, int timeoutMs)
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WindowStyle = ProcessWindowStyle.Hidden;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            try
            {
                using var process = Process.Start(start);
                if (process == null) return new List<ControllerInfo>();
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); process.WaitForExit(1000); } catch (InvalidOperationException) { }
                    return new List<ControllerInfo>();
                }
                if (process.ExitCode != 0 || !output.Wait(1000) || !errors.Wait(1000) ||
                    output.Result.Length > 65536) return new List<ControllerInfo>();
                return (JsonSerializer.Deserialize<List<ControllerInfo>>(output.Result) ?? new List<ControllerInfo>())
                    .Where(c => c != null && c.IsConnected && !string.IsNullOrWhiteSpace(c.Name)).Take(16).ToList();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Legacy controller probe failed: " + ex.Message);
                return new List<ControllerInfo>();
            }
        }

        internal static int RunLegacyProbe()
        {
            // A broken legacy joystick driver may raise a native access violation (#514).
            // This mode runs before the launcher's exception/dialog handlers in a disposable child.
            SetErrorMode(0x0001 | 0x0002 | 0x8000);
            try
            {
                var controllers = new List<ControllerInfo>();
                DetectWinMmControllers(controllers);
                using var output = new StreamWriter(Console.OpenStandardOutput());
                output.Write(JsonSerializer.Serialize(controllers));
                return 0;
            }
            catch (Exception) { return 1; }
        }

        [DllImport("kernel32.dll")]
        private static extern uint SetErrorMode(uint mode);

        private static void DetectWinMmControllers(List<ControllerInfo> controllers)
        {
            uint count = joyGetNumDevs();
            uint capsSize = (uint)Marshal.SizeOf<JOYCAPSW>();
            for (uint id = 0; id < count && id < 16; id++)
            {
                // WinMM exposes empty joystick slots too. Do not ask their drivers for capabilities.
                var info = new JOYINFOEX { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = 0xFF };
                if (joyGetPosEx(id, ref info) != 0)
                    continue;

                // JOYCAPSW is a native, fixed-size buffer, not a managed string-bearing out parameter.
                // Keep the buffer alive across the call and decode it only on success.
                if (!TryGetWinMmCapabilities(id, capsSize, out var caps))
                    continue;

                string rawName = string.IsNullOrWhiteSpace(caps.szPname)
                    ? $"Joystick {id + 1}"
                    : caps.szPname.Trim();
                string name = caps.wMid == 0x054C && (caps.wPid == 0x0CE6 || caps.wPid == 0x0DF2) && !rawName.ToLowerInvariant().Contains("dualsense")
                    ? $"DualSense ({rawName})"
                    : rawName;
                string instanceId = $"WINMM\\VID_{caps.wMid:X4}&PID_{caps.wPid:X4}\\{id}";
                var classified = ClassifyController(name, instanceId, instanceId, caps.wMid, caps.wPid);

                bool alreadyListed = controllers.Any(c =>
                    !string.IsNullOrEmpty(c.Type) && c.Type == classified.Type ||
                    string.Equals(c.Name, classified.Name, StringComparison.OrdinalIgnoreCase));
                if (!alreadyListed)
                    controllers.Add(classified);
            }
        }

        private static bool TryGetWinMmCapabilities(uint id, uint capsSize, out JOYCAPSW caps)
        {
            caps = default;
            IntPtr buffer = Marshal.AllocHGlobal((int)capsSize);
            try
            {
                // Drivers may leave optional fields untouched. Initialize the entire native buffer.
                Marshal.Copy(new byte[(int)capsSize], 0, buffer, (int)capsSize);
                if (joyGetDevCapsW(new UIntPtr(id), buffer, capsSize) != 0)
                    return false;
                caps = Marshal.PtrToStructure<JOYCAPSW>(buffer);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void DetectXInputControllers(List<ControllerInfo> controllers)
        {
            int xinputFound = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!TryQueryXInputState(i))
                    continue;

                xinputFound++;
                bool alreadyListed = controllers.Any(c =>
                    c.Type == "Xbox" || c.InstanceId.StartsWith("XINPUT\\", StringComparison.OrdinalIgnoreCase));
                if (!alreadyListed || xinputFound > controllers.Count(c => c.Type == "Xbox"))
                {
                    controllers.Add(new ControllerInfo
                    {
                        Name = $"XInput Controller {i + 1}",
                        Type = "Xbox",
                        InstanceId = $"XINPUT\\{i}",
                        IsConnected = true,
                        HasHaptics = true,
                        HasMotionSensors = false
                    });
                }
            }
        }

        private static bool TryQueryXInputState(uint userIndex)
        {
            try
            {
                return XInputGetState14(userIndex, out _) == 0;
            }
            catch (DllNotFoundException)
            {
                try
                {
                    return XInputGetState910(userIndex, out _) == 0;
                }
                catch (DllNotFoundException)
                {
                    return false;
                }
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct JOYCAPSW
        {
            public ushort wMid;
            public ushort wPid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax;
            public uint wNumButtons, wPeriodMin, wPeriodMax, wRmin, wRmax, wUmin, wUmax, wVmin, wVmax;
            public uint wCaps, wMaxAxes, wNumAxes, wMaxButtons;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szRegKey;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szOEMVxD;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOYINFOEX
        {
            public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos;
            public uint dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("winmm.dll")]
        private static extern uint joyGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint joyGetDevCapsW(UIntPtr uJoyID, IntPtr pjc, uint cbjc);

        [DllImport("winmm.dll")]
        private static extern uint joyGetPosEx(uint uJoyID, ref JOYINFOEX pji);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(uint dwUserIndex, out XInputState pState);

        public string GetRecommendedControllerType(List<ControllerInfo> controllers)
        {
            // Priority: DualSense > DualShock 4 > Steam Controller > Switch Pro > Xbox > Generic
            var priority = new Dictionary<string, int>
            {
                { "DualSense", 5 },
                { "DualShock 4", 4 },
                { SteamControllerType, 3 },
                { "Switch Pro", 2 },
                { "Xbox", 1 },
                { "Generic", 0 }
            };

            ControllerInfo? best = null;
            int bestPriority = -1;

            foreach (var c in controllers)
            {
                if (c.IsConnected && priority.TryGetValue(c.Type, out int p) && p > bestPriority)
                {
                    best = c;
                    bestPriority = p;
                }
            }

            return best?.Type ?? "Auto";
        }
    }
}