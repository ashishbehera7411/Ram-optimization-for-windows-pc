using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Auto RAM Optimizer")]
[assembly: AssemblyDescription("Windows notification-area RAM optimizer")]
[assembly: AssemblyCompany("Ashish Behera")]
[assembly: AssemblyProduct("Auto RAM Optimizer")]
[assembly: AssemblyCopyright("Made by Ashish Behera")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace AutoRamOptimizer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            using (MutexHandle mutex = new MutexHandle(out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "Auto RAM Optimizer is already running. Check the notification area.",
                        "Auto RAM Optimizer",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool background = Array.Exists(args, delegate(string arg)
                {
                    return string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase);
                });
                bool cleanOnly = Array.Exists(args, delegate(string arg)
                {
                    return string.Equals(arg, "--clean", StringComparison.OrdinalIgnoreCase);
                });

                if (cleanOnly)
                {
                    CleanResult result = RamCleaner.Clean();
                    MessageBox.Show(
                        string.Format(
                            "Cleanup finished.\r\n\r\nProcess working sets trimmed: {0}\r\nUnavailable or failed: {1}",
                            result.Trimmed,
                            result.Failed),
                        "Auto RAM Optimizer",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.Run(new OptimizerContext(!background));
            }
        }
    }

    internal sealed class MutexHandle : IDisposable
    {
        private readonly System.Threading.Mutex mutex;

        public MutexHandle(out bool createdNew)
        {
            mutex = new System.Threading.Mutex(true, "Local\\AutoRamOptimizer", out createdNew);
        }

        public void Dispose()
        {
            mutex.Dispose();
        }
    }

    internal sealed class CleanResult
    {
        public int Examined;
        public int SkippedSmall;
        public int Trimmed;
        public int AccessDenied;
        public int Exited;
        public int Failed;
        public ulong AvailableBefore;
        public ulong AvailableAfter;
    }

    internal static class RamCleaner
    {
        private static readonly string[] ExcludedProcesses = new string[]
        {
            "System", "Idle", "Registry", "csrss", "wininit",
            "winlogon", "services", "lsass", "smss"
        };
        private const int ProcessSetQuota = 0x0100;
        private const int ProcessQueryInformation = 0x0400;
        private const long MinimumWorkingSetBytes = 32L * 1024L * 1024L;

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyWorkingSet(IntPtr processHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        public static CleanResult Clean()
        {
            CleanResult result = new CleanResult();
            int currentProcessId = Process.GetCurrentProcess().Id;
            result.AvailableBefore = RamMemory.GetAvailablePhysical();

            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    if (process.Id == currentProcessId)
                    {
                        continue;
                    }

                    try
                    {
                        if (Array.Exists(ExcludedProcesses, delegate(string name)
                            {
                                return string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase);
                            }))
                        {
                            continue;
                        }

                        if (process.WorkingSet64 < MinimumWorkingSetBytes)
                        {
                            result.SkippedSmall++;
                            continue;
                        }

                        result.Examined++;
                        IntPtr processHandle = OpenProcess(
                            ProcessSetQuota | ProcessQueryInformation,
                            false,
                            process.Id);
                        if (processHandle == IntPtr.Zero)
                        {
                            RecordFailure(result, Marshal.GetLastWin32Error());
                            continue;
                        }

                        try
                        {
                            if (EmptyWorkingSet(processHandle))
                            {
                                result.Trimmed++;
                            }
                            else
                            {
                                RecordFailure(result, Marshal.GetLastWin32Error());
                            }
                        }
                        finally
                        {
                            CloseHandle(processHandle);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        result.Exited++;
                    }
                    catch (System.ComponentModel.Win32Exception exception)
                    {
                        RecordFailure(result, exception.NativeErrorCode);
                    }
                }
            }

            result.AvailableAfter = RamMemory.GetAvailablePhysical();
            return result;
        }

        private static void RecordFailure(CleanResult result, int errorCode)
        {
            if (errorCode == 5 || errorCode == 1346)
            {
                result.AccessDenied++;
            }
            else if (errorCode == 6 || errorCode == 87 || errorCode == 1168)
            {
                result.Exited++;
            }
            else
            {
                result.Failed++;
            }
        }
    }

    internal sealed class OptimizerContext : ApplicationContext
    {
        private const int DefaultIntervalMinutes = 30;
        private const int MinimumIntervalMinutes = 5;
        private const int MaximumIntervalMinutes = 1440;
        private const int DefaultThresholdPercent = 85;
        private const int MinimumThresholdPercent = 70;
        private const int MaximumThresholdPercent = 95;
        private const string SettingsSubKey = @"Software\AutoRamOptimizer";
        private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AutoRamOptimizer";
        private const string StartupValueName = "AutoRamOptimizer";
        private const string UninstallerFileName = "Uninstall.ps1";

        private readonly NotifyIcon trayIcon;
        private readonly Icon trayAppIcon;
        private readonly ToolStripMenuItem startupMenuItem;
        private readonly ToolStripMenuItem intervalMenuItem;
        private readonly ToolStripMenuItem thresholdMenuItem;
        private readonly Timer timer;
        private SettingsForm settingsForm;
        private int intervalMinutes;
        private int thresholdPercent;
        private DateTime nextCleanup;
        private bool installed;
        private bool darkMode;

        public OptimizerContext(bool showSettings)
        {
            intervalMinutes = ReadInterval();
            thresholdPercent = ReadThreshold();
            installed = IsInstalledPath(Process.GetCurrentProcess().MainModule.FileName);
            nextCleanup = DateTime.MinValue;

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem openItem = new ToolStripMenuItem("Open Auto RAM Optimizer");
            openItem.Click += delegate { ShowSettings(); };
            menu.Items.Add(openItem);

            ToolStripMenuItem cleanItem = new ToolStripMenuItem("Clean RAM now");
            cleanItem.Click += delegate { CleanNow(true); };
            menu.Items.Add(cleanItem);

            intervalMenuItem = new ToolStripMenuItem("Clean interval");
            AddIntervalOption(intervalMenuItem, 5);
            AddIntervalOption(intervalMenuItem, 15);
            AddIntervalOption(intervalMenuItem, 30);
            AddIntervalOption(intervalMenuItem, 60);
            AddIntervalOption(intervalMenuItem, 120);
            menu.Items.Add(intervalMenuItem);

            thresholdMenuItem = new ToolStripMenuItem("Automatic cleanup threshold");
            AddThresholdOption(thresholdMenuItem, 80);
            AddThresholdOption(thresholdMenuItem, 85);
            AddThresholdOption(thresholdMenuItem, 90);
            AddThresholdOption(thresholdMenuItem, 95);
            menu.Items.Add(thresholdMenuItem);

            startupMenuItem = new ToolStripMenuItem("Start with Windows");
            startupMenuItem.CheckOnClick = true;
            startupMenuItem.Checked = IsStartupEnabled();
            startupMenuItem.Enabled = installed;
            startupMenuItem.Click += delegate
            {
                try
                {
                    SetStartupEnabled(startupMenuItem.Checked);
                }
                catch (Exception exception)
                {
                    startupMenuItem.Checked = IsStartupEnabled();
                    MessageBox.Show(exception.Message, "Startup setting failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            menu.Items.Add(startupMenuItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem aboutItem = new ToolStripMenuItem("About");
            aboutItem.Click += delegate { ShowAbout(); };
            menu.Items.Add(aboutItem);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate { ExitThread(); };
            menu.Items.Add(exitItem);

            trayAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (trayAppIcon == null)
            {
                trayAppIcon = (Icon)SystemIcons.Application.Clone();
            }

            trayIcon = new NotifyIcon();
            trayIcon.Text = "Auto RAM Optimizer";
            trayIcon.Icon = trayAppIcon;
            trayIcon.ContextMenuStrip = menu;
            trayIcon.Visible = true;
            trayIcon.DoubleClick += delegate { ShowSettings(); };
            darkMode = WindowsTheme.IsDarkMode();
            WindowsTheme.Apply(menu, darkMode);

            timer = new Timer();
            timer.Interval = 15000;
            timer.Tick += OnTimerTick;
            timer.Start();

            UpdateMenuChecks();

            if (showSettings)
            {
                ShowSettings();
            }
        }

        public int IntervalMinutes
        {
            get { return intervalMinutes; }
        }

        public int ThresholdPercent
        {
            get { return thresholdPercent; }
        }

        public bool IsInstalled
        {
            get { return installed; }
        }

        public bool IsStartupEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunSubKey, false))
            {
                return key != null && key.GetValue(StartupValueName) != null;
            }
        }

        public void SetInterval(int minutes)
        {
            if (minutes < MinimumIntervalMinutes || minutes > MaximumIntervalMinutes)
            {
                throw new ArgumentOutOfRangeException("minutes", "Choose an interval from 5 to 1440 minutes.");
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsSubKey))
            {
                key.SetValue("IntervalMinutes", minutes, RegistryValueKind.DWord);
            }

            intervalMinutes = minutes;
            UpdateMenuChecks();
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.SetStatus(string.Format("Interval saved. Automatic cleanup checks every 15 seconds and is limited to once every {0} minutes.", intervalMinutes));
            }
        }

        public void SetThreshold(int percent)
        {
            if (percent < MinimumThresholdPercent || percent > MaximumThresholdPercent)
            {
                throw new ArgumentOutOfRangeException("percent", "Choose a memory threshold from 70% to 95%.");
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsSubKey))
            {
                key.SetValue("ThresholdPercent", percent, RegistryValueKind.DWord);
            }

            thresholdPercent = percent;
            UpdateMenuChecks();
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.SetStatus(string.Format("Automatic cleanup will only run at or above {0}% RAM usage.", thresholdPercent));
            }
        }

        public void SetStartupEnabled(bool enabled)
        {
            if (!installed)
            {
                throw new InvalidOperationException("Install Auto RAM Optimizer before enabling Windows startup.");
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunSubKey))
            {
                if (enabled)
                {
                    string executablePath = InstalledExecutablePath;
                    key.SetValue(
                        StartupValueName,
                        string.Format("\"{0}\" --background", executablePath),
                        RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(StartupValueName, false);
                }
            }

            startupMenuItem.Checked = enabled;
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.SetStartupCheck(enabled);
                settingsForm.SetStatus(enabled
                    ? "The app will start in the notification area when you sign in."
                    : "Automatic startup is disabled.");
            }
        }

        public void Install(bool startWithWindows)
        {
            string destination = InstalledExecutablePath;
            string source = Process.GetCurrentProcess().MainModule.FileName;
            string sourceUninstaller = Path.Combine(Path.GetDirectoryName(source), UninstallerFileName);
            string destinationUninstaller = Path.Combine(Path.GetDirectoryName(destination), UninstallerFileName);
            if (!File.Exists(sourceUninstaller) && !File.Exists(destinationUninstaller))
            {
                throw new FileNotFoundException(
                    "The uninstaller file is missing. Keep Uninstall.ps1 beside AutoRamOptimizer.exe and try again.",
                    sourceUninstaller);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination));

            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(source, destination, true);
            }
            if (File.Exists(sourceUninstaller) &&
                !string.Equals(Path.GetFullPath(sourceUninstaller), Path.GetFullPath(destinationUninstaller), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourceUninstaller, destinationUninstaller, true);
            }

            installed = true;
            if (startWithWindows)
            {
                SetStartupEnabled(true);
            }
            else
            {
                SetStartupEnabled(false);
            }

            CreateStartMenuShortcut(destination);
            CreateUninstallEntry(destination, destinationUninstaller);
            startupMenuItem.Enabled = true;

            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.SetInstalled();
                settingsForm.SetStatus("Installed for this Windows user. Use the tray icon or Start menu to open it.");
            }
        }

        public void CleanNow(bool notify)
        {
            try
            {
                CleanResult result = RamCleaner.Clean();
                nextCleanup = DateTime.Now.AddMinutes(intervalMinutes);
                string message = FormatCleanResult(result);

                if (settingsForm != null && !settingsForm.IsDisposed)
                {
                    settingsForm.SetStatus(message);
                    settingsForm.RefreshMemory();
                }

                if (notify)
                {
                    trayIcon.BalloonTipTitle = "RAM cleanup finished";
                    trayIcon.BalloonTipText = string.Format(
                        "Trimmed {0}; access denied for {1}; other failures {2}.",
                        result.Trimmed,
                        result.AccessDenied,
                        result.Failed);
                    trayIcon.ShowBalloonTip(2500);
                }
            }
            catch (Exception exception)
            {
                if (settingsForm != null && !settingsForm.IsDisposed)
                {
                    settingsForm.SetStatus("Cleanup error: " + exception.Message);
                }
                else if (notify)
                {
                    MessageBox.Show(exception.Message, "Cleanup failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        public void ShowAbout()
        {
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            MessageBox.Show(
                string.Format(
                    "Auto RAM Optimizer\r\nVersion {0}\r\n\r\nMade by Ashish Behera\r\n\r\nThis app periodically trims eligible process working sets. Windows already manages memory automatically, and trimming may temporarily affect app performance.",
                    version),
                "About Auto RAM Optimizer",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        public void RefreshTheme()
        {
            bool useDarkMode = WindowsTheme.IsDarkMode();
            if (darkMode == useDarkMode)
            {
                return;
            }

            darkMode = useDarkMode;
            WindowsTheme.Apply(trayIcon.ContextMenuStrip, darkMode);
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            timer.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayAppIcon.Dispose();
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.AllowClose = true;
                settingsForm.Close();
            }
            base.ExitThreadCore();
        }

        private static string InstalledExecutablePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs",
                    "AutoRamOptimizer",
                    "AutoRamOptimizer.exe");
            }
        }

        private static void CreateUninstallEntry(string executablePath, string uninstallerPath)
        {
            string powershellPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            string uninstallCommand = string.Format(
                "\"{0}\" -NoProfile -WindowStyle Hidden -STA -ExecutionPolicy Bypass -File \"{1}\"",
                powershellPath,
                uninstallerPath);

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallSubKey))
            {
                key.SetValue("DisplayName", "Auto RAM Optimizer", RegistryValueKind.String);
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(), RegistryValueKind.String);
                key.SetValue("Publisher", "Ashish Behera", RegistryValueKind.String);
                key.SetValue("InstallLocation", Path.GetDirectoryName(executablePath), RegistryValueKind.String);
                key.SetValue("DisplayIcon", executablePath, RegistryValueKind.String);
                key.SetValue("UninstallString", uninstallCommand, RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                key.SetValue("EstimatedSize", (int)Math.Ceiling(
                    (new FileInfo(executablePath).Length + new FileInfo(uninstallerPath).Length) / 1024.0),
                    RegistryValueKind.DWord);
            }
        }

        private static bool IsInstalledPath(string path)
        {
            return string.Equals(
                Path.GetFullPath(path),
                Path.GetFullPath(InstalledExecutablePath),
                StringComparison.OrdinalIgnoreCase);
        }

        private static int ReadInterval()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsSubKey, false))
            {
                if (key != null)
                {
                    object value = key.GetValue("IntervalMinutes");
                    if (value != null)
                    {
                        int minutes;
                        if (int.TryParse(value.ToString(), out minutes) &&
                            minutes >= MinimumIntervalMinutes &&
                            minutes <= MaximumIntervalMinutes)
                        {
                            return minutes;
                        }
                    }
                }
            }

            return DefaultIntervalMinutes;
        }

        private static int ReadThreshold()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsSubKey, false))
            {
                if (key != null)
                {
                    object value = key.GetValue("ThresholdPercent");
                    int percent;
                    if (value != null &&
                        int.TryParse(value.ToString(), out percent) &&
                        percent >= MinimumThresholdPercent &&
                        percent <= MaximumThresholdPercent)
                    {
                        return percent;
                    }
                }
            }

            return DefaultThresholdPercent;
        }

        private static string FormatCleanResult(CleanResult result)
        {
            long availableChange = (long)result.AvailableAfter - (long)result.AvailableBefore;
            string changeText = availableChange >= 0
                ? string.Format("+{0:0.0}", availableChange / (1024.0 * 1024.0))
                : string.Format("-{0:0.0}", Math.Abs(availableChange) / (1024.0 * 1024.0));

            return string.Format(
                "Cleanup pass complete. Trimmed: {0}; skipped small processes: {1}; access denied: {2}; exited during scan: {3}; other failures: {4}. Available RAM changed {5} MiB during the pass (not necessarily caused by cleanup).",
                result.Trimmed,
                result.SkippedSmall,
                result.AccessDenied,
                result.Exited,
                result.Failed,
                changeText);
        }

        private void AddIntervalOption(ToolStripMenuItem parent, int minutes)
        {
            ToolStripMenuItem option = new ToolStripMenuItem(
                string.Format("{0} minutes", minutes));
            option.Tag = minutes;
            option.Click += delegate
            {
                try
                {
                    SetInterval(minutes);
                }
                catch (Exception exception)
                {
                    MessageBox.Show(exception.Message, "Could not save interval", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            parent.DropDownItems.Add(option);
        }

        private void AddThresholdOption(ToolStripMenuItem parent, int percent)
        {
            ToolStripMenuItem option = new ToolStripMenuItem(
                string.Format("{0}% RAM usage", percent));
            option.Tag = percent;
            option.Click += delegate
            {
                try
                {
                    SetThreshold(percent);
                }
                catch (Exception exception)
                {
                    MessageBox.Show(exception.Message, "Could not save threshold", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            parent.DropDownItems.Add(option);
        }

        private void UpdateMenuChecks()
        {
            foreach (ToolStripMenuItem option in intervalMenuItem.DropDownItems)
            {
                option.Checked = (int)option.Tag == intervalMinutes;
            }

            foreach (ToolStripMenuItem option in thresholdMenuItem.DropDownItems)
            {
                option.Checked = (int)option.Tag == thresholdPercent;
            }
        }

        private void OnTimerTick(object sender, EventArgs eventArgs)
        {
            try
            {
                RefreshTheme();
                double usage = RamMemory.GetUsagePercent();
                if (settingsForm != null && !settingsForm.IsDisposed && settingsForm.Visible)
                {
                    settingsForm.RefreshMemory(usage);
                }

                if (usage >= thresholdPercent && DateTime.Now >= nextCleanup)
                {
                    if (settingsForm != null && !settingsForm.IsDisposed)
                    {
                        settingsForm.SetStatus(string.Format(
                            "RAM is at {0:0.0}% (threshold {1}%). Starting cleanup pass...",
                            usage,
                            thresholdPercent));
                    }
                    CleanNow(false);
                }
            }
            catch (Exception exception)
            {
                if (settingsForm != null && !settingsForm.IsDisposed && settingsForm.Visible)
                {
                    settingsForm.SetStatus("Could not check memory pressure: " + exception.Message);
                }
            }
        }

        private void ShowSettings()
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this);
            }

            settingsForm.ShowInTaskbar = true;
            settingsForm.Show();
            settingsForm.WindowState = FormWindowState.Normal;
            settingsForm.Activate();
            settingsForm.RefreshMemory();
        }

        private static void CreateStartMenuShortcut(string executablePath)
        {
            string programsPath = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Directory.CreateDirectory(programsPath);
            string shortcutPath = Path.Combine(programsPath, "Auto RAM Optimizer.lnk");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("Windows could not create the Start menu shortcut.");
            }

            object shell = Activator.CreateInstance(shellType);
            object shortcut = null;
            try
            {
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { executablePath });
                shortcutType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--open" });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(executablePath) });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { executablePath + ",0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
                if (Marshal.IsComObject(shell))
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
        }
    }

    internal sealed class SettingsForm : Form
    {
        private readonly OptimizerContext context;
        private readonly Label memoryLabel;
        private readonly Label statusLabel;
        private readonly NumericUpDown intervalInput;
        private readonly NumericUpDown thresholdInput;
        private readonly CheckBox startupCheckbox;
        private readonly Button installButton;

        public bool AllowClose { get; set; }

        public SettingsForm(OptimizerContext applicationContext)
        {
            context = applicationContext;
            Text = "Auto RAM Optimizer";
            ClientSize = new Size(440, 325);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            memoryLabel = new Label();
            memoryLabel.Location = new Point(20, 20);
            memoryLabel.Size = new Size(380, 28);
            memoryLabel.Font = new Font("Segoe UI", 12, FontStyle.Bold);
            Controls.Add(memoryLabel);

            Label intervalLabel = new Label();
            intervalLabel.Location = new Point(20, 65);
            intervalLabel.Size = new Size(150, 25);
            intervalLabel.Text = "Clean interval (minutes):";
            Controls.Add(intervalLabel);

            intervalInput = new NumericUpDown();
            intervalInput.Location = new Point(175, 62);
            intervalInput.Size = new Size(80, 25);
            intervalInput.Minimum = 5;
            intervalInput.Maximum = 1440;
            intervalInput.Value = context.IntervalMinutes;
            Controls.Add(intervalInput);

            Label thresholdLabel = new Label();
            thresholdLabel.Location = new Point(20, 105);
            thresholdLabel.Size = new Size(150, 25);
            thresholdLabel.Text = "Clean at RAM usage:";
            Controls.Add(thresholdLabel);

            thresholdInput = new NumericUpDown();
            thresholdInput.Location = new Point(175, 102);
            thresholdInput.Size = new Size(80, 25);
            thresholdInput.Minimum = 70;
            thresholdInput.Maximum = 95;
            thresholdInput.Increment = 5;
            thresholdInput.Value = context.ThresholdPercent;
            Controls.Add(thresholdInput);

            Label percentLabel = new Label();
            percentLabel.Location = new Point(258, 105);
            percentLabel.Size = new Size(22, 25);
            percentLabel.Text = "%";
            Controls.Add(percentLabel);

            Button saveButton = new Button();
            saveButton.Location = new Point(290, 60);
            saveButton.Size = new Size(125, 29);
            saveButton.Text = "Save settings";
            saveButton.Click += delegate
            {
                try
                {
                    context.SetInterval((int)intervalInput.Value);
                    context.SetThreshold((int)thresholdInput.Value);
                }
                catch (Exception exception)
                {
                    SetStatus("Could not save settings: " + exception.Message);
                }
            };
            Controls.Add(saveButton);

            startupCheckbox = new CheckBox();
            startupCheckbox.Location = new Point(20, 145);
            startupCheckbox.Size = new Size(300, 24);
            startupCheckbox.Text = "Start in background when I sign in";
            startupCheckbox.Checked = context.IsInstalled ? context.IsStartupEnabled() : true;
            startupCheckbox.CheckedChanged += delegate
            {
                if (context.IsInstalled)
                {
                    try
                    {
                        context.SetStartupEnabled(startupCheckbox.Checked);
                    }
                    catch (Exception exception)
                    {
                        SetStatus("Could not update startup setting: " + exception.Message);
                    }
                }
                else
                {
                    SetStatus("Install the app to enable the Windows startup option.");
                }
            };
            Controls.Add(startupCheckbox);

            LinkLabel aboutLink = new LinkLabel();
            aboutLink.Location = new Point(355, 147);
            aboutLink.Size = new Size(55, 22);
            aboutLink.Text = "About";
            aboutLink.Click += delegate { context.ShowAbout(); };
            Controls.Add(aboutLink);

            Button cleanButton = new Button();
            cleanButton.Location = new Point(20, 190);
            cleanButton.Size = new Size(150, 36);
            cleanButton.Text = "Clean RAM now";
            cleanButton.Click += delegate { context.CleanNow(true); };
            Controls.Add(cleanButton);

            installButton = new Button();
            installButton.Location = new Point(185, 190);
            installButton.Size = new Size(230, 36);
            installButton.Text = context.IsInstalled ? "Installed for this user" : "Install to this PC";
            installButton.Enabled = !context.IsInstalled;
            installButton.Click += delegate
            {
                installButton.Enabled = false;
                try
                {
                    context.Install(startupCheckbox.Checked);
                }
                catch (Exception exception)
                {
                    installButton.Enabled = true;
                    SetStatus("Install failed: " + exception.Message);
                    MessageBox.Show(exception.Message, "Installation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            Controls.Add(installButton);

            statusLabel = new Label();
            statusLabel.Location = new Point(20, 245);
            statusLabel.Size = new Size(400, 65);
            statusLabel.Text = "Ready. Close this window to keep the app in the notification area.";
            Controls.Add(statusLabel);

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            ApplyTheme();
        }

        public void SetStatus(string message)
        {
            statusLabel.Text = message;
        }

        public void SetStartupCheck(bool enabled)
        {
            startupCheckbox.Checked = enabled;
        }

        public void SetInstalled()
        {
            installButton.Text = "Installed for this user";
            installButton.Enabled = false;
        }

        public void RefreshMemory()
        {
            try
            {
                RefreshMemory(RamMemory.GetUsagePercent());
            }
            catch (Exception exception)
            {
                memoryLabel.Text = "RAM usage unavailable";
                SetStatus("Could not read memory status: " + exception.Message);
            }
        }

        public void RefreshMemory(double usage)
        {
            memoryLabel.Text = string.Format(
                "Physical RAM in use: {0:0.0}% (cleanup threshold: {1}%)",
                usage,
                context.ThresholdPercent);
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs eventArgs)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                context.RefreshTheme();
                BeginInvoke((MethodInvoker)ApplyTheme);
            }
            catch (InvalidOperationException)
            {
                // The window can close between the handle check and dispatch.
            }
        }

        private void ApplyTheme()
        {
            bool darkMode = WindowsTheme.IsDarkMode();
            BackColor = darkMode ? Color.FromArgb(32, 32, 32) : SystemColors.Control;
            ForeColor = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.ControlText;
            ApplyThemeToControls(Controls, darkMode);
        }

        private static void ApplyThemeToControls(Control.ControlCollection controls, bool darkMode)
        {
            Color background = darkMode ? Color.FromArgb(32, 32, 32) : SystemColors.Control;
            Color foreground = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.ControlText;
            Color inputBackground = darkMode ? Color.FromArgb(45, 45, 48) : SystemColors.Window;

            foreach (Control control in controls)
            {
                control.ForeColor = foreground;
                control.BackColor = control is NumericUpDown ? inputBackground : background;

                Button button = control as Button;
                if (button != null)
                {
                    button.UseVisualStyleBackColor = false;
                    button.BackColor = darkMode ? Color.FromArgb(55, 55, 58) : SystemColors.Control;
                }

                LinkLabel link = control as LinkLabel;
                if (link != null)
                {
                    link.LinkColor = darkMode ? Color.FromArgb(110, 180, 255) : SystemColors.HotTrack;
                    link.ActiveLinkColor = darkMode ? Color.FromArgb(160, 205, 255) : SystemColors.HotTrack;
                    link.VisitedLinkColor = darkMode ? Color.FromArgb(180, 150, 220) : Color.Purple;
                }

                if (control.HasChildren)
                {
                    ApplyThemeToControls(control.Controls, darkMode);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            }

            base.Dispose(disposing);
        }

        protected override void OnFormClosing(FormClosingEventArgs eventArgs)
        {
            if (!AllowClose)
            {
                eventArgs.Cancel = true;
                Hide();
                ShowInTaskbar = false;
                return;
            }

            base.OnFormClosing(eventArgs);
        }
    }

    internal static class WindowsTheme
    {
        private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static bool IsDarkMode()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey, false))
            {
                object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                if (value == null && key != null)
                {
                    value = key.GetValue("SystemUsesLightTheme");
                }
                return value != null && Convert.ToInt32(value) == 0;
            }
        }

        public static void Apply(ContextMenuStrip menu, bool darkMode)
        {
            Apply((ToolStrip)menu, darkMode);
        }

        private static void Apply(ToolStrip strip, bool darkMode)
        {
            strip.Renderer = darkMode
                ? new ToolStripProfessionalRenderer(new OptimizerColorTable())
                : new ToolStripProfessionalRenderer();
            strip.ForeColor = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.MenuText;

            foreach (ToolStripItem item in strip.Items)
            {
                item.ForeColor = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.MenuText;
                ToolStripMenuItem menuItem = item as ToolStripMenuItem;
                if (menuItem != null)
                {
                    Apply(menuItem.DropDown, darkMode);
                }
            }
        }
    }

    internal sealed class OptimizerColorTable : ProfessionalColorTable
    {
        private static readonly Color MenuBackground = Color.FromArgb(37, 37, 38);
        private static readonly Color MenuBorderColor = Color.FromArgb(70, 70, 70);
        private static readonly Color SelectedColor = Color.FromArgb(62, 62, 64);

        public override Color ToolStripDropDownBackground { get { return MenuBackground; } }
        public override Color MenuBorder { get { return MenuBorderColor; } }
        public override Color MenuItemSelected { get { return SelectedColor; } }
        public override Color MenuItemBorder { get { return SelectedColor; } }
        public override Color MenuItemPressedGradientBegin { get { return SelectedColor; } }
        public override Color MenuItemPressedGradientMiddle { get { return SelectedColor; } }
        public override Color MenuItemPressedGradientEnd { get { return SelectedColor; } }
        public override Color MenuStripGradientBegin { get { return MenuBackground; } }
        public override Color MenuStripGradientEnd { get { return MenuBackground; } }
        public override Color ImageMarginGradientBegin { get { return MenuBackground; } }
        public override Color ImageMarginGradientMiddle { get { return MenuBackground; } }
        public override Color ImageMarginGradientEnd { get { return MenuBackground; } }
        public override Color SeparatorDark { get { return MenuBorderColor; } }
        public override Color SeparatorLight { get { return MenuBackground; } }
    }

    internal static class RamMemory
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

        public static double GetUsagePercent()
        {
            MemoryStatus status = ReadStatus();
            if (status.TotalPhysical == 0)
            {
                throw new InvalidOperationException("Windows reported no physical memory.");
            }

            return (double)(status.TotalPhysical - status.AvailablePhysical) / status.TotalPhysical * 100.0;
        }

        public static ulong GetAvailablePhysical()
        {
            return ReadStatus().AvailablePhysical;
        }

        private static MemoryStatus ReadStatus()
        {
            MemoryStatus status = new MemoryStatus();
            status.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            if (!GlobalMemoryStatusEx(ref status))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            return status;
        }
    }
}
