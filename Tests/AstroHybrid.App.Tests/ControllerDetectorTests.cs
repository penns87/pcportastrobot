using System;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AstroHybrid.App.Models;
using AstroHybrid.App.Services;
using Xunit;

namespace AstroHybrid.App.Tests
{
    public sealed class ControllerDetectorTests
    {
        [Fact]
        public void LegacyProbeFailureDoesNotTerminateTheLauncher()
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                "/d /c exit -1073741819");
            Assert.Empty(ControllerDetector.ReadLegacyProbe(start, 3000));
        }

        [Fact]
        public void LegacyProbeTimeoutIsBounded()
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 10 127.0.0.1");
            var timer = Stopwatch.StartNew();
            Assert.Empty(ControllerDetector.ReadLegacyProbe(start, 100));
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(3));
        }

        [Fact]
        public void LegacyProbeAcceptsControllerMetadataAndRejectsBrokenOutput()
        {
            var cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            var valid = new ProcessStartInfo(cmd,
                "/d /c echo [{\"Name\":\"Legacy joystick\",\"Type\":\"Generic\",\"IsConnected\":true}]");
            var controllers = ControllerDetector.ReadLegacyProbe(valid, 3000);
            Assert.Single(controllers);
            Assert.Equal("Legacy joystick", controllers[0].Name);
            Assert.Equal("Generic", controllers[0].Type);
            Assert.Empty(ControllerDetector.ReadLegacyProbe(new ProcessStartInfo(cmd, "/d /c echo invalid-json"), 3000));
        }

        [Theory]
        [InlineData(@"USB\VID_28DE&PID_1302\1", true)]
        [InlineData(@"HID\VID_28DE&PID_1304&MI_02&COL03\8&3ABAC17A&0&0002", true)]
        [InlineData(@"USB\VID_28DE&PID_1305&MI_06\7&6A59902&0&0006", true)]
        [InlineData(@"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&0228DE_PID&1303_REV&0001_1234&COL03\8", true)]
        [InlineData(@"HID\VID_28DE&PID_1102&MI_02\8", false)]
        [InlineData(@"HID\VID_28DE&PID_1205&MI_02\8", false)]
        [InlineData(@"HID\VID_28DE&PID_11FF&IG_00\8", false)]
        public void SecondSteamControllerIsRecognizedByItsDeviceId(string id, bool expected)
        {
            var controller = ControllerDetector.ClassifyController("HID-compliant vendor-defined device", id, id, 0, 0);
            Assert.Equal(expected ? "Steam Controller" : "Generic", controller.Type);
            Assert.Equal(expected, controller.HasMotionSensors);
            Assert.Equal(expected, controller.HasHaptics);
            Assert.False(controller.HasTriggerEffects);
            if (expected) Assert.Equal("Steam Controller", controller.Name);
        }

        [Fact]
        public void SteamControllerIsListedOnceAndPreferredOverPadsWithoutMotion()
        {
            const string id = @"HID\VID_28DE&PID_1304&MI_02&COL03\8";
            var steam = ControllerDetector.ClassifyController("USB Input Device", id, id, 0, 0);
            var xbox = new ControllerInfo { Name = "XInput Controller 1", Type = "Xbox" };
            Assert.False(ControllerDetector.IsListedSteamController(new List<ControllerInfo> { xbox }, steam));
            Assert.True(ControllerDetector.IsListedSteamController(new List<ControllerInfo> { xbox, steam }, steam));
            Assert.False(ControllerDetector.IsListedSteamController(new List<ControllerInfo> { xbox, steam }, xbox));
            Assert.Equal("Steam Controller",
                new ControllerDetector().GetRecommendedControllerType(new List<ControllerInfo> { xbox, steam }));
        }

        [Fact]
        public void OnlyGameControllersAreListedOncePerPad()
        {
            // The HID and game controller entries of a PC with a Steam Controller, an Xbox pad on
            // Bluetooth, a gaming mouse, a keyboard, a PlayStation headset and Steam Input running.
            var devices = new List<(string Name, string DeviceId, string PnpId)>();
            void Add(string name, string id) => devices.Add((name, id, id));
            Add("Bluetooth LE XINPUT compatible input device", @"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02045E_PID&0B22_REV&0523_AC8EBD41E791\9");
            Add("HID-compliant consumer control device", @"HID\VID_046D&PID_C08B&MI_01&COL02\8");
            Add("HID-compliant consumer control device", @"HID\VID_054C&PID_0FA8&MI_05&COL02\8");
            Add("HID-compliant device", @"HID\HID_DEVICE_SYSTEM_VHF\1");
            Add("HID-compliant headset", @"HID\VID_054C&PID_0FA8&MI_05&COL04\8");
            Add("HID-compliant system controller", @"HID\VID_046D&PID_C08B&MI_01&COL03\8");
            Add("HID-compliant vendor-defined device", @"HID\VID_054C&PID_0FA8&MI_05&COL01\8");
            Add("HID-compliant wireless radio controls", @"HID\VID_19F5&PID_6130&MI_02&COL05\8");
            Add("Logitech G HUB Virtual Keyboard", @"LGHUBDEVICE\VID_046D&PID_C232\1");
            Add("USB Input Device", @"USB\VID_046D&PID_C08B&MI_00\7");
            Add("USB Input Device", @"USB\VID_054C&PID_0FA8&MI_05\7");
            Add("Virtual HID Framework (VHF) HID device", @"VHF\HID_DEVICE_SYSTEM_VHF\1");
            Add("XBOX Synthetic Gamepad Bus", @"SWD\SYNTHETICGAMEPADENUM\1");
            foreach (var mi in new[] { "02", "03", "04", "05" })
            {
                Add("HID-compliant vendor-defined device", $@"HID\VID_28DE&PID_1304&MI_{mi}&COL03\8");
                Add("USB Input Device", $@"USB\VID_28DE&PID_1304&MI_{mi}\7");
            }
            Add("HID-compliant game controller", @"HID\VID_0079&PID_0006\8");
            Add("HID-compliant game controller", @"HID\VID_0079&PID_0006&COL02\8");

            var controllers = ControllerDetector.ControllersFromDevices(devices);
            Assert.Equal(new[] { "Xbox", "Steam Controller", "Generic" }, controllers.ConvertAll(c => c.Type));
            Assert.Equal("Xbox Wireless Controller", controllers[0].Name);
        }

        [Theory]
        [InlineData("DualSense Wireless Controller", @"HID\VID_054C&PID_0CE6&MI_03\8", "DualSense")]
        [InlineData("Wireless Controller", @"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&09CC\9", "DualShock 4")]
        [InlineData("USB Input Device", @"USB\VID_054C&PID_09CC\7", "DualShock 4")]
        [InlineData("HID-compliant headset", @"HID\VID_054C&PID_0FA8&MI_05&COL04\8", "")]
        [InlineData("USB Input Device", @"USB\VID_045E&PID_07A5\7", "")]
        [InlineData("HID-compliant game controller", @"HID\VID_045E&PID_02FF&IG_00\8", "Xbox")]
        [InlineData("Pro Controller", @"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002057E_PID&2009\9", "Switch Pro")]
        public void ControllersAreToldApartFromOtherInputDevices(string name, string id, string expected)
        {
            Assert.Equal(expected, ControllerDetector.ClassifyController(name, id, id, 0, 0).Type);
        }

        [Theory]
        [InlineData(@"USB\VID_28DE&PID_1304\1", 0x28DE, 0x1304)]
        [InlineData(@"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&0228DE_PID&1303_REV&0001", 0x28DE, 0x1303)]
        [InlineData(@"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6\9", 0x054C, 0x0CE6)]
        public void VendorAndProductIdsAreReadFromUsbAndBluetoothIds(string id, int vid, int pid)
        {
            Assert.True(ControllerDetector.TryReadVidPid(id, out ushort readVid, out ushort readPid));
            Assert.Equal(vid, readVid);
            Assert.Equal(pid, readPid);
        }

        [Theory]
        [InlineData(0, "auto")]
        [InlineData(4, "generic")]
        [InlineData(5, null)]
        [InlineData(6, "steam")]
        [InlineData(7, "auto")]
        [InlineData(-1, "auto")]
        public void PreferredControllerSurvivesSettingsCheckAndReachesTheGame(int saved, string? expected)
        {
            var settings = new AppSettings { Controller = saved };
            settings.Sanitize();
            var root = Path.Combine(Path.GetTempPath(), "AstroControllers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Build", "RunHybrid"));
            try
            {
                var env = new LauncherService(root).BuildEnvironmentVariables(settings, null, "NVIDIA");
                Assert.Equal(expected, env.TryGetValue("ASTROHYBRID_PAD_PREFER", out var preferred) ? preferred : null);
                Assert.Equal(expected == null, env.ContainsKey("KYTY_HOST_INPUT_ONLY"));
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void WinMmCapabilitiesUseNativeLayoutAndPointerSizedId()
        {
            var detector = typeof(ControllerDetector);
            var caps = detector.GetNestedType("JOYCAPSW", BindingFlags.NonPublic)!;
            Assert.Equal(728, Marshal.SizeOf(caps));
            Assert.Equal(4, Marshal.OffsetOf(caps, "szPname").ToInt32());
            Assert.Equal(144, Marshal.OffsetOf(caps, "szRegKey").ToInt32());
            Assert.Equal(208, Marshal.OffsetOf(caps, "szOEMVxD").ToInt32());
            var method = detector.GetMethod("joyGetDevCapsW", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(typeof(UIntPtr), method.GetParameters()[0].ParameterType);
            Assert.Equal(typeof(IntPtr), method.GetParameters()[1].ParameterType);
        }
    }
}
