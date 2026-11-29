using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AdbRemote
{
    public class AdbResult
    {
        public int ExitCode;
        public byte[] Raw = new byte[0];
        public string Output = "";
    }

    public static class Adb
    {
        public static string Path;

        public static string Find()
        {
            List<string> dirs = new List<string>();
            dirs.Add(AppDomain.CurrentDomain.BaseDirectory);
            dirs.Add(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "platform-tools"));
            foreach (string v in new string[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            {
                string root = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(root)) dirs.Add(root + "\\platform-tools");
            }
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Android\\Sdk\\platform-tools");
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (string d in dirs)
            {
                try
                {
                    if (d.Trim().Length == 0) continue;
                    string p = System.IO.Path.Combine(d.Trim().Trim('"'), "adb.exe");
                    if (File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            return Unpack();
        }

        // Writes the compressed copy of adb packed inside this .exe to the user's AppData folder.
        // Used only when the PC has no adb of its own. Returns null if none was packed.
        public static string Unpack()
        {
            Assembly app = Assembly.GetExecutingAssembly();
            if (app.GetManifestResourceInfo("adb.exe.gz") == null) return null;
            string folder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ADB Remote\\adb");
            Directory.CreateDirectory(folder);
            foreach (string name in app.GetManifestResourceNames())
            {
                if (!name.EndsWith(".gz")) continue;
                MemoryStream unpacked = new MemoryStream();
                using (Stream s = app.GetManifestResourceStream(name))
                using (GZipStream gz = new GZipStream(s, CompressionMode.Decompress))
                    gz.CopyTo(unpacked);
                byte[] data = unpacked.ToArray();
                string file = System.IO.Path.Combine(folder, name.Substring(0, name.Length - 3));
                // Rewrite anything missing or different, so an old or altered copy is never run.
                if (File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(data)) continue;
                File.WriteAllBytes(file, data);
            }
            return System.IO.Path.Combine(folder, "adb.exe");
        }

        // Quoting rules of the Windows C runtime, so each value reaches adb as one argument.
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new char[] { ' ', '\t', '\n', '"' }) < 0) return a;
            StringBuilder b = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') b.Append('\\', slashes * 2 + 1);
                else b.Append('\\', slashes);
                slashes = 0;
                b.Append(c);
            }
            b.Append('\\', slashes * 2);
            b.Append('"');
            return b.ToString();
        }

        // "adb shell" hands the text to the phone's shell, so it needs a second layer of quoting.
        public static string ShellQuote(string s)
        {
            return "'" + s.Replace("'", "'\\''") + "'";
        }

        static ProcessStartInfo Info(string[] args)
        {
            string[] quoted = new string[args.Length];
            for (int i = 0; i < args.Length; i++) quoted[i] = Quote(args[i]);
            ProcessStartInfo psi = new ProcessStartInfo(Path, string.Join(" ", quoted));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            return psi;
        }

        // Started without redirected pipes: the background server would otherwise keep them open.
        public static void StartServer()
        {
            using (Process p = Process.Start(Info(new string[] { "start-server" })))
                p.WaitForExit(20000);
        }

        public static AdbResult Run(int timeoutMs, params string[] args)
        {
            ProcessStartInfo psi = Info(args);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            AdbResult r = new AdbResult();
            using (Process p = Process.Start(psi))
            {
                p.StandardInput.Close();
                MemoryStream stdout = new MemoryStream();
                Task copy = p.StandardOutput.BaseStream.CopyToAsync(stdout);
                Task<string> err = p.StandardError.ReadToEndAsync();
                bool exited = p.WaitForExit(timeoutMs);
                if (!exited)
                {
                    try { p.Kill(); } catch (InvalidOperationException) { } catch (Win32Exception) { }
                }
                bool drained = Task.WaitAll(new Task[] { copy, err }, 3000);
                r.ExitCode = exited ? p.ExitCode : -1;
                if (drained) r.Raw = stdout.ToArray();
                string text = Encoding.UTF8.GetString(r.Raw);
                if (drained && err.Result.Length > 0) text += "\n" + err.Result;
                if (!exited) text += "\nTimed out. Check that the phone is awake and on the same network.";
                r.Output = text.Replace("\r", "").Trim();
            }
            return r;
        }
    }

    public class Device
    {
        public string Name = "";
        public string Serial = "";      // set when adb already knows the device
        public string Address = "";     // ip:port for connecting
        public string PairAddress = ""; // ip:port, only while the pairing dialog is open
        public string State = "";

        public bool Ready { get { return State == "device"; } }

        public static string Host(string address)
        {
            int i = address.LastIndexOf(':');
            return i < 0 ? address : address.Substring(0, i);
        }

        // Merges "adb devices -l" with "adb mdns services" into one row per phone.
        public static List<Device> Parse(string devices, string services)
        {
            List<Device> list = new List<Device>();
            foreach (string line in devices.Split('\n'))
            {
                Match m = Regex.Match(line.Trim(), @"^(.+?)\s+(device|offline|unauthorized|authorizing|connecting|recovery|sideload)\b(.*)$");
                if (!m.Success) continue;
                Device d = new Device();
                d.Serial = m.Groups[1].Value;
                d.State = m.Groups[2].Value;
                Match model = Regex.Match(m.Groups[3].Value, @"model:(\S+)");
                d.Name = model.Success ? model.Groups[1].Value.Replace('_', ' ') : d.Serial;
                if (Regex.IsMatch(d.Serial, @":\d+$")) d.Address = d.Serial;
                list.Add(d);
            }

            List<string[]> found = new List<string[]>();
            foreach (string line in services.Split('\n'))
            {
                Match m = Regex.Match(line.Trim(), @"^(.+?)\s+(_adb[\w-]*)\._tcp\.?\s+(\S+:\d+)$");
                if (m.Success) found.Add(new string[] { m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value });
            }

            foreach (string[] s in found)
            {
                if (s[1] == "_adb-tls-pairing") continue;
                Device match = list.Find(delegate(Device d)
                {
                    return d.Address == s[2] || d.Serial.StartsWith(s[0] + ".");
                });
                if (match == null)
                {
                    match = new Device();
                    match.Name = s[0];
                    match.State = "found";
                    list.Add(match);
                }
                match.Address = s[2];
            }

            foreach (string[] s in found)
            {
                if (s[1] != "_adb-tls-pairing") continue;
                Device match = list.Find(delegate(Device d) { return d.Address.Length > 0 && Host(d.Address) == Host(s[2]); });
                if (match == null)
                {
                    match = new Device();
                    match.Name = s[0];
                    match.State = "pairing";
                    list.Add(match);
                }
                match.PairAddress = s[2];
            }
            return list;
        }

        public string StatusText()
        {
            if (Ready) return "Connected";
            if (PairAddress.Length > 0) return "Ready to pair";
            if (State == "found") return "Not connected";
            if (State == "unauthorized") return "Allow on phone";
            return State;
        }
    }

    public class MainForm : Form
    {
        // Sizes are in 96-DPI units and scaled by S(). The window cannot be resized.
        const int PageWidth = 400, PageHeight = 514, LogHeight = 90;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

        static readonly Color Accent = Color.FromArgb(0, 90, 180);
        static readonly Color Line = Color.FromArgb(196, 200, 206);
        static readonly Color Muted = Color.FromArgb(85, 90, 98);
        static readonly Color Quiet = Color.FromArgb(243, 244, 246);

        float scale = 1f;
        readonly bool highContrast = SystemInformation.HighContrast;
        Panel connectPage, pairPage, controlPage;
        ListView deviceList = new ListView();
        Label emptyList, scanStatus, devLabel;
        Button connectButton, pairButton, devButton;
        TextBox pairAddress, pairCode, connectAddress, textInput;
        TextBox log = new TextBox();
        ComboBox target = new ComboBox();
        ContextMenuStrip more = new ContextMenuStrip();
        Timer timer = new Timer();
        List<Device> devices = new List<Device>();
        string devValue;        // development_settings_enabled on the selected phone, null if unknown
        string devSerial;
        bool devBusy;
        bool scanning;
        bool serverReady;

        int S(int v) { return (int)Math.Round(v * scale); }

        public MainForm()
        {
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            Text = "ADB Remote";
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                if (s != null) Icon = new Icon(s);
            Font = new Font("Segoe UI", 9.75f);
            if (!highContrast) BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(S(PageWidth), S(PageHeight + LogHeight));
            StartPosition = FormStartPosition.CenterScreen;

            connectPage = BuildConnectPage();
            pairPage = BuildPairPage();
            controlPage = BuildControlPage();

            Panel logArea = new Panel();
            logArea.SetBounds(0, S(PageHeight), S(PageWidth), S(LogHeight));
            logArea.Padding = new Padding(S(20), S(8), S(8), S(8));
            if (!highContrast) logArea.BackColor = Quiet;
            log.Multiline = true;
            log.ReadOnly = true;
            log.BorderStyle = BorderStyle.None;
            log.Dock = DockStyle.Fill;
            log.AccessibleName = "Messages";
            if (!highContrast) { log.BackColor = Quiet; log.ForeColor = Muted; }
            logArea.Controls.Add(log);
            Controls.Add(logArea);

            Show(connectPage);
            timer.Interval = 3000;
            timer.Tick += async delegate { await Scan(); };
            Shown += async delegate { await Start(); };
        }

        // ---------- layout helpers ----------

        Panel Page()
        {
            Panel p = new Panel();
            p.SetBounds(0, 0, S(PageWidth), S(PageHeight));
            p.Visible = false;
            Controls.Add(p);
            return p;
        }

        void Show(Panel page)
        {
            foreach (Panel p in new Panel[] { connectPage, pairPage, controlPage })
                p.Visible = p == page;
        }

        void Place(Panel page, Control c, int x, int y, int w, int h)
        {
            c.SetBounds(S(x), S(y), S(w), S(h));
            page.Controls.Add(c);
        }

        Button Add(Panel page, string text, int x, int y, int w, int h, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.UseVisualStyleBackColor = true;
            if (!highContrast)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Color.White;
                b.FlatAppearance.BorderColor = Line;
                b.FlatAppearance.MouseOverBackColor = Quiet;
                b.FlatAppearance.MouseDownBackColor = Line;
                // A thick accent border shows where the keyboard focus is.
                b.GotFocus += delegate { b.FlatAppearance.BorderColor = Accent; b.FlatAppearance.BorderSize = 2; };
                b.LostFocus += delegate { b.FlatAppearance.BorderColor = Line; b.FlatAppearance.BorderSize = 1; };
            }
            b.Click += click;
            Place(page, b, x, y, w, h);
            return b;
        }

        // The one main action of a page.
        Button Primary(Button b)
        {
            if (highContrast) return b;
            b.BackColor = Accent;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(0, 72, 148);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(0, 56, 116);
            b.GotFocus += delegate { b.FlatAppearance.BorderColor = Color.Black; };
            b.LostFocus += delegate { b.FlatAppearance.BorderColor = Accent; };
            b.EnabledChanged += delegate { b.BackColor = b.Enabled ? Accent : Quiet; };
            return b;
        }

        Label Say(Panel page, string text, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            if (!highContrast) l.ForeColor = Muted;
            Place(page, l, x, y, w, h);
            return l;
        }

        void Title(Panel page, string text)
        {
            Label l = Say(page, text, 18, 14, 364, 30);
            l.Font = new Font("Segoe UI Semibold", 14f);
            l.ForeColor = SystemColors.ControlText;
        }

        TextBox Field(Panel page, string name, string placeholder, int x, int y, int w)
        {
            TextBox t = new TextBox();
            t.AccessibleName = name;
            t.BorderStyle = BorderStyle.FixedSingle;
            // EM_SETCUEBANNER: grey placeholder text inside an empty box.
            t.HandleCreated += delegate { SendMessage(t.Handle, 0x1501, (IntPtr)1, placeholder); };
            Place(page, t, x, y + 4, w, 26);
            return t;
        }

        void OnEnter(TextBox box, Button button)
        {
            box.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                button.PerformClick();
            };
        }

        // ---------- pages ----------

        Panel BuildConnectPage()
        {
            Panel p = Page();
            Title(p, "Connect a phone");
            scanStatus = Say(p, "Starting adb...", 20, 48, 360, 22);

            emptyList = Say(p, "On the phone, turn on Developer options > Wireless debugging.\r\n\r\n" +
                "Use the same Wi-Fi as this PC.", 36, 104, 328, 120);
            emptyList.TextAlign = ContentAlignment.MiddleCenter;

            deviceList.View = View.Details;
            deviceList.HeaderStyle = ColumnHeaderStyle.None;
            deviceList.FullRowSelect = true;
            deviceList.HideSelection = false;
            deviceList.MultiSelect = false;
            deviceList.ShowItemToolTips = true;
            deviceList.BorderStyle = BorderStyle.FixedSingle;
            deviceList.AccessibleName = "Phones found";
            deviceList.Columns.Add("Phone", S(225));
            deviceList.Columns.Add("Status", S(132));
            deviceList.SelectedIndexChanged += delegate { FillFromSelection(); };
            deviceList.ItemActivate += async delegate { await ConnectSelected(); };
            Place(p, deviceList, 20, 76, 360, 180);
            deviceList.Visible = false;

            connectButton = Primary(Add(p, "Connect", 20, 268, 360, 40, async delegate { await ConnectSelected(); }));
            connectButton.Enabled = false;
            Add(p, "Pair a new phone", 20, 316, 360, 36, delegate { Show(pairPage); pairCode.Focus(); });

            Say(p, "Phone not listed? Enter its IP:port.", 20, 390, 360, 22);
            connectAddress = Field(p, "Phone IP and port", "e.g. 192.168.1.20:41234", 20, 416, 238);
            Button byAddress = Add(p, "Connect", 270, 416, 110, 34,
                async delegate { await Connect(connectAddress.Text); });
            OnEnter(connectAddress, byAddress);
            return p;
        }

        Panel BuildPairPage()
        {
            Panel p = Page();
            Title(p, "Pair a new phone");
            Say(p, "On the phone:\r\n" +
                "1.  Developer options > Wireless debugging\r\n" +
                "2.  Pair device with pairing code\r\n" +
                "3.  Keep that screen open and enter its code here\r\n\r\n" +
                "No Developer options? In About phone, tap Build number 7 times.", 20, 54, 360, 132);
            Say(p, "Pairing IP:port (fills in when found)", 20, 198, 360, 22);
            pairAddress = Field(p, "Pairing IP and port", "e.g. 192.168.1.20:37123", 20, 220, 360);
            Say(p, "6-digit pairing code", 20, 264, 360, 22);
            pairCode = Field(p, "Pairing code", "From the phone screen", 20, 286, 360);
            pairCode.MaxLength = 6;
            pairButton = Primary(Add(p, "Pair", 20, 340, 360, 40, async delegate { await Pair(); }));
            OnEnter(pairCode, pairButton);
            Add(p, "Back", 20, 388, 360, 36, delegate { Show(connectPage); });
            return p;
        }

        Panel BuildControlPage()
        {
            Panel p = Page();

            target.DropDownStyle = ComboBoxStyle.DropDownList;
            target.AccessibleName = "Phone to control";
            target.SelectedIndexChanged += async delegate { await ReadDevMode(); };
            Place(p, target, 20, 18, 248, 30);
            Add(p, "Disconnect", 280, 16, 100, 32, async delegate { await Disconnect(); });

            devLabel = Say(p, "Developer mode: checking...", 20, 66, 248, 22);
            devLabel.ForeColor = SystemColors.ControlText;
            devButton = Add(p, "...", 280, 60, 100, 32, async delegate { await ToggleDevMode(); });
            devButton.Enabled = false;

            Label rule = new Label();
            if (!highContrast) rule.BackColor = Line;
            Place(p, rule, 20, 104, 360, 1);

            Key(p, "Back", 4, 20, 118, 112, 40);
            Key(p, "Home", 3, 144, 118, 112, 40);
            Key(p, "Recents", 187, 268, 118, 112, 40);

            Key(p, "Volume -", 25, 20, 166, 112, 36);
            Key(p, "Mute", 164, 144, 166, 112, 36);
            Key(p, "Volume +", 24, 268, 166, 112, 36);

            Key(p, "Previous", 88, 20, 210, 112, 36);
            Key(p, "Play / Pause", 85, 144, 210, 112, 36);
            Key(p, "Next", 87, 268, 210, 112, 36);

            // Laid out as a cross, so the direction is read from the position.
            Swipe(p, "Swipe up", 0, 1, 144, 258);
            Swipe(p, "Swipe left", 1, 0, 20, 296);
            Swipe(p, "Swipe right", -1, 0, 268, 296);
            Swipe(p, "Swipe down", 0, -1, 144, 334);

            textInput = Field(p, "Text to send", "Type text for the phone", 20, 386, 236);
            Button send = Primary(Add(p, "Send", 268, 386, 112, 34, async delegate { await SendText(); }));
            OnEnter(textInput, send);
            Key(p, "Delete", 67, 20, 428, 174, 32);
            Key(p, "Enter", 66, 206, 428, 174, 32);

            Key(p, "Power", 26, 20, 468, 112, 32);
            Add(p, "Screenshot", 144, 468, 112, 32, async delegate { await Screenshot(); });
            Button moreButton = null;
            moreButton = Add(p, "More...", 268, 468, 112, 32,
                delegate { more.Show(moreButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight); });

            Item("Open typed text as a web link", async delegate { await OpenLink(); });
            Item("Install APK...", async delegate { await InstallApk(); });
            more.Items.Add(new ToolStripSeparator());
            Shell("Show notifications", "cmd statusbar expand-notifications");
            Shell("Close notifications", "cmd statusbar collapse");
            Shell("Wake screen", "input keyevent 224");
            Shell("Sleep screen", "input keyevent 223");
            Shell("Open phone Settings", "am start -a android.settings.SETTINGS");
            Shell("Battery info", "dumpsys battery");
            Shell("Android version", "getprop ro.build.version.release");
            more.Items.Add(new ToolStripSeparator());
            Item("Pair or connect another phone", delegate { Show(connectPage); });
            Item("Reboot phone...", async delegate { await Reboot(); });
            return p;
        }

        void Item(string text, EventHandler click)
        {
            more.Items.Add(text, null, click);
        }

        void Shell(string text, string command)
        {
            Item(text, async delegate { await Send(text, 20000, "shell", command); });
        }

        void Key(Panel p, string text, int code, int x, int y, int w, int h)
        {
            Add(p, text, x, y, w, h, async delegate { await Send(text, 15000, "shell", "input keyevent " + code); });
        }

        void Swipe(Panel p, string text, int dx, int dy, int x, int y)
        {
            Add(p, text, x, y, 112, 34, async delegate { await DoSwipe(text, dx, dy); });
        }

        // ---------- behaviour ----------

        void Log(string message)
        {
            if (log.TextLength > 20000) log.Clear();
            if (log.TextLength > 0) log.AppendText("\r\n");
            log.AppendText(message.Replace("\n", "\r\n"));
            // The scroll bar appears only once the messages no longer fit.
            if (log.ScrollBars == ScrollBars.None && log.GetLineFromCharIndex(log.TextLength) >= 3)
            {
                log.ScrollBars = ScrollBars.Vertical;
                log.SelectionStart = log.TextLength;
                log.ScrollToCaret();
            }
        }

        async Task<AdbResult> Exec(int timeout, params string[] args)
        {
            try { return await Task.Run(() => Adb.Run(timeout, args)); }
            catch (Exception ex)
            {
                AdbResult r = new AdbResult();
                r.ExitCode = -1;
                r.Output = "Could not run adb: " + ex.Message;
                return r;
            }
        }

        async Task Start()
        {
            try { Adb.Path = await Task.Run(() => Adb.Find()); }
            catch (Exception ex) { Log("Could not unpack adb: " + ex.Message); }
            if (Adb.Path == null)
            {
                MessageBox.Show(this,
                    "adb.exe was not found.\n\nSelect it in the next window. It is part of Google's Android SDK Platform-Tools.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Filter = "adb.exe|adb.exe";
                    if (d.ShowDialog(this) == DialogResult.OK) Adb.Path = d.FileName;
                }
            }
            if (Adb.Path == null)
            {
                scanStatus.Text = "adb.exe not found.";
                Log("Put this app next to adb.exe and open it again.");
                return;
            }
            try { await Task.Run(() => Adb.StartServer()); }
            catch (Exception ex)
            {
                scanStatus.Text = "adb could not start.";
                Log(ex.Message);
                return;
            }
            serverReady = true;
            scanStatus.Text = "Looking for phones...";
            await Scan();
            timer.Start();
        }

        async Task Scan()
        {
            if (!serverReady || scanning) return;
            scanning = true;
            try
            {
                AdbResult a = await Exec(10000, "devices", "-l");
                AdbResult b = await Exec(10000, "mdns", "services");
                if (IsDisposed) return;
                if (a.ExitCode != 0) { scanStatus.Text = "Scan failed."; Log(a.Output); return; }
                devices = Device.Parse(a.Output, b.Output);
                ShowDevices();
                // The setting can also be changed on the phone itself.
                if (controlPage.Visible) await ReadDevMode();
            }
            finally { scanning = false; }
        }

        void ShowDevices()
        {
            string selected = deviceList.SelectedItems.Count > 0 ? deviceList.SelectedItems[0].Name : null;
            StringBuilder signature = new StringBuilder();
            foreach (Device d in devices)
                signature.Append(d.Name + "|" + d.Serial + "|" + d.Address + "|" + d.PairAddress + "|" + d.State + ";");

            scanStatus.Text = devices.Count == 0 ? "Looking for phones..." : "Select your phone.";

            // Rebuild only on change, so the list does not flicker or overwrite what is being typed.
            if (signature.ToString() == (string)deviceList.Tag) return;
            deviceList.Tag = signature.ToString();

            deviceList.BeginUpdate();
            deviceList.Items.Clear();
            foreach (Device d in devices)
            {
                ListViewItem item = new ListViewItem(new string[] { d.Name, d.StatusText() });
                item.Name = d.Serial.Length > 0 ? d.Serial : d.Name;
                item.ToolTipText = d.Address.Length > 0 ? d.Address : d.PairAddress;
                item.Tag = d;
                deviceList.Items.Add(item);
                if (item.Name == selected) item.Selected = true;
            }
            deviceList.EndUpdate();
            deviceList.Visible = devices.Count > 0;
            emptyList.Visible = devices.Count == 0;
            if (deviceList.SelectedItems.Count == 0 && deviceList.Items.Count > 0) deviceList.Items[0].Selected = true;
            connectButton.Enabled = devices.Count > 0;

            // A pairing screen just appeared on a phone: fill its address in.
            Device waiting = devices.Find(delegate(Device d) { return d.PairAddress.Length > 0; });
            if (waiting != null) pairAddress.Text = waiting.PairAddress;

            bool hadPhone = target.Items.Count > 0;
            Device current = target.SelectedItem == null ? null : ((Choice)target.SelectedItem).Device;
            target.Items.Clear();
            foreach (Device d in devices)
            {
                if (!d.Ready) continue;
                int i = target.Items.Add(new Choice(d));
                if (current != null && current.Serial == d.Serial) target.SelectedIndex = i;
            }
            if (target.SelectedIndex < 0 && target.Items.Count > 0) target.SelectedIndex = 0;

            // Move between pages only when a phone appears or the last one goes away.
            if (!hadPhone && target.Items.Count > 0) Show(controlPage);
            else if (target.Items.Count == 0 && controlPage.Visible)
            {
                Show(connectPage);
                Log("The phone disconnected.");
            }
        }

        class Choice
        {
            public Device Device;
            public Choice(Device d) { Device = d; }
            public override string ToString() { return Device.Name; }
        }

        Device Selected()
        {
            return deviceList.SelectedItems.Count == 0 ? null : (Device)deviceList.SelectedItems[0].Tag;
        }

        void FillFromSelection()
        {
            Device d = Selected();
            if (d != null && d.PairAddress.Length > 0) pairAddress.Text = d.PairAddress;
        }

        static bool ValidAddress(string a)
        {
            return Regex.IsMatch(a, @"^[A-Za-z0-9.\-\[\]:%]+:\d{1,5}$") && !a.StartsWith("-");
        }

        async Task ConnectSelected()
        {
            Device d = Selected();
            if (d == null) return;
            if (d.Ready)
            {
                foreach (Choice c in target.Items)
                    if (c.Device.Serial == d.Serial) { target.SelectedItem = c; break; }
                Show(controlPage);
                await ReadDevMode();
            }
            else if (d.Address.Length > 0) await Connect(d.Address);
            else if (d.PairAddress.Length > 0) { Show(pairPage); pairCode.Focus(); }
            else Log("Allow debugging on the phone, or turn Wireless debugging off and on.");
        }

        async Task Pair()
        {
            if (!serverReady) return;
            string address = pairAddress.Text.Trim();
            string code = pairCode.Text.Trim();
            if (!ValidAddress(address)) { Log("Enter the pairing IP:port shown on the phone, for example 192.168.1.20:37123."); return; }
            if (!Regex.IsMatch(code, @"^\d{6}$")) { Log("Enter the 6-digit pairing code shown on the phone."); return; }
            pairButton.Enabled = false;
            try
            {
                Log("Pairing with " + address + "...");
                AdbResult r = await Exec(30000, "pair", address, code);
                Log(r.Output);
                if (!r.Output.Contains("Successfully paired"))
                {
                    Log("Pairing failed. Reopen the pairing screen on the phone to get a new code and port.");
                    return;
                }
                pairCode.Clear();
                Show(connectPage);
                Log("Paired. Connecting...");
                for (int i = 0; i < 5; i++)
                {
                    await Task.Delay(1500);
                    await Scan();
                    Device d = devices.Find(delegate(Device x)
                    {
                        return x.Address.Length > 0 && Device.Host(x.Address) == Device.Host(address);
                    });
                    if (d == null) continue;
                    if (d.Ready) { Log("Connected."); Show(controlPage); }
                    else await Connect(d.Address);
                    return;
                }
                Log("Now enter the IP:port from the main Wireless debugging screen and click Connect.");
            }
            finally { pairButton.Enabled = true; }
        }

        async Task Connect(string address)
        {
            if (!serverReady) return;
            address = address.Trim();
            if (!ValidAddress(address)) { Log("Enter an address as IP:port, for example 192.168.1.20:41234."); return; }
            Log("Connecting to " + address + "...");
            AdbResult r = await Exec(20000, "connect", address);
            Log(r.Output);
            await Scan();
            if (r.Output.StartsWith("connected to") || r.Output.StartsWith("already connected to"))
            {
                if (target.Items.Count > 0) Show(controlPage);
            }
            else Log("Could not connect. If this phone was never paired with this PC, pair it first.");
        }

        async Task Disconnect()
        {
            string serial = Serial();
            if (serial == null) return;
            Log((await Exec(10000, "disconnect", serial)).Output);
            await Scan();
        }

        // ---------- developer mode ----------

        void ShowDevMode()
        {
            bool known = devValue == "1" || devValue == "0";
            bool on = devValue == "1";
            devLabel.Text = "Developer mode: " + (!known ? "unknown" : on ? "On" : "Off");
            devButton.Text = !known ? "..." : on ? "Turn off" : "Turn on";
            devButton.AccessibleName = !known ? "Developer mode" : devButton.Text + " developer mode";
            devButton.Enabled = known && !devBusy;
        }

        async Task<string> GetDevMode(string serial)
        {
            AdbResult r = await Exec(10000, "-s", serial, "shell", "settings get global development_settings_enabled");
            if (r.ExitCode != 0) return null;
            return r.Output == "null" ? "0" : r.Output;
        }

        async Task ReadDevMode()
        {
            Choice c = target.SelectedItem as Choice;
            if (c == null || devBusy) return;
            string serial = c.Device.Serial;
            if (serial != devSerial) { devSerial = serial; devValue = null; ShowDevMode(); }
            string value = await GetDevMode(serial);
            if (devBusy || devSerial != serial) return;
            devValue = value;
            ShowDevMode();
        }

        // Changes only the phone's developer options switch. No restart, and the connection settings stay as they are.
        async Task ToggleDevMode()
        {
            string serial = Serial();
            if (serial == null || serial != devSerial || devBusy) return;
            string wanted = devValue == "1" ? "0" : "1";
            devBusy = true;
            ShowDevMode();
            try
            {
                AdbResult r = await Exec(15000, "-s", serial, "shell",
                    "settings put global development_settings_enabled " + wanted);
                string now = await GetDevMode(serial);
                if (devSerial == serial) devValue = now;
                if (now == wanted) Log("Developer mode turned " + (wanted == "1" ? "on." : "off."));
                else Log("The phone did not change developer mode. Some phones need USB debugging " +
                    "(Security settings) turned on first.\n" + r.Output);
            }
            finally
            {
                devBusy = false;
                ShowDevMode();
            }
        }

        // ---------- commands ----------

        string Serial()
        {
            Choice c = target.SelectedItem as Choice;
            if (c == null) Log("No connected phone.");
            return c == null ? null : c.Device.Serial;
        }

        async Task<AdbResult> Send(string label, int timeout, params string[] args)
        {
            string serial = Serial();
            if (serial == null) return null;
            List<string> all = new List<string>();
            all.Add("-s");
            all.Add(serial);
            all.AddRange(args);
            AdbResult r = await Exec(timeout, all.ToArray());
            string status = r.ExitCode == 0 ? "done" : "failed";
            Log(label + ": " + (r.Output.Length > 0 ? "\n" + r.Output : status));
            return r;
        }

        async Task DoSwipe(string label, int dx, int dy)
        {
            string serial = Serial();
            if (serial == null) return;
            AdbResult size = await Exec(10000, "-s", serial, "shell", "wm size; dumpsys input | grep -m1 SurfaceOrientation");
            MatchCollection m = Regex.Matches(size.Output, @"(\d+)x(\d+)");
            if (m.Count == 0) { Log("Could not read the screen size.\n" + size.Output); return; }
            // The last match is the override size when one is set.
            int w = int.Parse(m[m.Count - 1].Groups[1].Value);
            int h = int.Parse(m[m.Count - 1].Groups[2].Value);
            if (Regex.IsMatch(size.Output, @"SurfaceOrientation:\s*[13]")) { int swap = w; w = h; h = swap; }
            int cx = w / 2, cy = h / 2, ox = dx * w * 3 / 10, oy = dy * h / 4;
            await Send(label, 15000, "shell",
                "input swipe " + (cx + ox) + " " + (cy + oy) + " " + (cx - ox) + " " + (cy - oy) + " 200");
        }

        async Task SendText()
        {
            string text = textInput.Text;
            if (text.Length == 0) return;
            if (Regex.IsMatch(text, @"[^\x20-\x7E]"))
            {
                Log("adb can only type plain English letters, numbers and symbols (no emoji or accents).");
                return;
            }
            AdbResult r = await Send("Send text", 20000, "shell", "input text " + Adb.ShellQuote(text.Replace(" ", "%s")));
            if (r != null && r.ExitCode == 0) textInput.Clear();
        }

        async Task OpenLink()
        {
            string url = textInput.Text.Trim();
            if (url.Length == 0) { Log("Type a web address in the text box first."); return; }
            if (!url.Contains("://")) url = "https://" + url;
            await Send("Open link", 20000, "shell", "am start -a android.intent.action.VIEW -d " + Adb.ShellQuote(url));
        }

        async Task Screenshot()
        {
            string serial = Serial();
            if (serial == null) return;
            Log("Taking screenshot...");
            AdbResult r = await Exec(30000, "-s", serial, "exec-out", "screencap", "-p");
            if (r.ExitCode != 0 || r.Raw.Length < 8 || r.Raw[1] != 'P' || r.Raw[2] != 'N' || r.Raw[3] != 'G')
            {
                Log("Screenshot failed. " + (r.Raw.Length < 500 ? r.Output : ""));
                return;
            }
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ADB Remote");
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, "screenshot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
                File.WriteAllBytes(file, r.Raw);
                Log("Saved " + file);
                Process.Start(file);
            }
            catch (Exception ex) { Log("Screenshot: " + ex.Message); }
        }

        async Task InstallApk()
        {
            if (Serial() == null) return;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Android app (*.apk)|*.apk";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Log("Installing " + Path.GetFileName(d.FileName) + "... this can take a few minutes.");
                await Send("Install", 600000, "install", "-r", d.FileName);
            }
        }

        async Task Reboot()
        {
            string serial = Serial();
            if (serial == null) return;
            if (MessageBox.Show(this, "Restart " + target.SelectedItem + " now?", "Reboot phone",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            // Use the serial shown in the question, even if the list changed while it was open.
            AdbResult r = await Exec(20000, "-s", serial, "reboot");
            Log("Reboot: " + (r.Output.Length > 0 ? r.Output : "sent"));
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
