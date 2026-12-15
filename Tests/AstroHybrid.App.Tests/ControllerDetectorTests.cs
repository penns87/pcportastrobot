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
