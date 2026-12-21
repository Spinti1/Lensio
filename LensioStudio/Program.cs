using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("2.11.19.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.11.19.0")]
[assembly: System.Reflection.AssemblyTitle("LensioStudio")]
[assembly: System.Reflection.AssemblyProduct("LensioStudio")]
[assembly: System.Reflection.AssemblyDescription("LensioStudio virtual camera and audio studio")]

namespace ApexCam
{
    internal static class StudioLog
    {
        private const long MaxFileBytes = 1024 * 1024;
        private static readonly object Gate = new object();

        public static void Event(string category, string message) { Write("app.log", category, message); }
        public static void Error(string category, Exception error) { Write("crash.log", category, error.ToString()); }

        private static void Write(string fileName, string category, string message)
        {
            try
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LensioStudio", "logs");
                if (message.Length > 4096) message = message.Substring(0, 4096);
                string entry = DateTimeOffset.Now.ToString("o") + " [" + category + "] " + message + Environment.NewLine;
                int entryBytes = System.Text.Encoding.UTF8.GetByteCount(entry);
                lock (Gate)
                {
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, fileName);
                    var current = new FileInfo(path);
                    if (current.Exists && current.Length + entryBytes > MaxFileBytes)
                    {
                        string previous = path + ".1";
                        File.Delete(previous);
                        File.Move(path, previous);
                    }
                    File.AppendAllText(path, entry);
                }
            }
            catch { /* Diagnostics must not interrupt streaming or startup. */ }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        private const int SW_RESTORE = 9;

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern bool SetDllDirectory(string path);
        [DllImport("kernel32.dll")]private static extern bool SetDefaultDllDirectories(uint flags);

        [STAThread]
        static void Main(string[] args)
        {
            SetDllDirectory("");
            SetDefaultDllDirectories(0x800|0x400); // System32 and explicitly added directories; never the current directory/PATH.
            // Do not load optional runtimes or start camera/network workers in the elevated helper.
            if(args.Length!=0){
                int parent;
                if(args.Length==4 && args[0]=="--setup" && int.TryParse(args[2],out parent)){
                    try{UpdateSetup.Run(args[1],parent,args[3]);}catch(Exception error){MessageBox.Show("Unable to open Setup: "+error.Message,"LensioStudio Setup");}
                    return;
                }
                Environment.Exit(args.Length==1&&args[0]=="--install-virtual-camera"?BundledSetup.InstallCameraElevated():87);return;
            }
            try { WebReceiverRuntime.Initialize(); } catch { /* Native Android reception remains available if the optional web engine cannot start. */ }
            bool isFirstInstance;
            using (Mutex mutex = new Mutex(true, "Local\\ApexPhoneSharePC_App_Singleton_Mutex_v2", out isFirstInstance))
            {
                if (!isFirstInstance)
                {
                    try
                    {
                        Process current = Process.GetCurrentProcess();
                        foreach (Process p in Process.GetProcessesByName(current.ProcessName))
                        {
                            if (p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero)
                            {
                                ShowWindow(p.MainWindowHandle, SW_RESTORE);
                                SetForegroundWindow(p.MainWindowHandle);
                                break;
                            }
                        }
                    }
                    catch { }
                    return;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, ev) =>
                {
                    StudioLog.Error("UI", ev.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
                {
                    var error = ev.ExceptionObject as Exception;
                    if (error != null) StudioLog.Error("Unhandled exception", error);
                };

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Intercept and DROP mouse wheel messages for all TrackBars and closed ComboBoxes globally!
                Application.AddMessageFilter(new ScrollValueLockFilter());
                Application.Run(new MainForm());
            }
        }
    }

    // Global Message Filter: Prevents ANY slider, trackbar, or combobox from changing its value on mouse wheel scroll
    public class ScrollValueLockFilter : IMessageFilter
    {
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_MOUSEHWHEEL = 0x020E;

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
            public POINT(int x, int y) { this.x = x; this.y = y; }
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == WM_MOUSEWHEEL || m.Msg == WM_MOUSEHWHEEL)
            {
                // 1. Check control from message target handle
                Control c = Control.FromHandle(m.HWnd);

                // 2. Also check control under the mouse cursor directly
                if (c == null)
                {
                    int x = (short)(m.LParam.ToInt32() & 0xFFFF);
                    int y = (short)((m.LParam.ToInt32() >> 16) & 0xFFFF);
                    IntPtr hUnderMouse = WindowFromPoint(new POINT(x, y));
                    if (hUnderMouse != IntPtr.Zero)
                    {
                        c = Control.FromHandle(hUnderMouse);
                    }
                }

                // 3. Fallback to Cursor.Position
                if (c == null)
                {
                    Point curPos = Cursor.Position;
                    IntPtr hCur = WindowFromPoint(new POINT(curPos.X, curPos.Y));
                    if (hCur != IntPtr.Zero)
                    {
                        c = Control.FromHandle(hCur);
                    }
                }

                while (c != null)
                {
                    // Block TrackBar completely on mouse wheel
                    if (c is TrackBar) return true;

                    // Block ComboBox on mouse wheel unless popup dropdown list is visibly open
                    ComboBox cb = c as ComboBox;
                    if (cb != null)
                    {
                        if (!cb.DroppedDown) return true;
                    }
                    if (c is NumericUpDown) return true;
                    c = c.Parent;
                }
            }
            return false;
        }
    }
}
