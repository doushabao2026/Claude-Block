using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ClaudeBlock
{
    internal sealed class MainForm : Form
    {
        private readonly Label _status;
        private readonly TextBox _log;
        private readonly Label _footer;
        private readonly CheckBox _restartBrowser;
        private readonly List<Button> _buttons = new List<Button>();
        private bool _busy;

        internal MainForm()
        {
            // Dpi mode with a 96-DPI baseline: ClientSize below is then expressed in DIPs, so
            // a 150% display gets a window that looks the same size as on a 100% one.
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = "Claude-Block";
            ClientSize = new Size(700, 600);
            MinimumSize = new Size(660, 520);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(250, 250, 250);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(14)
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            var title = new Label
            {
                Text = "Claude-Block",
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 2)
            };
            root.Controls.Add(title, 0, 0);

            var statusBox = new GroupBox
            {
                Text = "当前状态",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10),
                Margin = new Padding(0, 4, 0, 8)
            };
            _status = new Label
            {
                Text = "读取中…",
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5f)
            };
            statusBox.Controls.Add(_status);
            root.Controls.Add(statusBox, 0, 1);

            var center = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Margin = new Padding(0)
            };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.Controls.Add(center, 0, 2);

            var buttonRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 0, 0, 8)
            };
            center.Controls.Add(buttonRow, 0, 0);

            var toChina = MakeButton("切到中国", delegate { return RunAsync("cn"); });
            toChina.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            var toUs = MakeButton("切到美国", delegate { return RunAsync("us"); });
            toUs.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            var blockOnly = MakeButton("只封锁 Claude", delegate { return RunAsync("block"); });
            var unblockOnly = MakeButton("只解除封锁", delegate { return RunAsync("unblock"); });
            var refresh = MakeButton("刷新状态", delegate { return RefreshAsync(); });

            buttonRow.Controls.Add(toChina);
            buttonRow.Controls.Add(toUs);
            buttonRow.Controls.Add(blockOnly);
            buttonRow.Controls.Add(unblockOnly);
            buttonRow.Controls.Add(refresh);

            _restartBrowser = new CheckBox
            {
                Text = "切换时自动重启浏览器，让语言立即生效（会先关闭再按原会话重开）",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 8)
            };
            center.Controls.Add(_restartBrowser, 0, 1);

            var logBox = new GroupBox
            {
                Text = "日志",
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                Margin = new Padding(0)
            };
            _log = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White,
                Font = new Font("Consolas", 9f),
                WordWrap = false
            };
            logBox.Controls.Add(_log);
            center.Controls.Add(logBox, 0, 2);

            _footer = new Label
            {
                Text = "需要管理员权限的操作会自动弹出 UAC。",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 8, 0, 0)
            };
            root.Controls.Add(_footer, 0, 3);

            Load += async delegate { await RefreshAsync(); };
        }

        private Button MakeButton(string text, Func<Task> action)
        {
            var b = new Button
            {
                Text = text,
                Width = 128,
                Height = 36,
                Margin = new Padding(0, 0, 8, 0),
                FlatStyle = FlatStyle.System
            };
            b.Click += async delegate
            {
                if (_busy) return;
                await action();
            };
            _buttons.Add(b);
            return b;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (var b in _buttons) b.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void AppendLog(string line)
        {
            _log.AppendText(line + Environment.NewLine);
        }

        private async Task RefreshAsync()
        {
            SetBusy(true);
            _status.Text = "读取中…";
            try
            {
                var s = await Task.Run(delegate { return Engine.ReadStatus(); });
                _status.Text = string.Join(Environment.NewLine, Engine.StatusLines(s));
            }
            catch (Exception ex)
            {
                _status.Text = "读取状态失败：" + ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task RunAsync(string action)
        {
            SetBusy(true);
            AppendLog(string.Empty);
            AppendLog("──────── " + action + " ────────");
            var restartBrowser = _restartBrowser.Checked;
            try
            {
                if (Engine.IsAdmin())
                {
                    var r = await Task.Run(delegate { return Engine.Execute(action, restartBrowser); });
                    foreach (var l in r.Lines) AppendLog(l);
                    AppendLog("exit=" + (r.Failed ? 1 : 0));
                }
                else
                {
                    var r = await Task.Run(delegate { return Engine.RunElevated(action, restartBrowser); });
                    foreach (var l in r.Lines) AppendLog(l);
                    AppendLog("exit=" + r.ExitCode);
                }
            }
            catch (Exception ex)
            {
                AppendLog("[FAIL] " + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
            await RefreshAsync();
        }
    }
}
