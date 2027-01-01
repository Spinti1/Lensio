using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;

namespace ApexCam
{
    public static class AdbTunnel
    {
        public static string GetAdbPath()
        {
            try { return BundledSetup.GetAdbPath(); } catch { /* Preserve an existing SDK installation if extraction is unavailable. */ }
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string localAdb = Path.Combine(baseDir, "adb.exe");
            if (File.Exists(localAdb)) return localAdb;

            string toolsAdb = Path.Combine(baseDir, @"tools\adb.exe");
            if (File.Exists(toolsAdb)) return toolsAdb;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userSdk = Path.Combine(localAppData, @"Android\Sdk\platform-tools\adb.exe");
            if (File.Exists(userSdk)) return userSdk;

            return "adb.exe";
        }

        private static readonly object tunnelGate=new object();
        private static readonly HashSet<string> tunnelDevices=new HashSet<string>();

        public static readonly int[] RequiredReversePorts = new int[] { 8556, 44100, 44101 };

        public static bool SetupPortForwarding(int port = 8556)
        {
            return SetupAllReverseTunnels();
        }

        public static bool SetupAllReverseTunnels()
        {
            try
            {
                string adb = GetAdbPath();
                string devices = CheckConnectedDevices();
                if (string.IsNullOrEmpty(devices) || !devices.Contains("\tdevice"))
                {
                    // Niciun dispozitiv conectat prin USB, evitam apelul inutil reverse
                    return false;
                }

                bool configured=false;
                foreach(string line in devices.Split(new [] {'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
                    var parts=line.Split(new [] {'\t',' '},StringSplitOptions.RemoveEmptyEntries);
                    if(parts.Length<2 || parts[1]!="device" ||
                        !System.Text.RegularExpressions.Regex.IsMatch(parts[0],@"^[A-Za-z0-9_.:-]+$"))continue;
                    string serial=parts[0];
                    foreach(int p in RequiredReversePorts)
                        RunCommand(adb,"-s "+serial+" reverse tcp:"+p+" tcp:"+p);
                    lock(tunnelGate)tunnelDevices.Add(serial);
                    configured=true;
                }
                return configured;
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ADB] Error port reverse tunnels: " + ex.Message);
                return false;
            }
        }

        public static void RemovePortForwarding(int port = 8556)
        {
            try
            {
                string adb = GetAdbPath();
                lock(tunnelGate) {
                    foreach(var serial in tunnelDevices)
                        foreach(int p in RequiredReversePorts)
                            RunCommand(adb,"-s "+serial+" reverse --remove tcp:"+p);
                    tunnelDevices.Clear();
                }
            }
            catch { }
        }

        public static string CheckConnectedDevices()
        {
            try
            {
                string adb = GetAdbPath();
                return RunCommand(adb, "devices -l");
            }
            catch
            {
                return "";
            }
        }

        private static string RunCommand(string exe, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (Process p = Process.Start(psi))
                {
                    if (p != null && p.WaitForExit(2000))
                    {
                        return p.StandardOutput.ReadToEnd();
                    }
                    return "";
                }
            }
            catch
            {
                return "";
            }
        }
    }
}
