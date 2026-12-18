using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Threading.Tasks;

namespace LanKite
{
    public partial class Desktop
    {
        static readonly string ProgramFile = Assembly.GetExecutingAssembly().Location;
        static void ValidateFolder(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
                throw new IOException("请选择本机磁盘上的文件夹。");
            Directory.CreateDirectory(path);
            using (var file = new FileStream(Path.Combine(path, ".kite-" + Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
            {
                file.WriteByte(1);
            }
        }

        // Advisory only. Never change firewall rules or Windows network settings.
        sealed class ConnectionCheck
        {
            public string Hint, Details;
            public bool Ready;

            public ConnectionCheck(string hint, string details, bool ready = false)
            {
                Hint = hint;
                Details = details;
                Ready = ready;
            }
        }

        static ConnectionCheck NetworkHint()
        {
            if (Network.Addresses().Length == 0)
                return new ConnectionCheck("暂未连接局域网", "请连接 Wi-Fi 或网线，再点「重新检测」。");
            string profile = "网络类型未知";
            try
            {
                dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                int types = (int)policy.CurrentProfileTypes;
                var labels = new List<string>();
                if ((types & 1) != 0)
                    labels.Add("域");
                if ((types & 2) != 0)
                    labels.Add("专用");
                if ((types & 4) != 0)
                    labels.Add("公用");
                if (labels.Count > 0)
                    profile = "当前网络 · " + String.Join(" / ", labels);
                bool tcp = false, udp = false, block = false;
                foreach (dynamic rule in policy.Rules)
                {
                    if (!(bool)rule.Enabled || (int)rule.Direction != 1 || ((int)rule.Profiles & 2) == 0)
                        continue;
                    string path = (string)rule.ApplicationName;
                    if (String.IsNullOrEmpty(path) || !String.Equals(Environment.ExpandEnvironmentVariables(path.Trim('"')), ProgramFile, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int proto = (int)rule.Protocol;
                    if ((int)rule.Action == 0)
                    {
                        block = true;
                        continue;
                    }

                    tcp |= proto == 6 || proto == 256;
                    udp |= proto == 17 || proto == 256;
                }

                var detail = profile + "   ·   " + (block ? "检测到阻止规则" : tcp && udp ? "已检测到允许规则" : "请检查应用权限");
                if ((types & 4) != 0 && (types & 3) == 0)
                    return new ConnectionCheck("公用网络可能限制设备发现", "当前为公用网络。仅在可信网络中切换为「专用」。");
                if (block)
                    return new ConnectionCheck("防火墙可能阻止连接", detail);
                if ((types & 2) == 0)
                    return new ConnectionCheck("请确认当前网络允许设备互访", detail);
                if (!tcp || !udp)
                    return new ConnectionCheck("首次连接时，请允许专用网络访问", detail);
                return new ConnectionCheck("已检测到专用网络允许规则", detail, true);
            }
            catch
            {
                return new ConnectionCheck("请检查网络权限", profile + "   ·   请手动检查防火墙权限");
            }
        }

        void OpenSystem(string uri)
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            catch
            {
                MessageBox.Show(W, "无法打开系统页面。请从 Windows 设置中搜索“网络状态”或“允许应用通过防火墙”。", "纸鸢快传");
            }
        }

        Button SmallButton(string title, Action run)
        {
            var b = ButtonOf(title);
            b.Height = 32;
            b.FontSize = 12.5;
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Click += (s, e) => run();
            return b;
        }

        // The setup form stays alive while help is open, so Back never loses the user's edits.
        void Welcome(bool first)
        {
            if (dialogOpen || disposed)
                return;
            dialogOpen = true;
            try
            {
                Restore();
                var window = (Window)Resource("Welcome.xaml");
                window.Owner = W;
                window.Width = Math.Min(window.Width, SystemParameters.WorkArea.Width - 8);
                var name = (TextBox)window.FindName("Nick");
                var folder = (TextBlock)window.FindName("InboxPath");
                var visible = (CheckBox)window.FindName("Share");
                var mode = (TextBlock)window.FindName("ShareHint");
                var signal = (Ellipse)window.FindName("Signal");
                var hint = (TextBlock)window.FindName("Hint");
                var details = (TextBlock)window.FindName("Details");
                var scroll = (ScrollViewer)window.FindName("PageScroll");
                var setup = (StackPanel)window.FindName("SetupPage");
                var help = (StackPanel)window.FindName("HelpPage");
                var error = (TextBlock)window.FindName("NickError");
                var file = (TextBlock)window.FindName("ExePath");
                var header = (Border)window.FindName("Header");
                var title = (TextBlock)window.FindName("PageTitle");
                var tagline = (TextBlock)window.FindName("Tagline");
                Func<string, Button> button = key => (Button)window.FindName(key);
                var primary = button("Primary");
                var refresh = button("Refresh");
                bool showingHelp = false;
                bool closed = false;
                name.Text = id.Pref.Name;
                folder.Text = id.Pref.Folder;
                folder.ToolTip = folder.Text;
                file.Text = ProgramFile;
                file.ToolTip = ProgramFile;
                string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
                bool inTemp = ProgramFile.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase);
                Action changeVisibility = () =>
                {
                    mode.Text = visible.IsChecked == true
                        ? "展示昵称和设备指纹，收件前需确认。"
                        : "已暂停收发，可在主界面重新开启。";
                };
                visible.Checked += (s, e) => changeVisibility();
                visible.Unchecked += (s, e) => changeVisibility();
                changeVisibility();
                Action<bool> setPage = showHelp =>
                {
                    showingHelp = showHelp;
                    setup.Visibility = showHelp ? Visibility.Collapsed : Visibility.Visible;
                    help.Visibility = showHelp ? Visibility.Visible : Visibility.Collapsed;
                    title.Text = showHelp ? "连接帮助" : "欢迎使用纸鸢快传";
                    window.Title = title.Text;
                    tagline.Text = showHelp ? "请确认双方连接了同一局域网。" : "同一局域网，拖入文件就能分享。";
                    primary.Content = showHelp ? (first ? "返回设置" : "知道了") : "开始使用";
                    window.Height = Math.Min(showHelp ? 580 : 542, SystemParameters.WorkArea.Height - 8);
                    if (window.IsVisible)
                    {
                        window.Top = W.Top + (W.ActualHeight - window.Height) / 2;
                        if (showHelp) primary.Focus(); else button("Help").Focus();
                    }
                    scroll.ScrollToTop();
                };
                Action detect = async () =>
                {
                    if (!refresh.IsEnabled || closed)
                        return;
                    refresh.IsEnabled = false;
                    details.Text = hint.Text = "正在检查网络…";
                    signal.Fill = ColorOf("#8CA0BA");
                    ConnectionCheck result;
                    try { result = await Task.Run(() => NetworkHint()); }
                    catch { result = new ConnectionCheck("请检查网络权限", "无法读取本机规则，请手动检查网络权限。"); }
                    if (closed)
                        return;
                    hint.Text = inTemp ? "请先将程序解压到固定文件夹" : result.Hint;
                    hint.ToolTip = details.Text = result.Details;
                    signal.Fill = ColorOf(!inTemp && result.Ready ? "#22AD83" : "#ED9F29");
                    refresh.IsEnabled = true;
                };
                header.MouseLeftButtonDown += (s, e) => window.DragMove();
                button("Help").Click += (s, e) => setPage(true);
                button("Location").Click += (s, e) => Explore(ProgramFile, true, (Button)s);
                button("OpenNetwork").Click += (s, e) => OpenSystem("ms-settings:network-status");
                button("OpenFirewall").Click += (s, e) => OpenSystem("windowsdefender://network/");
                refresh.Click += (s, e) => detect();
                button("PickInbox").Click += (s, e) =>
                {
                    string path = Browse();
                    if (!String.IsNullOrEmpty(path))
                    {
                        folder.Text = path;
                        folder.ToolTip = path;
                    }
                };
                name.TextChanged += (s, e) => error.Visibility = Visibility.Collapsed;
                Action back = () =>
                {
                    if (showingHelp && first) setPage(false);
                    else window.DialogResult = false;
                };
                button("Dismiss").Click += (s, e) => back();
                window.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape) { e.Handled = true; back(); }
                };
                primary.Click += (s, e) =>
                {
                    if (showingHelp) { back(); return; }
                    if (String.IsNullOrWhiteSpace(name.Text))
                    {
                        error.Visibility = Visibility.Visible;
                        name.Focus();
                        scroll.ScrollToTop();
                        return;
                    }
                    try { ValidateFolder(folder.Text); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(window, "接收位置不可写，请选择其他目录。\n" + Explain(ex), "纸鸢快传");
                        return;
                    }
                    var pref = id.Pref;
                    pref.Name = Identity.Clean(name.Text);
                    pref.Folder = folder.Text;
                    pref.Mode = visible.IsChecked == true ? "nearby" : "hidden";
                    pref.Welcomed = true;
                    try { id.Save(); }
                    catch (Exception ex)
                    {
                        pref.Welcomed = false;
                        MessageBox.Show(window, "保存失败。\n" + Explain(ex), "纸鸢快传");
                        return;
                    }
                    window.DialogResult = true;
                };
                window.Closed += (s, e) => closed = true;
                setPage(!first);
                window.Loaded += (s, e) => detect();
                window.ContentRendered += (s, e) =>
                {
                    if (first && !showingHelp) { name.Focus(); name.CaretIndex = name.Text.Length; }
                };
                bool accepted = window.ShowDialog() == true;
                if (!first)
                    return;
                if (!accepted) { Exit(); return; }
                UpdateMode();
                NetInfo();
                UpdatePeers(true);
                ConnectNow();
            }
            finally { dialogOpen = false; }
        }

        void EditSettings()
        {
            if (dialogOpen || disposed)
                return;
            var body = new StackPanel();
            var pref = id.Pref;
            var profile = Field(pref.Name);
            profile.MaxLength = 28;
            var folder = Label(pref.Folder, 13, "#34496A");
            folder.ToolTip = folder.Text;
            var direct = new Dictionary<string, CheckBox>();
            body.Children.Add(Label("我的昵称", 14, "#1F2941", true, 12));
            body.Children.Add(profile);
            var line = Columns(62, -1, 109);
            line.Children.Add(Label("保存到", 13, "#667488"));
            Put(line, folder, 1);
            Put(line, SmallButton("更改目录", () =>
            {
                var path = Browse();
                if (!String.IsNullOrEmpty(path))
                {
                    folder.Text = path;
                    folder.ToolTip = path;
                }
            }), 2);
            line.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(line);
            body.Children.Add(Paragraph("本机设备指纹   " + id.Pin.Substring(0, 8) + "   ·   可与发送人核对"));
            body.Children.Add(Label("信任与自动接收", 14, "#1C1F25", true, 16));
            body.Children.Add(Paragraph("只为自己的已配对设备开启。启用后，该设备发送的文件和文件夹直接保存，文字与截图仍需确认。", 4));
            if (id.All().Length == 0)
                body.Children.Add(Paragraph("还没有配对设备。点击主界面左侧的「配对与管理」可添加。"));
            foreach (var c in id.All())
            {
                var toggle = Option(c.Name + "  ·  " + c.Pin.Substring(0, 8), c.DirectFiles);
                direct.Add(c.Pin, toggle);
                body.Children.Add(toggle);
            }

            body.Children.Add(Paragraph("纸鸢快传 LanKite  " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + "   ·   关闭后保留在系统托盘"));
            Func<bool> validate = () =>
            {
                if (String.IsNullOrWhiteSpace(profile.Text))
                {
                    profile.Focus();
                    return false;
                }

                try
                {
                    ValidateFolder(folder.Text);
                    return true;
                }
                catch (Exception e)
                {
                    MessageBox.Show(W, "接收位置不可写，请选择其他目录。\n" + Explain(e), "纸鸢快传");
                    return false;
                }
            };
            if (!Dialog("设置", body, "保存", "取消", 0, validate, 558))
                return;
            pref.Name = Identity.Clean(profile.Text);
            pref.Folder = folder.Text;
            foreach (var item in direct)
                id.SetDirectFiles(item.Key, item.Value.IsChecked == true);
            try
            {
                id.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(W, "保存失败。\n" + Explain(ex), "纸鸢快传");
                return;
            }

            UpdateMode();
            NetInfo();
            UpdatePeers(true);
            net.Announce();
            Alert("设置已保存");
        }
    }
}
