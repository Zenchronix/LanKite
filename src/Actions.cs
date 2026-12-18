using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace LanKite
{
    public partial class Desktop
    {
        public static BitmapImage ReadImage(byte[] source, int pixels = 0)
        {
            using (var stream = new MemoryStream(source))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (pixels > 0)
                    bmp.DecodePixelWidth = pixels;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
        }

        static byte[] Png(BitmapSource bitmap)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var ms = new MemoryStream())
            {
                png.Save(ms);
                return ms.ToArray();
            }
        }

        void SetupDrop(FrameworkElement panel, Peer peer)
        {
            panel.AllowDrop = true;
            Action<bool> hover = on =>
            {
                El<System.Windows.Shapes.Rectangle>("Dash").Stroke = ColorOf(on ? "#3865D7" : "#00000000");
                if (peer != null)
                    panel.Opacity = on ? .66 : 1;
                if (on)
                    T("DropText").Text = peer == null ? "松开以添加文件" : "发送给 " + peer.Name;
                else
                    UpdateHeading();
            };
            panel.PreviewDragOver += (s, e) =>
            {
                bool ok = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText);
                e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
                hover(ok);
                e.Handled = true;
            };
            panel.PreviewDragLeave += (s, e) => hover(false);
            panel.PreviewDrop += (s, e) =>
            {
                hover(false);
                e.Handled = true;
                e.Effects = DragDropEffects.Copy;
                try
                {
                    if (e.Data.GetDataPresent(DataFormats.FileDrop))
                        Prepare((string[])e.Data.GetData(DataFormats.FileDrop), peer);
                    else if (e.Data.GetDataPresent(DataFormats.UnicodeText))
                        Present(Parcel.Message((string)e.Data.GetData(DataFormats.UnicodeText)), peer);
                }
                catch (Exception ex)
                {
                    Alert(Explain(ex));
                }
            };
        }

        void PickFiles()
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要发送的文件",
                Multiselect = true,
                CheckFileExists = true,
                Filter = "所有文件|*.*"
            };
            if (picker.ShowDialog(W) == true)
                Prepare(picker.FileNames);
        }

        static string Browse()
        {
            using (var dialog = new Forms.FolderBrowserDialog
            {
                Description = "选择一个本机文件夹",
                ShowNewFolderButton = true
            }

            )
                return dialog.ShowDialog() == Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }

        void PickFolder()
        {
            var path = Browse();
            if (!String.IsNullOrEmpty(path))
                Prepare(new[] { path });
        }

        async void Prepare(string[] paths, Peer target = null)
        {
            if (busy || dialogOpen)
            {
                Alert("请等待当前操作完成。");
                return;
            }

            var original = Selected().Select(p => p.Pin).ToArray();
            busy = true;
            Parcel parcel;
            try
            {
                T("DropText").Text = "正在整理文件…";
                parcel = await Task.Run(() => Parcel.Files(paths));
            }
            catch (Exception e)
            {
                Alert(Explain(e));
                return;
            }
            finally
            {
                busy = false;
                UpdateHeading();
            }

            if (target == null && !original.SequenceEqual(Selected().Select(p => p.Pin)))
            {
                pending = parcel;
                UpdateHeading();
                Alert("收件人有变化，请重新确认后发送。");
                return;
            }

            Present(parcel, target);
        }

        void Paste()
        {
            if (dialogOpen || busy)
                return;
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null)
                    throw new IOException("剪贴板为空。");
                if (data.GetDataPresent(DataFormats.FileDrop))
                {
                    Prepare((string[])data.GetData(DataFormats.FileDrop));
                    return;
                }

                if (data.GetDataPresent("PNG", false))
                {
                    var png = data.GetData("PNG", false) as MemoryStream;
                    if (png != null && png.Length > 0 && png.Length <= Parcel.MaxImage)
                    {
                        Present(Parcel.Picture(png.ToArray()));
                        return;
                    }
                }

                if (data.GetDataPresent(DataFormats.Bitmap))
                {
                    var bm = Clipboard.GetImage();
                    if (bm != null)
                    {
                        Present(Parcel.Picture(Png(bm)));
                        return;
                    }
                }

                if (data.GetDataPresent(DataFormats.UnicodeText))
                {
                    Present(Parcel.Message((string)data.GetData(DataFormats.UnicodeText)));
                    return;
                }

                Alert("先复制文字、截图或文件，再发送剪贴板。");
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Alert("剪贴板正被占用，请稍后重试。");
            }
            catch (Exception ex)
            {
                Alert(Explain(ex));
            }
        }

        public void Present(Parcel parcel, Peer target = null)
        {
            if (dialogOpen || busy)
                return;
            if (!net.Online)
            {
                Alert("请先恢复收发，再选择设备。");
                return;
            }

            Peer actual = null;
            if (target != null && (!peers.TryGetValue(target.Pin, out actual) || !Available(actual)))
            {
                Alert("对方已离线，未发送。");
                return;
            }

            var chosen = target == null ? Selected() : new[]
            {
                actual
            };
            if (chosen.Length == 0)
            {
                Restore();
                pending = parcel;
                UpdateHeading();
                Alert("已暂存。勾选一台或多台设备，再点击中央区域发送。");
                return;
            }

            try
            {
                if (!Preview(chosen, parcel))
                    return;
                if (chosen.Any(p => !peers.ContainsKey(p.Pin) || !Available(peers[p.Pin]) || peers[p.Pin].IP != p.IP || peers[p.Pin].Name != p.Name))
                {
                    pending = parcel;
                    UpdateHeading();
                    Alert("收件人有变化，本次未发送。请重新确认。");
                    return;
                }

                if (pending == parcel)
                    pending = null;
                var batch = chosen.Select(p => peers[p.Pin]).ToArray();
                foreach (var p in batch)
                    StartSend(p, parcel.ForRecipient());
                if (target == null && batch.Length > 1)
                {
                    recipients.Clear();
                    UpdatePeers(true);
                }

                UpdateHeading();
            }
            catch (Exception ex)
            {
                Alert(Explain(ex));
            }
        }

        readonly System.Threading.SemaphoreSlim sending = new System.Threading.SemaphoreSlim(4);
        async void StartSend(Peer p, Parcel parcel)
        {
            var t = new Transfer
            {
                Data = parcel,
                Peer = p,
                State = "排队中"
            };
            AddTransfer(t);
            try
            {
                await sending.WaitAsync(t.Queue.Token);
                try
                {
                    if (t.Cancelled || disposed)
                        throw new OperationCanceledException();
                    t.State = "正在连接";
                    await Task.Run(() => net.Send(t));
                }
                finally
                {
                    sending.Release();
                }
            }
            catch (Exception e)
            {
                Finish(t, e);
                return;
            }

            Finish(t, null);
        }

        class Row
        {
            public Transfer T;
            public Grid Panel;
            public TextBlock State;
            public Button Action;
            public ProgressBar Bar;
            public bool Finished, Failed;
        }

        readonly List<Row> rows = new List<Row>();
        void RefreshEmpty()
        {
            El<StackPanel>("Empty").Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int active = rows.Count(r => !r.Finished), failed = rows.Count(r => r.Failed);
            T("Stats").Text = rows.Count == 0 ? "" : (active > 0 ? active + " 进行中   ·   " : "") + (rows.Count - active - failed) + " 已完成" + (failed > 0 ? "   ·   " + failed + " 未完成" : "");
            B("Clear").Visibility = rows.Any(x => x.Finished) ? Visibility.Visible : Visibility.Collapsed;
        }

        void Remove(Row r)
        {
            rows.Remove(r);
            El<StackPanel>("History").Children.Remove(r.Panel);
        }

        void ClearFinished()
        {
            foreach (var r in rows.Where(x => x.Finished).ToArray())
                Remove(r);
            RefreshEmpty();
            Alert("已清除本次记录，接收文件仍保留在电脑上。");
        }

        public void AddTransfer(Transfer t)
        {
            var p = t.Data;
            var row = new Row
            {
                T = t,
                Panel = Columns(50, -1, 12, t.Incoming && p.Kind == "text" ? 134 : 76)
            };
            row.Panel.Height = 62;
            var badge = new Border
            {
                Background = ColorOf("#F4F5F7"),
                Width = 37,
                Height = 37,
                CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            string outline = p.Kind == "files" ? "M3,1 H12 L17,6 V18 Q17,20 15,20 H3 Q1,20 1,18 V3 Q1,1 3,1 Z M11.5,1 V6.5 H17 M5.5,11 H12.5 M5.5,15 H10" : p.Kind == "text" ? "M3,2 H17 Q19,2 19,4 V13 Q19,15 17,15 H9 L3.5,19 V15 H3 Q1,15 1,13 V4 Q1,2 3,2Z M5,7 H15 M5,10.5 H11" : "M3,2 H17 Q19,2 19,4 V16 Q19,18 17,18 H3 Q1,18 1,16 V4 Q1,2 3,2Z M1,14 L6,9 10,13 15,8 19,12 M12,6 A1.2,1.2 0 1 0 12,6.1Z";
            badge.Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(outline),
                Style = (Style)W.Resources["Line"]
            };
            row.Panel.Children.Add(badge);
            var mid = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center
            };
            var name = Label(Short(p.Title, 70), 13.5, "#21252B", true);
            name.ToolTip = p.Title;
            mid.Children.Add(name);
            row.State = Label("准备中", 12, "#717780", false, 4);
            mid.Children.Add(row.State);
            row.Bar = new ProgressBar
            {
                Style = (Style)W.Resources["TaskBar"],
                Height = 3,
                Minimum = 0,
                Maximum = 1,
                BorderThickness = new Thickness(0),
                Background = ColorOf("#EDF0F5"),
                Foreground = ColorOf("#3565E5"),
                Margin = new Thickness(0, 6, 0, 0)
            };
            mid.Children.Add(row.Bar);
            Put(row.Panel, mid, 1);
            row.Action = ButtonOf("取消", "Link");
            row.Action.Click += (s, e) => t.Cancel();
            Put(row.Panel, row.Action, 3);
            rows.Insert(0, row);
            El<StackPanel>("History").Children.Insert(0, row.Panel);
            RefreshEmpty();
            RefreshProgress();
        }

        string Direction(Transfer t)
        {
            return (t.Incoming ? "来自 " : "发往 ") + Short(t.Peer.Name, 16) + "   ·   ";
        }

        void RefreshProgress()
        {
            foreach (var row in rows.Where(r => !r.Finished))
            {
                var t = row.T;
                var done = System.Threading.Interlocked.Read(ref t.Done);
                row.Bar.Value = Math.Min(1, done / (double)Math.Max(1, t.Data.Size));
                row.State.Text = Direction(t) + (t.Cancelled ? "正在取消" : t.State ?? "准备中") + (done > 0 ? " " + (int)(row.Bar.Value * 100) + "%" : "") + "   ·   " + Parcel.Format(done) + " / " + Parcel.Format(t.Data.Size);
                row.State.ToolTip = row.State.Text;
            }
        }

        public void Finish(Transfer t, Exception ex)
        {
            var row = rows.FirstOrDefault(r => r.T == t);
            if (row == null || row.Finished)
                return;
            row.Finished = true;
            row.Failed = ex != null;
            row.Bar.Visibility = Visibility.Collapsed;
            row.Panel.Children.Remove(row.Action);
            var p = t.Data;
            string status;
            if (ex != null)
            {
                status = t.Cancelled ? "已取消" : Explain(ex);
                row.State.Foreground = ColorOf("#C34640");
                row.State.ToolTip = status;
                if (!t.Incoming)
                {
                    row.Action = ButtonOf("重试", "Link");
                    row.Action.Click += (s, e) =>
                    {
                        Peer dest;
                        if (peers.TryGetValue(t.Peer.Pin, out dest) && Available(dest))
                            Present(t.Data, dest);
                        else
                            Alert("请确认原接收设备在线且允许接收。");
                    };
                    Put(row.Panel, row.Action, 3);
                }

                Alert(t.Peer.Name + "  ·  " + status);
            }
            else
            {
                status = (t.Incoming ? "已接收" : "已发送") + "   ·   " + Parcel.Format(p.Size) + "   ·   " + DateTime.Now.ToString("HH:mm");
                if (t.Incoming)
                {
                    var action = ButtonOf(p.Kind == "files" ? "查看位置" : p.Kind == "text" ? "查看" : "复制图片", "Link");
                    action.Foreground = ColorOf("#4D5663");
                    if (p.Kind == "text")
                    {
                        var buttons = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            HorizontalAlignment = HorizontalAlignment.Right
                        };
                        var copy = ButtonOf("复制文字", "Link");
                        copy.Foreground = ColorOf("#2856C8");
                        copy.Click += (s, e) => CopyReceived(p, true);
                        buttons.Children.Add(action);
                        buttons.Children.Add(copy);
                        Put(row.Panel, buttons, 3);
                    }
                    else
                        Put(row.Panel, action, 3);
                    action.Click += (s, e) =>
                    {
                        if (p.Kind == "files")
                            Explore(p.Location, true, action);
                        else if (p.Kind == "text")
                        {
                            var body = new StackPanel();
                            var txt = Field(p.Text, true);
                            txt.IsReadOnly = true;
                            body.Children.Add(txt);
                            if (Dialog("来自 " + t.Peer.Name, body, "复制全文", "关闭", 0, null, 500))
                                CopyReceived(p, true);
                        }
                        else
                            CopyReceived(p, true);
                    };
                    Alert("已收到 " + t.Peer.Name + " 的" + (p.Kind == "files" ? "文件" : p.Kind == "text" ? "文字" : "截图") + "。");
                }
                else if (rows.All(r => r.Finished || r.T.Incoming))
                    Alert("发送任务已结束，结果见传输记录。");
            }

            row.State.Text = Direction(t) + status;
            row.State.ToolTip = row.State.Text;
            if (!t.Incoming && ex == null)
            {
                t.Data.Image = null;
                t.Data.Text = null;
                t.Data.Items.Clear();
            }

            while (rows.Count(x => x.Finished) > 40)
                Remove(rows.Last(x => x.Finished));
            RefreshEmpty();
        }

        bool CopyReceived(Parcel p, bool notify)
        {
            try
            {
                if (p.Kind == "text")
                    Clipboard.SetText(p.Text);
                else
                    Clipboard.SetImage(ReadImage(File.ReadAllBytes(p.Location)));
                if (notify)
                    Alert("已复制，可按 Ctrl + V 粘贴。");
                return true;
            }
            catch (Exception ex)
            {
                Alert("复制失败，请重试。" + Explain(ex));
                return false;
            }
        }
    }
}
