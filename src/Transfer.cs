using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Threading;

namespace LanKite
{
    public sealed class Transfer
    {
        public Peer Peer;
        public Parcel Data;
        public bool Incoming;
        public string State;
        public long Done;
        public Action CancelConnection;
        public volatile bool Cancelled;
        public DateTime Started = DateTime.Now;
        public readonly CancellationTokenSource Queue = new CancellationTokenSource();
        public void Cancel()
        {
            Cancelled = true;
            Queue.Cancel();
            var a = CancelConnection;
            if (a != null)
                a();
        }
    }

    // Bounded frames on the authenticated stream. One transaction per connection.
    internal sealed class Wire
    {
        readonly Stream stream;
        static readonly UTF8Encoding Utf = new UTF8Encoding(false, true);
        public Wire(Stream stream)
        {
            this.stream = stream;
        }

        public void Put(byte[] b)
        {
            stream.Write(b, 0, b.Length);
        }

        public byte[] Take(int len)
        {
            var buf = new byte[len];
            int offset = 0;
            while (offset < len)
            {
                int k = stream.Read(buf, offset, len - offset);
                if (k == 0)
                    throw new EndOfStreamException("对方已断开连接。");
                offset += k;
            }

            return buf;
        }

        public void Write(string s)
        {
            byte[] b = Utf.GetBytes(s);
            if (b.Length > 8192)
                throw new IOException("内容名称过长。");
            Put(BitConverter.GetBytes(b.Length));
            Put(b);
        }

        public string Read(int limit = 256)
        {
            int n = BitConverter.ToInt32(Take(4), 0);
            if (n < 0 || n > limit)
                throw new IOException("消息格式不正确。");
            return Utf.GetString(Take(n));
        }

        public void Expect(string expected)
        {
            string status = Read();
            if (status == expected)
                return;
            switch (status)
            {
                case "NO":
                    throw new IOException("对方拒绝了请求，或等待确认超时。");
                case "LOCKED":
                    throw new IOException("请在另一台电脑上打开纸鸢快传主窗口后再配对。");
                case "UNKNOWN":
                    throw new IOException("对方暂不接收，请确认可见范围或配对状态。");
                case "BUSY":
                    throw new IOException("对方正在处理其他请求，请稍后再试。");
                case "SPACE":
                    throw new IOException("接收电脑的磁盘空间不足。");
                case "FAILED":
                    throw new IOException("对方保存失败，请检查接收位置和磁盘空间。");
                default:
                    throw new IOException("连接中断或软件版本不一致。");
            }
        }

        public void Send(Transfer t)
        {
            var p = t.Data;
            p.Check();
            Write(p.Kind);
            Write(p.Title);
            Put(BitConverter.GetBytes(p.Count));
            Put(BitConverter.GetBytes(p.Size));
            t.State = "等待对方接收";
            Expect("READY");
            t.State = "发送中";
            var buffer = new byte[128 * 1024];
            if (p.Kind == "files")
            {
                foreach (var f in p.Items)
                {
                    Write(f.Name);
                    Put(BitConverter.GetBytes(f.Length));
                    if (f.Length < 0)
                        continue;
                    using (var input = File.Open(f.Source, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (input.Length != f.Length)
                            throw new IOException("文件大小已改变，请重新选择。");
                        Copy(t, input, stream, f.Length, buffer);
                    }
                }
            }
            else
                using (var input = new MemoryStream(p.Kind == "text" ? Utf.GetBytes(p.Text) : p.Image, false))
                    Copy(t, input, stream, p.Size, buffer);
            t.State = "等待校验";
            Expect("DONE");
        }

        public Parcel Offer()
        {
            var p = new Parcel
            {
                Kind = Read(8),
                Title = Read(2048),
                Count = BitConverter.ToInt32(Take(4), 0),
                Size = BitConverter.ToInt64(Take(8), 0)
            };
            p.Check();
            p.Title = p.Kind == "text" ? "文字消息" : p.Kind == "png" ? "剪贴板截图" : System.Text.RegularExpressions.Regex.Replace(p.Title, @"[\p{Cc}\p{Zl}\p{Zp}\u202a-\u202e\u2066-\u2069]", "");
            return p;
        }

        void Copy(Transfer t, Stream src, Stream dst, long bytes, byte[] buffer)
        {
            using (var sha = SHA256.Create())
            {
                while (bytes > 0)
                {
                    if (t.Cancelled)
                        throw new OperationCanceledException();
                    int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
                    if (n <= 0)
                        throw new EndOfStreamException("传输中断，内容不完整。");
                    dst.Write(buffer, 0, n);
                    sha.TransformBlock(buffer, 0, n, buffer, 0);
                    Interlocked.Add(ref t.Done, n);
                    bytes -= n;
                }

                sha.TransformFinalBlock(new byte[0], 0, 0);
                if (t.Incoming)
                {
                    if (!sha.Hash.SequenceEqual(Take(32)))
                        throw new IOException("内容校验失败，已丢弃此批文件。");
                }
                else
                    Put(sha.Hash);
            }
        }

        static readonly object commit = new object ();
        static string FinalizePath(string temp, string root, string name, bool dir)
        {
            lock (commit)
            {
                string ext = dir ? "" : Path.GetExtension(name);
                string dest = Path.Combine(root, name);
                for (int i = 2; File.Exists(dest) || Directory.Exists(dest); i++)
                    dest = Path.Combine(root, name.Substring(0, name.Length - ext.Length) + " (" + i + ")" + ext);
                if (dir)
                    Directory.Move(temp, dest);
                else
                    File.Move(temp, dest);
                return dest;
            }
        }

        public void Receive(Transfer t, string root)
        {
            var p = t.Data;
            var buffer = new byte[128 * 1024];
            string temp = null;
            try
            {
                if (p.Kind != "text")
                {
                    Directory.CreateDirectory(root);
                    var disk = new DriveInfo(Path.GetPathRoot(root));
                    if (disk.AvailableFreeSpace < p.Size)
                    {
                        Write("SPACE");
                        throw new IOException("接收目录空间不足。");
                    }

                    temp = Path.Combine(root, ".lankite-" + Guid.NewGuid().ToString("N").Substring(0, 16));
                    Directory.CreateDirectory(temp);
                }

                Write("READY");
                t.State = "接收中";
                if (p.Kind == "text")
                {
                    using (var dest = new MemoryStream((int)p.Size))
                    {
                        Copy(t, stream, dest, p.Size, buffer);
                        p.Text = Utf.GetString(dest.ToArray());
                    }
                }
                else
                {
                    if (p.Kind == "png")
                    {
                        string shot = Path.Combine(temp, "截图 " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
                        using (var output = new FileStream(shot, FileMode.CreateNew, FileAccess.Write))
                            Copy(t, stream, output, p.Size, buffer);
                        using (var input = File.OpenRead(shot))
                        {
                            byte[] h = new byte[24];
                            if (input.Read(h, 0, 24) != 24 || BitConverter.ToString(h, 0, 8) != "89-50-4E-47-0D-0A-1A-0A" || Encoding.ASCII.GetString(h, 12, 4) != "IHDR")
                                throw new IOException("无效的 PNG 图片。");
                            Array.Reverse(h, 16, 4);
                            Array.Reverse(h, 20, 4);
                            long width = BitConverter.ToUInt32(h, 16), height = BitConverter.ToUInt32(h, 20);
                            if (width < 1 || height < 1 || width > 65535 || height > 65535 || width * height > 64000000)
                                throw new IOException("图片尺寸过大或无效。");
                        }
                    }
                    else
                    {
                        string first = null;
                        bool isDirectory = false;
                        for (int i = 0; i < p.Count; i++)
                        {
                            string name = Read(8192);
                            Parcel.ValidatePath(name);
                            long n = BitConverter.ToInt64(Take(8), 0);
                            if (i == 0)
                            {
                                first = name;
                                isDirectory = n < 0;
                            }

                            if (n < -1 || n > p.Size - t.Done)
                                throw new IOException("文件大小与声明不符。");
                            string dest = Path.GetFullPath(Path.Combine(temp, name.Replace('/', '\\')));
                            if (!dest.StartsWith(temp + "\\", StringComparison.OrdinalIgnoreCase))
                                throw new IOException("文件名无效。");
                            if (n < 0)
                                Directory.CreateDirectory(dest);
                            else
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                                using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.SequentialScan))
                                    Copy(t, stream, output, n, buffer);
                            }
                        }

                        if (t.Done != p.Size)
                            throw new IOException("内容不完整。");
                        // Do not commit a file whose actual name differs from the accepted offer.
                        if (first == null || first.Contains("/") || Parcel.FileTitle(first, isDirectory, Directory.GetFileSystemEntries(temp).Length) != p.Title)
                            throw new IOException("接收内容与确认的文件名不一致。");
                    }

                    if (t.Cancelled)
                        throw new OperationCanceledException();
                    var entries = Directory.GetFileSystemEntries(temp);
                    if (entries.Length == 1)
                        p.Location = FinalizePath(entries[0], root, Path.GetFileName(entries[0]), Directory.Exists(entries[0]));
                    else
                    {
                        p.Location = FinalizePath(temp, root, "纸鸢快传 " + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
                        temp = null;
                    }
                }
            }
            catch
            {
                try
                {
                    Write("FAILED");
                }
                catch
                {
                }

                throw;
            }
            finally
            {
                if (temp != null)
                    try
                    {
                        Directory.Delete(temp, true);
                    }
                    catch
                    {
                    }
            }

            // A missing receipt must not hide a successful local save.
            try
            {
                Write("DONE");
            }
            catch
            {
            }
        }
    }
}
