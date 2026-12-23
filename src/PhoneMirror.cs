using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace PhoneMirror
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool selftest = args.Length > 0 && (args[0] == "--selftest" || args[0] == "-selftest");
            try
            {
                Runtime.Init();
            }
            catch (Exception ex)
            {
                if (selftest) { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt"), "INIT FAIL: " + ex); return; }
                MessageBox.Show("初始化运行环境失败：\r\n" + ex.Message, "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (selftest)
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("runtime = " + Runtime.Dir);
                sb.AppendLine("scrcpy  = " + Runtime.ScrcpyExe + "  exists=" + File.Exists(Runtime.ScrcpyExe));
                sb.AppendLine("adb     = " + Runtime.AdbExe + "  exists=" + File.Exists(Runtime.AdbExe));
                sb.AppendLine("--- adb devices -l ---");
                sb.AppendLine(Runtime.RunAdb("devices -l", 20000));
                sb.AppendLine("selftest ok");
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt"), sb.ToString(), new UTF8Encoding(false));
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal static class Runtime
    {
        public static readonly string BaseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneMirror");
        public static readonly string TempDir = Path.Combine(BaseDir, "tmp");
        public static string Dir;

        public static string ScrcpyExe { get { return Path.Combine(Dir, "scrcpy.exe"); } }
        public static string AdbExe { get { return Path.Combine(Dir, "adb.exe"); } }

        public static void Init()
        {
            Directory.CreateDirectory(BaseDir);
            Directory.CreateDirectory(TempDir);

            Assembly asm = Assembly.GetExecutingAssembly();
            byte[] buf;
            using (Stream s = asm.GetManifestResourceStream("payload.zip"))
            {
                if (s == null) throw new Exception("内置运行时资源缺失 (payload.zip)");
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] b = new byte[81920];
                    int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0) ms.Write(b, 0, n);
                    buf = ms.ToArray();
                }
            }

            string hash = Hash(buf);
            string dir = Path.Combine(BaseDir, "runtime-" + hash);
            string marker = Path.Combine(dir, ".ok");
            if (!File.Exists(marker))
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                string zip = Path.Combine(BaseDir, "payload-" + hash + ".zip");
                File.WriteAllBytes(zip, buf);
                ZipFile.ExtractToDirectory(zip, dir);
                try { File.Delete(zip); } catch { }
                File.WriteAllText(marker, "ok");
            }
            Dir = dir;
        }

        private static string Hash(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string PathWithRuntime()
        {
            string cur = Environment.GetEnvironmentVariable("PATH");
            return Dir + ";" + (cur == null ? "" : cur);
        }

        public static ProcessStartInfo AdbPsi(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(AdbExe, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Dir;
            psi.EnvironmentVariables["TEMP"] = TempDir;
            psi.EnvironmentVariables["TMP"] = TempDir;
            psi.EnvironmentVariables["PATH"] = PathWithRuntime();
            return psi;
        }

        public static string RunAdb(string args, int timeoutMs)
        {
            using (Process p = new Process())
            {
                p.StartInfo = AdbPsi(args);
                p.Start();
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                string all = (o + "\n" + e).Trim();
                return all;
            }
        }

        public static ProcessStartInfo ScrcpyPsi(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(ScrcpyExe, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Dir;
            psi.EnvironmentVariables["TEMP"] = TempDir;
            psi.EnvironmentVariables["TMP"] = TempDir;
            psi.EnvironmentVariables["PATH"] = PathWithRuntime();
            return psi;
        }
    }

    internal class MainForm : Form
    {
        private ListBox lstDevices;
        private Button btnRefresh;
        private Button btnReadIp;
        private TextBox txtIp;
        private Button btnConnect;
        private Button btnDisconnect;
        private TextBox txtPairPort;
        private TextBox txtPairCode;
        private Button btnPair;
        private Button btnUsbTcpip;
        private ComboBox cmbSize;
        private ComboBox cmbRate;
        private CheckBox chkAudio;
        private Button btnStart;
        private Button btnStop;
        private TextBox txtLog;
        private StatusStrip status;
        private ToolStripStatusLabel statusLabel;
        private List<string> _serials = new List<string>();
        private Process _scrcpy;

        public MainForm()
        {
            Text = "手机投屏 · PhoneMirror";
            ClientSize = new Size(764, 706);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            BuildUi();

            Load += delegate { Log("运行环境: " + Runtime.Dir); RefreshDevices(); };
            FormClosing += delegate { StopMirror(); };
        }

        private void BuildUi()
        {
            // ---------- ① 设备 ----------
            GroupBox g1 = new GroupBox();
            g1.Text = "① 设备列表";
            g1.Location = new Point(12, 8);
            g1.Size = new Size(740, 156);
            Controls.Add(g1);

            lstDevices = new ListBox();
            lstDevices.Location = new Point(14, 24);
            lstDevices.Size = new Size(560, 116);
            lstDevices.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lstDevices.Font = new Font("Consolas", 9.5F);
            g1.Controls.Add(lstDevices);

            btnRefresh = new Button();
            btnRefresh.Text = "刷新设备";
            btnRefresh.Location = new Point(588, 24);
            btnRefresh.Size = new Size(136, 32);
            btnRefresh.Click += delegate { RefreshDevices(); };
            g1.Controls.Add(btnRefresh);

            btnReadIp = new Button();
            btnReadIp.Text = "读取手机 IP";
            btnReadIp.Location = new Point(588, 62);
            btnReadIp.Size = new Size(136, 32);
            btnReadIp.Click += delegate { ReadPhoneIp(); };
            g1.Controls.Add(btnReadIp);

            Label hint = new Label();
            hint.Text = "选中一台设备再操作";
            hint.ForeColor = Color.Gray;
            hint.Location = new Point(588, 104);
            hint.Size = new Size(136, 20);
            g1.Controls.Add(hint);

            // ---------- ② 无线连接 ----------
            GroupBox g2 = new GroupBox();
            g2.Text = "② 无线连接";
            g2.Location = new Point(12, 172);
            g2.Size = new Size(740, 128);
            Controls.Add(g2);

            AddLabel(g2, "设备 IP", 14, 32);
            txtIp = new TextBox();
            txtIp.Location = new Point(74, 28);
            txtIp.Size = new Size(190, 26);
            txtIp.Text = "";
            g2.Controls.Add(txtIp);

            btnConnect = new Button();
            btnConnect.Text = "无线连接";
            btnConnect.Location = new Point(276, 26);
            btnConnect.Size = new Size(110, 30);
            btnConnect.Click += delegate { ConnectWifi(); };
            g2.Controls.Add(btnConnect);

            btnDisconnect = new Button();
            btnDisconnect.Text = "断开无线";
            btnDisconnect.Location = new Point(394, 26);
            btnDisconnect.Size = new Size(110, 30);
            btnDisconnect.Click += delegate { DisconnectWifi(); };
            g2.Controls.Add(btnDisconnect);

            btnUsbTcpip = new Button();
            btnUsbTcpip.Text = "USB 一键开启无线";
            btnUsbTcpip.Location = new Point(512, 26);
            btnUsbTcpip.Size = new Size(212, 30);
            btnUsbTcpip.Click += delegate { EnableWirelessOverUsb(); };
            g2.Controls.Add(btnUsbTcpip);

            AddLabel(g2, "配对端口", 14, 82);
            txtPairPort = new TextBox();
            txtPairPort.Location = new Point(74, 78);
            txtPairPort.Size = new Size(70, 26);
            g2.Controls.Add(txtPairPort);

            AddLabel(g2, "配对码", 154, 82);
            txtPairCode = new TextBox();
            txtPairCode.Location = new Point(204, 78);
            txtPairCode.Size = new Size(80, 26);
            g2.Controls.Add(txtPairCode);

            btnPair = new Button();
            btnPair.Text = "配对（首次用）";
            btnPair.Location = new Point(294, 76);
            btnPair.Size = new Size(140, 30);
            btnPair.Click += delegate { PairDevice(); };
            g2.Controls.Add(btnPair);

            Label tip = new Label();
            tip.Text = "首次无线：『无线调试』→『使用配对码配对』";
            tip.ForeColor = Color.Gray;
            tip.Font = new Font("Microsoft YaHei UI", 8F);
            tip.Location = new Point(440, 84);
            tip.Size = new Size(292, 20);
            g2.Controls.Add(tip);

            // ---------- ③ 投屏 ----------
            GroupBox g3 = new GroupBox();
            g3.Text = "③ 投屏";
            g3.Location = new Point(12, 306);
            g3.Size = new Size(740, 90);
            Controls.Add(g3);

            AddLabel(g3, "分辨率", 14, 36);
            cmbSize = new ComboBox();
            cmbSize.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbSize.Location = new Point(74, 32);
            cmbSize.Size = new Size(110, 26);
            cmbSize.Items.AddRange(new object[] { "720", "1080", "1440", "原生" });
            cmbSize.SelectedIndex = 1;
            g3.Controls.Add(cmbSize);

            AddLabel(g3, "码率", 202, 36);
            cmbRate = new ComboBox();
            cmbRate.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbRate.Location = new Point(248, 32);
            cmbRate.Size = new Size(100, 26);
            cmbRate.Items.AddRange(new object[] { "4M", "8M", "16M" });
            cmbRate.SelectedIndex = 1;
            g3.Controls.Add(cmbRate);

            chkAudio = new CheckBox();
            chkAudio.Text = "声音传到电脑";
            chkAudio.Location = new Point(366, 34);
            chkAudio.Size = new Size(130, 24);
            chkAudio.Checked = true;
            g3.Controls.Add(chkAudio);

            btnStart = new Button();
            btnStart.Text = "▶ 开始投屏";
            btnStart.Location = new Point(508, 28);
            btnStart.Size = new Size(112, 34);
            btnStart.BackColor = Color.FromArgb(46, 160, 90);
            btnStart.ForeColor = Color.White;
            btnStart.FlatStyle = FlatStyle.Flat;
            btnStart.Click += delegate { StartMirror(); };
            g3.Controls.Add(btnStart);

            btnStop = new Button();
            btnStop.Text = "■ 停止";
            btnStop.Location = new Point(628, 28);
            btnStop.Size = new Size(96, 34);
            btnStop.Enabled = false;
            btnStop.Click += delegate { StopMirror(); };
            g3.Controls.Add(btnStop);

            // ---------- 日志 ----------
            Label logTitle = new Label();
            logTitle.Text = "运行日志";
            logTitle.Location = new Point(14, 402);
            logTitle.Size = new Size(100, 20);
            Controls.Add(logTitle);

            txtLog = new TextBox();
            txtLog.Location = new Point(12, 424);
            txtLog.Size = new Size(740, 248);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(30, 30, 30);
            txtLog.ForeColor = Color.FromArgb(220, 220, 220);
            txtLog.Font = new Font("Consolas", 9F);
            txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(txtLog);

            status = new StatusStrip();
            statusLabel = new ToolStripStatusLabel("就绪");
            status.Items.Add(statusLabel);
            Controls.Add(status);
        }

        private static void AddLabel(Control parent, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(text.Length * 15 + 6, 20);
            parent.Controls.Add(l);
        }

        // ================= 后台/UI 辅助 =================
        private void Bg(Action work)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { work(); }
                catch (Exception ex) { Log("错误: " + ex.Message); }
            });
        }

        private void Log(string s)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), new object[] { s }); return; }
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + Environment.NewLine);
        }

        private void SetStatus(string s)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(SetStatus), new object[] { s }); return; }
            statusLabel.Text = s;
        }

        private string SelectedSerial()
        {
            if (lstDevices.SelectedIndex < 0) return null;
            string item = lstDevices.SelectedItem as string;
            if (item == null) return null;
            int sp = item.IndexOf("  ");
            return sp > 0 ? item.Substring(0, sp) : item;
        }

        private string AnyUsbSerial()
        {
            foreach (string s in _serials) if (s.IndexOf(':') < 0) return s;
            return null;
        }

        // ================= 操作 =================
        private void RefreshDevices() { Bg(delegate { RefreshDevicesCore(); }); }

        private void RefreshDevicesCore()
        {
            string outp = Runtime.RunAdb("devices -l", 20000);
            List<string> serials = new List<string>();
            List<string> items = new List<string>();
            string[] lines = outp.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string t = raw.Trim();
                if (t.Length == 0 || t.StartsWith("List of devices") || t.StartsWith("*")) continue;
                string[] parts = Regex.Split(t, "\\s+");
                if (parts.Length < 2) continue;
                string serial = parts[0];
                string state = parts[1];
                string model = "";
                foreach (string p in parts) if (p.StartsWith("model:")) model = p.Substring(6);
                string kind = serial.IndexOf(':') >= 0 ? "无线" : "USB ";
                string disp = serial + "  [" + kind + "]  " + state + (model.Length > 0 ? "  " + model : "");
                serials.Add(serial);
                items.Add(disp);
            }
            _serials = serials;
            BeginInvoke(new Action(delegate
            {
                lstDevices.BeginUpdate();
                lstDevices.Items.Clear();
                foreach (string i in items) lstDevices.Items.Add(i);
                lstDevices.EndUpdate();
                if (items.Count == 1) lstDevices.SelectedIndex = 0;
                SetStatus(items.Count == 0 ? "未发现设备：请插 USB 或先做无线连接" : "已发现 " + items.Count + " 台设备");
                Log("设备刷新：" + (items.Count == 0 ? "（空）" : string.Join(" | ", items.ToArray())));
            }));
        }

        private void ConnectWifi()
        {
            string ip = txtIp.Text.Trim();
            if (ip.Length == 0) { MessageBox.Show("先填手机 IP（可点『读取手机 IP』）", "手机投屏"); return; }
            if (ip.IndexOf(':') < 0) ip = ip + ":5555";
            string target = ip;
            Bg(delegate
            {
                Log("adb connect " + target);
                string o = Runtime.RunAdb("connect " + target, 25000);
                Log(o);
                if (o.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0)
                    SetStatus("已连接 " + target);
                else
                    SetStatus("连接失败，看日志");
                RefreshDevicesCore();
            });
        }

        private void DisconnectWifi()
        {
            string ip = txtIp.Text.Trim();
            if (ip.Length == 0) { MessageBox.Show("先填手机 IP", "手机投屏"); return; }
            if (ip.IndexOf(':') < 0) ip = ip + ":5555";
            string target = ip;
            Bg(delegate
            {
                Log("adb disconnect " + target);
                Log(Runtime.RunAdb("disconnect " + target, 15000));
                RefreshDevicesCore();
            });
        }

        private void PairDevice()
        {
            string host = txtIp.Text.Trim();
            if (host.IndexOf(':') >= 0) host = host.Substring(0, host.IndexOf(':'));
            string port = txtPairPort.Text.Trim();
            string code = txtPairCode.Text.Trim();
            if (host.Length == 0 || port.Length == 0 || code.Length == 0)
            {
                MessageBox.Show("配对需要：手机 IP、配对端口、配对码（都在手机『无线调试 → 使用配对码配对』里）", "手机投屏");
                return;
            }
            string target = host + ":" + port;
            Bg(delegate
            {
                Log("adb pair " + target);
                string o = Runtime.RunAdb("pair " + target + " " + code, 40000);
                Log(o);
                if (o.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    SetStatus("配对成功，接着点『无线连接』");
                    Log("配对成功。端口请填『无线调试』主界面显示的 IP:端口（不是刚才的配对端口）");
                }
            });
        }

        private void EnableWirelessOverUsb()
        {
            string serial = SelectedSerial();
            if (serial == null || serial.IndexOf(':') >= 0) serial = AnyUsbSerial();
            if (serial == null)
            {
                MessageBox.Show("没找到 USB 设备。请先插数据线、手机弹出时点『允许 USB 调试』。", "手机投屏");
                return;
            }
            string s = serial;
            Bg(delegate
            {
                Log("adb -s " + s + " tcpip 5555");
                Log(Runtime.RunAdb("-s " + s + " tcpip 5555", 25000));
                SetStatus("已切无线模式：点『读取手机 IP』→『无线连接』，之后可拔线");
                Log("提示：现在点『读取手机 IP』拿到地址，再点『无线连接』，成功后可拔掉数据线。");
            });
        }

        private void ReadPhoneIp()
        {
            string serial = SelectedSerial();
            if (serial == null && _serials.Count == 1) serial = _serials[0];
            if (serial == null)
            {
                MessageBox.Show("先在列表里选中一台设备（或点『刷新设备』）", "手机投屏");
                return;
            }
            string s = serial;
            Bg(delegate
            {
                string o = Runtime.RunAdb("-s " + s + " shell ip route", 15000);
                Match m = Regex.Match(o, @"src (\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})");
                if (m.Success)
                {
                    string ip = m.Groups[1].Value;
                    BeginInvoke(new Action(delegate { txtIp.Text = ip; }));
                    Log("手机 IP = " + ip);
                    SetStatus("已读取 IP：" + ip);
                }
                else
                {
                    Log("没读到 IP，原始输出：" + o);
                    SetStatus("没读到 IP");
                }
            });
        }

        private void StartMirror()
        {
            if (_scrcpy != null && !_scrcpy.HasExited)
            {
                MessageBox.Show("已经在投屏了", "手机投屏");
                return;
            }
            string serial = SelectedSerial();
            if (serial == null)
            {
                if (txtIp.Text.Trim().Length > 0)
                    serial = txtIp.Text.Trim().IndexOf(':') >= 0 ? txtIp.Text.Trim() : txtIp.Text.Trim() + ":5555";
                else if (_serials.Count == 1)
                    serial = _serials[0];
            }
            if (serial == null)
            {
                MessageBox.Show("先选中一台设备，或填好 IP 后点『无线连接』", "手机投屏");
                return;
            }

            List<string> a = new List<string>();
            a.Add("--video-bit-rate=" + cmbRate.SelectedItem.ToString());
            if (cmbSize.SelectedItem.ToString() != "原生")
                a.Add("--max-size=" + cmbSize.SelectedItem.ToString());
            if (chkAudio.Checked) { a.Add("--audio-codec=opus"); a.Add("--audio-bit-rate=128K"); }
            else a.Add("--no-audio");
            a.Add("-s " + serial);
            a.Add("--window-title=手机投屏 " + serial);
            string args = string.Join(" ", a.ToArray());

            try
            {
                Process p = new Process();
                p.StartInfo = Runtime.ScrcpyPsi(args);
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) Log("scrcpy " + e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) Log("scrcpy " + e.Data); };
                p.EnableRaisingEvents = true;
                p.Exited += delegate
                {
                    BeginInvoke(new Action(delegate
                    {
                        Log("投屏进程结束 (exit " + SafeExitCode(p) + ")");
                        SetStatus("已停止");
                        btnStart.Enabled = true;
                        btnStop.Enabled = false;
                    }));
                };
                Log("启动: scrcpy " + args);
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                _scrcpy = p;
                btnStart.Enabled = false;
                btnStop.Enabled = true;
                SetStatus("投屏中：" + serial + "（关闭投屏窗口或点停止）");
            }
            catch (Exception ex)
            {
                Log("启动失败: " + ex.Message);
                MessageBox.Show("启动 scrcpy 失败：" + ex.Message, "手机投屏");
            }
        }

        private static string SafeExitCode(Process p)
        {
            try { return p.ExitCode.ToString(); } catch { return "?"; }
        }

        private void StopMirror()
        {
            try
            {
                if (_scrcpy != null && !_scrcpy.HasExited)
                {
                    _scrcpy.Kill();
                    Log("已请求停止投屏");
                }
            }
            catch { }
        }
    }
}
