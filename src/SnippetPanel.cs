using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    /// <summary>
    /// 文字列を呼び出したときの窓。全文を確認し、文章と添付ファイルを順に貼り付け先へ渡す。
    /// (同時にクリップボードへ入れると、貼り付け先が片方しか受け取らないことがある)
    /// 一度コピーするか他のアプリへ移った後は、クリックしても貼り付け先からフォーカスを奪わない。
    /// </summary>
    internal sealed class SnippetPanel : DialogBase
    {
        private const int ContentWidth = 460;

        private readonly ShortcutItem _item;
        private readonly IntPtr _pasteTarget;
        private readonly List<string> _usableFiles;
        private readonly Label _guide = new Label();
        private readonly TextBox _text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            MaxLength = 0, BackColor = SystemColors.Window, AccessibleName = "プレビュー" };
        private readonly Button _close;
        private bool _passive;
        private bool _copied;

        /// <summary>最初にコピーしたときに 1 回だけ呼ばれる。</summary>
        public event Action Copied;

        /// <summary>コピーせずに一覧へ戻るときに呼ばれる。受け取った側が一覧を出してからこの窓を閉じる。</summary>
        public event Action BackRequested;

        /// <summary>フォーカスを受け取らないボタン。</summary>
        private sealed class PassiveButton : Button
        {
            public PassiveButton() { SetStyle(ControlStyles.Selectable, false); }
        }

        protected override string HelpTopicName { get { return HelpTopic.Snippet; } }

        /// <param name="pasteTarget">コピー後に戻るウィンドウ。なければ Zero。</param>
        public SnippetPanel(ShortcutItem item, IntPtr pasteTarget) : base(ShortcutFactory.OneLine(item.Name, 40), ContentWidth)
        {
            _item = item;
            _pasteTarget = pasteTarget;
            _usableFiles = new List<string>(item.Attachments);
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Grid.ColumnStyles[0].SizeType = SizeType.Absolute;
            Grid.ColumnStyles[0].Width = 0;

            _text.Text = ShortcutFactory.WindowsNewLines(item.Text);
            _text.MinimumSize = new Size(0, Px(220));
            AddRow(null, _text);

            var copyText = Passive("文章をコピー", () => Copy(new DataObject(DataFormats.UnicodeText, _item.Text), true));
            var copyFiles = Passive("ファイルをコピー", () => Copy(FileData(_usableFiles), false));
            _close = Passive("戻る", CloseOrBack);
            foreach (var path in item.Attachments) AddFile(path, copyFiles);

            _guide.Text = "Enter キーか「文章をコピー」でコピーします。";
            _guide.Size = new Size(Px(ContentWidth), Font.Height * 2 + Px(8)); // 案内が 2 行になっても窓の大きさを変えない
            AddRow(null, _guide);

            var buttons = Row(copyText, _close);
            if (item.Attachments.Count > 0)
            {
                buttons.Controls.Add(copyFiles);
                buttons.Controls.SetChildIndex(copyFiles, 1);
            }
            AddRow(null, buttons);
        }

        /// <summary>添付 1 件分の行。有無の確認を待たずに表示し、見つからないと分かったら後から外す。</summary>
        private void AddFile(string path, Button copyFiles)
        {
            string name = Path.GetFileName(path);
            var label = new Label
            {
                Text = name, UseMnemonic = false, AutoEllipsis = true, Size = new Size(Px(ContentWidth), Px(30)),
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Px(8), 0, 0, 0),
                BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                ForeColor = Color.FromArgb(37, 99, 235), Cursor = Cursors.Hand
            };
            label.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) label.DoDragDrop(FileData(new[] { path }), DragDropEffects.Copy);
            };
            AddRow(null, label);
            Shown += (s, e) => PathProbe.FileExistsAsync(path, Post, found =>
            {
                if (found) return;
                _usableFiles.Remove(path);
                copyFiles.Enabled = _usableFiles.Count > 0;
                label.Enabled = false;
                label.Text = name + "(見つかりません)";
            });
        }

        private Button Passive(string text, Action click)
        {
            var b = new PassiveButton { Text = text, AutoSize = true, MinimumSize = new Size(Px(88), Px(30)), Margin = new Padding(0, 0, Px(6), 0) };
            b.Click += (s, e) => click();
            return b;
        }

        private static DataObject FileData(IEnumerable<string> paths)
        {
            var list = new StringCollection();
            foreach (var p in paths) list.Add(p);
            var data = new DataObject();
            data.SetFileDropList(list);
            return data;
        }

        private void Copy(DataObject data, bool text)
        {
            // 他のアプリがクリップボードを使用中のことがあるので、少し待って再試行する。
            try { Clipboard.SetDataObject(data, true, 10, 50); }
            catch (ExternalException)
            {
                _guide.Text = "コピーできませんでした。もう一度押してください。";
                return;
            }

            _guide.Text = !text ? "ファイルをコピーしました。Ctrl+V で貼り付けてください。"
                : "文章をコピーしました。Ctrl+V で貼り付けたら、次は「ファイルをコピー」を押すか、ファイル名をドラッグしてください。";
            if (!_copied)
            {
                _copied = true;
                if (Copied != null) Copied();
            }
            if (ActiveForm == this && _pasteTarget != IntPtr.Zero) NativeMethods.SetForegroundWindow(_pasteTarget);
            BecomePassive();
            if (_item.Attachments.Count == 0) Close();
        }

        private void BecomePassive()
        {
            _passive = true;
            _close.Text = "閉じる";
        }

        private void CloseOrBack()
        {
            // 先に閉じると他のアプリが前面に出て、一覧を前に出せなくなることがある。閉じるのは一覧側に任せる。
            if (!_passive && BackRequested != null) BackRequested();
            else Close();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Right - Width - Px(16), area.Bottom - Height - Px(16));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            _text.Focus();
            _text.Select(0, 0);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            BecomePassive();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Enter: Copy(new DataObject(DataFormats.UnicodeText, _item.Text), true); return true;
                case Keys.Escape: CloseOrBack(); return true;
                case Keys.Control | Keys.A: _text.SelectAll(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
            if (m.Msg == WM_MOUSEACTIVATE && _passive) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }
    }
}
