using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ShortcutLauncher
{
    /// <summary>ラベルと入力欄を縦に並べる小さなダイアログの土台。</summary>
    internal abstract class DialogBase : Form
    {
        protected readonly TableLayoutPanel Grid = new TableLayoutPanel();

        protected DialogBase(string title, int width)
        {
            Text = title;
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Px(14));

            Grid.ColumnCount = 2;
            Grid.AutoSize = true;
            Grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Grid.Location = new Point(Px(14), Px(14));
            Grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(width)));
            Controls.Add(Grid);
        }

        protected int Px(int value) { return value * DeviceDpi / 96; }

        protected void AddRow(string label, Control control)
        {
            int row = Grid.RowCount++;
            Grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (label != null)
                Grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, Px(6), Px(10), Px(6)) }, 0, row);
            control.Margin = new Padding(0, Px(4), 0, Px(4));
            if (control is TextBox || control is ComboBox) control.Dock = DockStyle.Fill;
            Grid.Controls.Add(control, 1, row);
        }

        protected Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, MinimumSize = new Size(Px(88), Px(30)),
                Margin = new Padding(0, 0, Px(6), 0) };
        }

        /// <summary>F1 で開くヘルプの項目。</summary>
        protected virtual string HelpTopicName { get { return null; } }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F1) { HelpForm.Open(this, HelpTopicName); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>別スレッドから UI スレッドへ処理を渡す。閉じた後なら何もしない。</summary>
        protected void Post(Action action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
            catch (InvalidOperationException) { } // 直前に閉じられた
        }

        protected static FlowLayoutPanel Row(params Control[] controls)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            p.Controls.AddRange(controls);
            return p;
        }

        protected void AddOkCancel(Action onOk)
        {
            var ok = MakeButton("OK");
            var cancel = MakeButton("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) => onOk();
            var row = Row(ok, cancel);
            AddRow(null, row);
            row.Anchor = AnchorStyles.Right;
            row.Margin = new Padding(0, Px(12), 0, 0);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }

    internal sealed class EditForm : DialogBase
    {
        private readonly ShortcutItem _item;
        private readonly TextBox _target = new TextBox();
        private string _autoName;
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _keywords = new TextBox();
        private readonly ComboBox _group = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        private readonly TextBox _args = new TextBox();
        private readonly TextBox _dir = new TextBox();
        private readonly CheckBox _admin = new CheckBox { Text = "常に管理者として起動する", AutoSize = true };

        protected override string HelpTopicName { get { return HelpTopic.Register; } }

        public EditForm(ShortcutItem item, List<string> groups, string title) : base(title, 400)
        {
            _item = item;
            _target.Text = item.Target;
            _name.Text = item.Name;
            _keywords.Text = item.Keywords;
            _group.Items.AddRange(groups.ToArray());
            _group.Text = item.Group;
            _args.Text = item.Arguments;
            _dir.Text = item.WorkingDirectory;
            _admin.Checked = item.RunAsAdmin;

            var file = MakeButton("ファイル...");
            var folder = MakeButton("フォルダ...");
            file.Click += (s, e) => PickFile();
            folder.Click += (s, e) => PickFolder();

            AddRow("場所 / URL", _target);
            AddRow(null, Row(file, folder));
            AddRow(null, new Label { Text = "この画面にドラッグ&&ドロップしても入力できます。", AutoSize = true, ForeColor = Color.DimGray });
            AddRow("名前", _name);
            AddRow("キーワード", _keywords);
            AddRow("グループ", _group);
            AddRow("引数", _args);
            AddRow("作業フォルダ", _dir);
            AddRow(null, _admin);
            AddOkCancel(Accept);

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = DropData.HasFiles(e.Data) || DroppedUrl(e.Data) != null ? DropData.Effect(e) : DragDropEffects.None;
            DragDrop += (s, e) => Receive(e.Data);
        }

        private static ShortcutItem DroppedUrl(IDataObject data)
        {
            var item = DropData.TextItem(data);
            return item == null || item.IsText ? null : item;
        }

        private void Receive(IDataObject data)
        {
            if (!DropData.HasFiles(data)) { var url = DroppedUrl(data); if (url != null) Fill(url); return; }
            var files = DropData.Files(data);
            if (files.Length == 1) Fill(ShortcutFactory.FromPath(files[0]));
            // ドロップの処理中に待つとエクスプローラーまで止まるので、終わってから出す。
            else if (files.Length > 1)
                Post(() => MessageBox.Show(this, "この画面で入力できるのは 1 つだけです。\nまとめて登録するときは、一覧の画面へドロップしてください。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information));
        }

        private void PickFile()
        {
            using (var d = new OpenFileDialog { Filter = "すべてのファイル|*.*", DereferenceLinks = false })
                if (d.ShowDialog(this) == DialogResult.OK) Fill(ShortcutFactory.FromPath(d.FileName));
        }

        private void PickFolder()
        {
            using (var d = new FolderBrowserDialog())
                if (d.ShowDialog(this) == DialogResult.OK) Fill(ShortcutFactory.FromPath(d.SelectedPath));
        }

        private void Fill(ShortcutItem picked)
        {
            _target.Text = picked.Target;
            _args.Text = picked.Arguments;
            _dir.Text = picked.WorkingDirectory;
            // 選び直したときは、前に自動で入れた名前も入れ替える。手で直した名前は残す。
            if (_name.Text.Trim().Length == 0 || _name.Text == _autoName) _name.Text = _autoName = picked.Name;
        }

        private void Accept()
        {
            string target = ShortcutFactory.CleanTarget(_target.Text);
            if (target.Length == 0)
            {
                MessageBox.Show(this, "場所またはURLを入力してください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _target.Focus();
                return;
            }
            string name = _name.Text.Trim();
            _item.Target = target;
            _item.Name = name.Length > 0 ? name : ShortcutFactory.FromText(target).Name;
            _item.Keywords = _keywords.Text.Trim();
            _item.Group = _group.Text.Trim();
            _item.Arguments = _args.Text.Trim();
            _item.WorkingDirectory = ShortcutFactory.CleanTarget(_dir.Text);
            _item.RunAsAdmin = _admin.Checked;
            _item.Refresh();
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>クリップボードにコピーする文字列の追加・編集。</summary>
    internal sealed class TextForm : DialogBase
    {
        private readonly ShortcutItem _item;
        private readonly TextBox _text = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, MaxLength = 0 };
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _keywords = new TextBox();
        private readonly ComboBox _group = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };

        private readonly ListBox _files = new ListBox { IntegralHeight = false, HorizontalScrollbar = true, SelectionMode = SelectionMode.MultiExtended };

        protected override string HelpTopicName { get { return HelpTopic.Snippet; } }

        public TextForm(ShortcutItem item, List<string> groups, string title) : base(title, 460)
        {
            _item = item;
            _text.Text = ShortcutFactory.WindowsNewLines(item.Text);
            _text.MinimumSize = new Size(0, Px(200));
            _text.KeyDown += (s, e) =>
            {
                if (e.KeyData != (Keys.Control | Keys.A)) return;
                _text.SelectAll();
                e.SuppressKeyPress = true;
            };
            _name.Text = item.Name;
            _keywords.Text = item.Keywords;
            _group.Items.AddRange(groups.ToArray());
            _group.Text = item.Group;

            AddRow("名前", _name);
            AddRow("文字列", _text);

            _files.Items.AddRange(item.Attachments.ToArray());
            _files.Size = new Size(Px(460), Px(62));
            var attach = MakeButton("ファイルを添付...");
            var detach = MakeButton("外す");
            attach.Click += (s, e) => PickFiles();
            detach.Click += (s, e) => { foreach (var f in _files.SelectedItems.Cast<object>().ToList()) _files.Items.Remove(f); };
            AddRow("添付", _files);
            AddRow(null, Row(attach, detach));

            AddRow("キーワード", _keywords);
            AddRow("グループ", _group);

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = DropData.HasFiles(e.Data) ? DropData.Effect(e) : DragDropEffects.None;
            DragDrop += (s, e) => Attach(DropData.Files(e.Data));
            AddOkCancel(Accept);
        }

        private void PickFiles()
        {
            using (var d = new OpenFileDialog { Filter = "すべてのファイル|*.*", Multiselect = true })
                if (d.ShowDialog(this) == DialogResult.OK) Attach(d.FileNames);
        }

        private void Attach(string[] paths)
        {
            foreach (var p in paths)
                if (!_files.Items.Contains(p) && PathProbe.DirectoryExists(p) != true) _files.Items.Add(p); // フォルダは貼り付けられないので除く
        }

        private void Accept()
        {
            if (string.IsNullOrWhiteSpace(_text.Text))
            {
                MessageBox.Show(this, "文字列を入力してください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _text.Focus();
                return;
            }
            string name = _name.Text.Trim();
            _item.Attachments = _files.Items.Cast<string>().ToList();
            _item.Text = ShortcutFactory.WindowsNewLines(_text.Text);
            _item.Name = name.Length > 0 ? name : ShortcutFactory.OneLine(_item.Text, 30);
            _item.Keywords = _keywords.Text.Trim();
            _item.Group = _group.Text.Trim();
            _item.Refresh();
            DialogResult = DialogResult.OK;
        }
    }

    internal sealed class GroupForm : DialogBase
    {
        private readonly TextBox _name = new TextBox();
        private readonly Func<string, bool> _isTaken;

        public string GroupName { get { return _name.Text.Trim(); } }

        protected override string HelpTopicName { get { return HelpTopic.Groups; } }

        public GroupForm(string title, string name, Func<string, bool> isTaken) : base(title, 260)
        {
            _isTaken = isTaken;
            _name.Text = name;
            AddRow("グループ名", _name);
            AddOkCancel(Accept);
        }

        private void Accept()
        {
            if (GroupName.Length > 0 && !_isTaken(GroupName)) { DialogResult = DialogResult.OK; return; }
            MessageBox.Show(this, GroupName.Length == 0 ? "グループ名を入力してください。" : "同じ名前のグループがあります。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _name.Focus();
        }
    }

    internal sealed class SettingsForm : DialogBase
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "ShortcutLauncher";

        private readonly CheckBox _useHotkey = new CheckBox { Text = "キーを押して画面を呼び出す", AutoSize = true };
        private readonly TextBox _hotkey = new TextBox { ReadOnly = true, BackColor = SystemColors.Window };
        private readonly Label _hint = new Label { AutoSize = true, ForeColor = Color.DimGray };
        private readonly CheckBox _startup = new CheckBox { Text = "Windowsの起動時に自動で常駐する", AutoSize = true };
        private readonly bool _startupBefore;

        public bool HotkeyEnabled { get { return _useHotkey.Checked; } }
        public int HotkeyModifiers { get; private set; }
        public int HotkeyKey { get; private set; }

        protected override string HelpTopicName { get { return HelpTopic.Settings; } }

        /// <param name="export">「エクスポート」が押されたとき。引数は親にするウィンドウ。</param>
        /// <param name="import">「インポート」が押されたとき。</param>
        public SettingsForm(bool useHotkey, int modifiers, int key, Action<IWin32Window> export, Action<IWin32Window> import)
            : base("設定", 360)
        {
            HotkeyModifiers = modifiers;
            HotkeyKey = key;
            _hotkey.Text = Describe(modifiers, key);
            _useHotkey.Checked = _hotkey.Enabled = useHotkey;
            _hotkey.BackColor = useHotkey ? SystemColors.Window : SystemColors.Control;
            _useHotkey.CheckedChanged += (s, e) =>
            {
                _hotkey.Enabled = _useHotkey.Checked;
                _hotkey.BackColor = _useHotkey.Checked ? SystemColors.Window : SystemColors.Control;
                _hint.Text = HintText;
            };
            _hint.Text = HintText;
            _startupBefore = _startup.Checked = ReadStartup();

            AddRow("呼び出しキー", _useHotkey);
            AddRow(null, _hotkey);
            AddRow(null, _hint);
            AddRow(null, _startup);

            var exportButton = MakeButton("エクスポート...");
            var importButton = MakeButton("インポート...");
            exportButton.Click += (s, e) => export(this);
            importButton.Click += (s, e) => import(this);
            AddRow("登録内容", Row(exportButton, importButton));
            AddOkCancel(Accept);
        }

        private string HintText
        {
            get
            {
                return _useHotkey.Checked
                    ? "欄をクリックして、キーを押してください。"
                    : "右下の稲妻アイコンのクリックで開きます。";
            }
        }

        public static string Describe(int modifiers, int key)
        {
            return ((modifiers & 2) != 0 ? "Ctrl + " : "") + ((modifiers & 1) != 0 ? "Alt + " : "") +
                   ((modifiers & 4) != 0 ? "Shift + " : "") + (Keys)key;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!_hotkey.Focused) return base.ProcessCmdKey(ref msg, keyData);
            var key = keyData & Keys.KeyCode;
            int mods = ((keyData & Keys.Alt) != 0 ? 1 : 0) | ((keyData & Keys.Control) != 0 ? 2 : 0) |
                       ((keyData & Keys.Shift) != 0 ? 4 : 0);
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.ProcessKey) return true;
            // Ctrl か Alt のない組み合わせは通常の入力を奪うので、ファンクションキーだけ許可する。
            bool functionKey = key >= Keys.F1 && key <= Keys.F24;
            if (((mods & 3) == 0 && !functionKey) || keyData == (Keys.Alt | Keys.F4))
                return base.ProcessCmdKey(ref msg, keyData);
            HotkeyModifiers = mods;
            HotkeyKey = (int)key;
            _hotkey.Text = Describe(mods, (int)key);
            return true;
        }

        private void Accept()
        {
            try { if (_startup.Checked != _startupBefore) WriteStartup(_startup.Checked); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                MessageBox.Show(this, "自動起動の設定を変更できませんでした。\n" + ex.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
        }

        private static string StartupCommand
        {
            get { return "\"" + Application.ExecutablePath + "\" " + Program.TrayArgument; }
        }

        private static bool ReadStartup()
        {
            // exe を移動した場合は未設定として扱い、チェックし直せば直るようにする。
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunValue) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>自動常駐が設定されていれば、今の exe を起動するように直す。</summary>
        public static void MoveStartup()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k != null && k.GetValue(RunValue) != null) k.SetValue(RunValue, StartupCommand);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException) { }
        }

        private static void WriteStartup(bool enabled)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) k.SetValue(RunValue, StartupCommand);
                else k.DeleteValue(RunValue, false);
            }
        }
    }
}
