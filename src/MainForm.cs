using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    internal sealed class MainForm : Form
    {
        public const string AppTitle = "ショートカットランチャー";
        private const int HotkeyId = 1;

        private readonly DataStore _store;
        private readonly AppData _data;
        private readonly IconCache _icons;
        private readonly TextBox _search = new TextBox();
        private readonly ListBox _list = new ListBox();
        private readonly ListBox _groups = new ListBox();
        private readonly Label _empty = new Label();
        private readonly Label _status = new Label();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly Font _nameFont;
        private SnippetPanel _snippetPanel;
        private string _group; // 表示中のグループ。null はすべて、"" は未分類。
        private int _dropIndex = -1; // ドラッグ中にマウスが乗っているグループ
        private DragDropEffects _dropEffect;
        private bool _dropHint; // ドロップを受け取れることを画面に出しているか
        private Point _dragStart;
        private IntPtr _previousWindow; // 貼り付け先として戻る、直前に使っていたウィンドウ
        private bool _opening; // 起動の依頼中。二重に起動しないため。
        private bool _startHidden;
        private bool _exiting;

        public MainForm(DataStore store, AppData data, bool startHidden)
        {
            _store = store;
            _data = data;
            _startHidden = startHidden;
            _icons = new IconCache(Post, _list.Invalidate);

            Text = AppTitle + " " + Application.ProductVersion;
            Icon = LoadIcon(SystemInformation.IconSize);
            Font = SystemFonts.MessageBoxFont;
            _nameFont = new Font(Font.FontFamily, Font.Size + 1.5f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Px(700), Px(460));
            MinimumSize = new Size(Px(520), Px(300));
            BackColor = Color.White;
            KeyPreview = true;
            AllowDrop = true;

            BuildLayout();
            BuildTray();
            RefreshList();
        }

        private static Icon LoadIcon(Size size)
        {
            using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) return new Icon(stream, size);
        }

        /// <summary>96 DPI 基準の長さを実際のピクセル数にする。</summary>
        private int Px(int value) { return value * DeviceDpi / 96; }

        public void Post(Action action)
        {
            try { if (IsHandleCreated) BeginInvoke(action); }
            catch (InvalidOperationException) { } // 終了処理中
        }

        // ---- 画面 ----

        private void BuildLayout()
        {
            _search.Dock = DockStyle.Fill;
            _search.Font = new Font(Font.FontFamily, Font.Size + 5);
            _search.AccessibleName = "検索";
            _search.TextChanged += (s, e) => RefreshList();
            _search.HandleCreated += (s, e) => NativeMethods.SendMessage(
                _search.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1, "検索(名前・キーワード・場所)");

            var top = new Panel { Dock = DockStyle.Top, Padding = new Padding(Px(12)) };
            top.Controls.Add(_search);
            top.Height = _search.PreferredHeight + Px(24);

            _list.Dock = DockStyle.Fill;
            _list.BorderStyle = BorderStyle.None;
            _list.IntegralHeight = false;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = Px(48);
            _list.AccessibleName = "ショートカット一覧";
            _list.DrawItem += DrawItem;
            _list.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && SelectAt(e.Location)) LaunchSelected(false);
            };
            _list.MouseDown += (s, e) =>
            {
                _dragStart = e.Location;
                if (e.Button == MouseButtons.Right) SelectAt(e.Location);
            };
            _list.MouseMove += (s, e) => { if (e.Button == MouseButtons.Left) DragSelected(e.Location); };
            _list.Resize += (s, e) => _list.Invalidate();
            _list.ContextMenuStrip = BuildItemMenu();

            _groups.Dock = DockStyle.Fill;
            _groups.BorderStyle = BorderStyle.None;
            _groups.IntegralHeight = false;
            _groups.DrawMode = DrawMode.OwnerDrawFixed;
            _groups.ItemHeight = Px(32);
            _groups.BackColor = SideColor;
            _groups.TabStop = false;
            _groups.AccessibleName = "グループ一覧";
            _groups.DrawItem += DrawGroup;
            _groups.MouseDown += (s, e) =>
            {
                int i = GroupIndexAt(e.Location);
                // リストボックス自身のクリック処理が終わってから一覧を作り直す。
                if (i >= 0) { var key = GroupAt(i).Key; Post(() => ShowGroup(key)); }
            };
            _groups.ContextMenuStrip = BuildGroupMenu();

            var addGroup = MakeButton("グループ追加(&G)", (s, e) => AddGroup());
            addGroup.Dock = DockStyle.Bottom;
            var side = new Panel { Dock = DockStyle.Left, Width = Px(172), BackColor = SideColor, Padding = new Padding(0, 0, 0, Px(8)) };
            side.Controls.Add(_groups);
            side.Controls.Add(addGroup);

            _empty.Dock = DockStyle.Fill;
            _empty.TextAlign = ContentAlignment.MiddleCenter;
            _empty.ForeColor = Color.DimGray;

            var add = MakeButton("追加(&N)", (s, e) => AddWithDialog());
            var addText = MakeButton("文字列追加(&T)", (s, e) => AddTextWithDialog());
            addText.Width = Px(118);
            var settings = MakeButton("設定(&S)", (s, e) => ShowSettings());
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = new Padding(0, Px(6), Px(8), Px(6))
            };
            buttons.Controls.Add(add);
            buttons.Controls.Add(addText);
            buttons.Controls.Add(settings);
            buttons.Controls.Add(MakeButton("ヘルプ(&H)", (s, e) => HelpForm.Open(this, null)));

            _status.Dock = DockStyle.Fill;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(Px(12), 0, 0, 0);
            _status.ForeColor = Color.DimGray;
            _status.AutoEllipsis = true;
            _status.UseMnemonic = false;

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Px(46), BackColor = Color.FromArgb(245, 246, 248) };
            bottom.Controls.Add(_status);
            bottom.Controls.Add(buttons);

            Controls.Add(_list);
            Controls.Add(_empty);
            Controls.Add(side);
            Controls.Add(top);
            Controls.Add(bottom);
            ActiveControl = _search;
        }

        private Button MakeButton(string text, EventHandler click)
        {
            var b = new Button { Text = text, Size = new Size(Px(84), Px(30)), FlatStyle = FlatStyle.System };
            b.Click += click;
            return b;
        }

        private ContextMenuStrip BuildItemMenu()
        {
            var menu = new ContextMenuStrip();
            var launch = menu.Items.Add("起動", null, (s, e) => LaunchSelected(false));
            launch.Font = new Font(launch.Font, FontStyle.Bold);
            var admin = menu.Items.Add("管理者として起動", null, (s, e) => LaunchSelected(true));
            var location = menu.Items.Add("ファイルの場所を開く", null, (s, e) => OpenSelectedLocation());
            menu.Items.Add(new ToolStripSeparator());
            var move = new ToolStripMenuItem("グループへ移動");
            move.DropDownItems.Add("-"); // 開く前に作り直す。空だと矢印が出ない。
            menu.Items.Add(move);
            menu.Items.Add("編集...", null, (s, e) => EditSelected());
            menu.Items.Add("削除", null, (s, e) => DeleteSelected());
            menu.Opening += (s, e) =>
            {
                e.Cancel = Selected == null;
                BuildMoveMenu(move);
                bool text = Selected != null && Selected.IsText;
                launch.Text = text ? "プレビューとコピー..." : "起動";
                admin.Visible = location.Visible = !text;
                location.Enabled = Selected != null && !ShortcutFactory.IsUrl(Selected.Target);
            };
            return menu;
        }

        private void BuildMoveMenu(ToolStripMenuItem move)
        {
            var item = Selected;
            move.DropDownItems.Clear();
            if (item == null) return;
            foreach (var name in new List<string>(_data.Groups) { "" })
            {
                string group = name;
                var entry = new ToolStripMenuItem(group.Length > 0 ? group.Replace("&", "&&") : Ungrouped, null,
                    (s, e) => MoveItem(item, group));
                entry.Checked = item.Group == group;
                move.DropDownItems.Add(entry);
            }
            move.DropDownItems.Add(new ToolStripSeparator());
            move.DropDownItems.Add("新しいグループ...", null, (s, e) =>
            {
                string group = AskGroupName("グループの追加", "");
                if (group != null) MoveItem(item, group);
            });
        }

        private ContextMenuStrip BuildGroupMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("グループを追加...", null, (s, e) => AddGroup());
            var forGroup = new[]
            {
                menu.Items.Add("名前を変更...", null, (s, e) => RenameGroup()),
                menu.Items.Add("上へ移動", null, (s, e) => ReorderGroup(-1)),
                menu.Items.Add("下へ移動", null, (s, e) => ReorderGroup(1)),
                menu.Items.Add("グループを削除", null, (s, e) => RemoveGroup())
            };
            menu.Opening += (s, e) => { foreach (var i in forGroup) i.Enabled = !string.IsNullOrEmpty(_group); };
            return menu;
        }

        private void BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("開く", null, (s, e) => ShowLauncher());
            menu.Items.Add("設定...", null, (s, e) => { ShowLauncher(); ShowSettings(); });
            menu.Items.Add("ヘルプ", null, (s, e) => { ShowLauncher(); if (OwnedForms.Length == 0) HelpForm.Open(this, null); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("終了", null, (s, e) => { _exiting = true; Close(); });
            _tray.Icon = LoadIcon(SystemInformation.SmallIconSize);
            _tray.Text = AppTitle;
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowLauncher(); };
            _tray.Visible = true;
        }

        private void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var item = (ShortcutItem)_list.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;

            using (var back = new SolidBrush(selected ? Color.FromArgb(219, 234, 254) : _list.BackColor))
                e.Graphics.FillRectangle(back, r);

            int size = Px(32), left = r.Left + Px(14);
            var box = new Rectangle(left, r.Top + (r.Height - size) / 2, size, size);
            if (item.IsText) Glyphs.Draw(e.Graphics, item.Attachments.Count > 0 ? Glyph.TextWithFile : Glyph.Text, box);
            else
            {
                bool link = HtmlIcon.PathOf(item) == null && ShortcutFactory.IsUrl(item.Target);
                var icon = link ? null : _icons.Get(item);
                if (link) Glyphs.Draw(e.Graphics, Glyph.Link, box);
                else if (icon != null) icon(e.Graphics, box);
            }

            int x = left + size + Px(12), w = r.Right - x - Px(12);
            // 複数のグループが混ざる表示では、右端にグループ名を出す。
            if (item.Group.Length > 0 && (_group == null || Searching))
            {
                int gw = Math.Min(w / 3, TextRenderer.MeasureText(e.Graphics, item.Group, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width);
                TextRenderer.DrawText(e.Graphics, item.Group, Font, new Rectangle(r.Right - Px(12) - gw, r.Top, gw, r.Height),
                    Color.FromArgb(37, 99, 235), TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
                w -= gw + Px(10);
            }
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                                          TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, item.Name, _nameFont,
                new Rectangle(x, r.Top + Px(5), w, Px(22)), Color.FromArgb(24, 24, 27), flags | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(e.Graphics, item.IsText ? item.Preview : (item.Target + " " + item.Arguments).TrimEnd(), Font,
                new Rectangle(x, r.Top + Px(26), w, Px(18)), Color.FromArgb(100, 100, 110),
                flags | TextFormatFlags.VerticalCenter);
        }

        private void DrawGroup(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var entry = GroupAt(e.Index);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            var color = e.Index == _dropIndex ? Color.FromArgb(147, 197, 253)
                : selected ? Color.FromArgb(219, 234, 254) : SideColor;
            using (var back = new SolidBrush(color)) e.Graphics.FillRectangle(back, r);

            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
                                          TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
            int cw = Px(30), gs = Px(16), tx = r.Left + Px(38);
            Glyphs.Draw(e.Graphics, entry.Key == null ? Glyph.All : entry.Key == "" ? Glyph.Ungrouped : Glyph.Group,
                new Rectangle(r.Left + Px(14), r.Top + (r.Height - gs) / 2, gs, gs));
            TextRenderer.DrawText(e.Graphics, entry.Text, Font,
                new Rectangle(tx, r.Top, r.Right - tx - cw - Px(12), r.Height), Color.FromArgb(24, 24, 27), flags);
            TextRenderer.DrawText(e.Graphics, entry.Count.ToString(), Font,
                new Rectangle(r.Right - cw - Px(10), r.Top, cw, r.Height), Color.FromArgb(100, 100, 110), flags | TextFormatFlags.Right);
        }

        // ---- グループ ----

        private const string Ungrouped = "未分類";
        private static readonly Color SideColor = Color.FromArgb(245, 246, 248);

        private sealed class GroupEntry
        {
            public string Key, Text;
            public int Count;
            public override string ToString() { return Text; } // 読み上げ用
        }

        private GroupEntry GroupAt(int index) { return (GroupEntry)_groups.Items[index]; }

        private int GroupIndexAt(Point p)
        {
            int i = _groups.IndexFromPoint(p);
            return i >= 0 && i < _groups.Items.Count && _groups.GetItemRectangle(i).Contains(p) ? i : -1;
        }

        private void RefreshGroups()
        {
            if (!string.IsNullOrEmpty(_group) && !_data.Groups.Contains(_group)) _group = null;
            if (_group == "" && _data.Groups.Count == 0) _group = null;

            var entries = new List<GroupEntry> { new GroupEntry { Text = "すべて", Count = _data.Shortcuts.Count } };
            foreach (var g in _data.Groups) entries.Add(new GroupEntry { Key = g, Text = g });
            if (_data.Groups.Count > 0) entries.Add(new GroupEntry { Key = "", Text = Ungrouped });
            foreach (var entry in entries)
                if (entry.Key != null) entry.Count = _data.Shortcuts.FindAll(s => s.Group == entry.Key).Count;

            _groups.BeginUpdate();
            _groups.Items.Clear();
            _groups.Items.AddRange(entries.ToArray());
            // 検索は全グループが対象なので、その間は「すべて」を選択表示にする。
            _groups.SelectedIndex = Searching ? 0 : entries.FindIndex(x => x.Key == _group);
            _groups.EndUpdate();
        }

        private void ShowGroup(string group)
        {
            _group = group;
            _search.Clear();
            RefreshList();
            _search.Focus();
        }

        private void CycleGroup(int delta)
        {
            int count = _groups.Items.Count;
            ShowGroup(GroupAt((_groups.SelectedIndex + delta + count) % count).Key);
        }

        private string AskGroupName(string title, string current)
        {
            using (var dialog = new GroupForm(title, current, n => { var g = _data.FindGroup(n); return g != null && g != current; }))
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.GroupName : null;
        }

        private void AddGroup()
        {
            string name = AskGroupName("グループの追加", "");
            if (name == null) return;
            string added = _data.AddGroup(name);
            Save();
            ShowGroup(added);
        }

        private void RenameGroup()
        {
            if (string.IsNullOrEmpty(_group)) return;
            string name = AskGroupName("グループ名の変更", _group);
            if (name == null) return;
            _data.RenameGroup(_group, name);
            Save();
            ShowGroup(name);
        }

        private void ReorderGroup(int delta)
        {
            if (string.IsNullOrEmpty(_group)) return;
            _data.ReorderGroup(_group, delta);
            Save();
            RefreshList(Selected);
        }

        private void RemoveGroup()
        {
            if (string.IsNullOrEmpty(_group)) return;
            if (MessageBox.Show(this, "グループ「" + _group + "」を削除しますか?\n(中のショートカットは「" + Ungrouped + "」に移ります)", AppTitle,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _data.RemoveGroup(_group);
            Save();
            ShowGroup(null);
        }

        private void MoveItem(ShortcutItem item, string group)
        {
            if (item.Group == group) return;
            _data.MoveTo(item, group);
            Save();
            RefreshList(item);
            SetStatus("「" + item.Name + "」を「" + (item.Group.Length > 0 ? item.Group : Ungrouped) + "」に移動しました");
        }

        // ---- 一覧 ----

        private bool Searching { get { return _search.Text.Trim().Length > 0; } }

        private ShortcutItem Selected { get { return _list.SelectedItem as ShortcutItem; } }

        private void RefreshList(ShortcutItem select = null)
        {
            RefreshGroups();
            _icons.SetItems(_data.Shortcuts);
            bool searching = Searching;
            var source = searching || _group == null ? _data.Shortcuts : _data.Shortcuts.FindAll(s => s.Group == _group);
            List<ShortcutItem> result = SearchEngine.Search(source, _search.Text);
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(result.ToArray());
            if (result.Count > 0) _list.SelectedIndex = Math.Max(0, select == null ? 0 : result.IndexOf(select));
            _list.EndUpdate();

            _empty.Text = _data.Shortcuts.Count == 0
                ? "まだ何も登録されていません。\n\nアプリ・ファイル・フォルダ・URL・文字列を\nここにドラッグ&&ドロップしてください。\n\n使い方は「ヘルプ」(F1 キー)で見られます。"
                : searching ? "一致するショートカットがありません。"
                : "このグループにはまだ何もありません。\n\nここにドラッグ&&ドロップするか、\n他のグループの項目を左のグループ名へドラッグしてください。";
            _list.Visible = result.Count > 0;
            _empty.Visible = result.Count == 0;
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            if (_opening) SetStatus("共有フォルダに接続しています...");
            else SetStatus(_list.Items.Count + (Searching ? " / " + _data.Shortcuts.Count : "") + " 件" +
                           (Searching || _data.Shortcuts.Count == 0 ? "" : "  (ドラッグ&ドロップで登録)"));
        }

        private void SetStatus(string text) { _status.Text = text; }

        private bool SelectAt(Point p)
        {
            int i = _list.IndexFromPoint(p);
            if (i < 0 || i >= _list.Items.Count || !_list.GetItemRectangle(i).Contains(p)) return false;
            _list.SelectedIndex = i;
            return true;
        }

        private void MoveSelection(int delta)
        {
            int count = _list.Items.Count;
            if (count == 0) return;
            _list.SelectedIndex = Math.Max(0, Math.Min(count - 1, _list.SelectedIndex + delta));
        }

        // ---- 操作 ----

        private void LaunchSelected(bool asAdmin)
        {
            var item = Selected;
            if (item == null) return;
            if (item.IsText) { ShowSnippet(item); return; }
            RunShell(item, () => Launcher.Launch(item, asAdmin), "「" + item.Name + "」を起動できませんでした。", () =>
            {
                CountUse(item);
                HideLauncher();
            });
        }

        private void OpenSelectedLocation()
        {
            var item = Selected;
            if (item == null || item.IsText || ShortcutFactory.IsUrl(item.Target)) return;
            RunShell(item, () => Launcher.OpenLocation(item), "「" + item.Name + "」の場所を開けませんでした。", () => { });
        }

        /// <summary>
        /// Windows に起動を頼む。共有フォルダはつながらないと長く待たされるので、別スレッドで行って画面を止めない。
        /// </summary>
        private void RunShell(ShortcutItem item, Action action, string errorText, Action succeeded)
        {
            if (_opening) return;
            Action<Exception> finish = error =>
            {
                _opening = false;
                if (error == null) { succeeded(); return; }
                RefreshStatus();
                var win32 = error as Win32Exception;
                if (win32 != null && win32.NativeErrorCode == 1223) return; // UAC でキャンセル
                if (!Visible) ShowLauncher();
                ShowError(errorText + "\n" + error.Message + "\n\n" + item.Target);
            };

            _opening = true;
            string path = Environment.ExpandEnvironmentVariables(item.Target);
            if (!PathProbe.IsNetwork(path))
            {
                finish(Try(action));
                return;
            }
            RefreshStatus();
            var thread = new Thread(() =>
            {
                var error = Try(() => { PathProbe.ThrowIfUnreachable(path); action(); });
                Post(() => finish(error));
            }) { IsBackground = true, Name = "launch" };
            thread.SetApartmentState(ApartmentState.STA); // シェル API の要件
            thread.Start();
        }

        private static Exception Try(Action action)
        {
            try { action(); return null; }
            catch (Exception ex) when (IsLaunchError(ex)) { return ex; }
        }

        private void ShowSnippet(ShortcutItem item)
        {
            CloseSnippetPanel();
            var panel = new SnippetPanel(item, _previousWindow);
            panel.Copied += () => { CountUse(item); _search.Clear(); RefreshList(); };
            panel.BackRequested += ShowLauncher; // 検索の状態は残してあるので、続きから選べる
            _snippetPanel = panel;
            panel.Show(); // 先に出してから一覧を隠す。逆だと他のアプリが前面に出てしまう。
            Hide();
        }

        private void CountUse(ShortcutItem item)
        {
            item.LaunchCount++;
            Save();
        }

        private void CloseSnippetPanel()
        {
            var panel = _snippetPanel;
            _snippetPanel = null;
            if (panel != null && !panel.IsDisposed) panel.Close();
        }

        private static bool IsLaunchError(Exception ex)
        {
            return ex is Win32Exception || ex is IOException || ex is InvalidOperationException || ex is ArgumentException;
        }

        private void AddWithDialog()
        {
            var item = new ShortcutItem { Group = _group ?? "" };
            using (var dialog = new EditForm(item, _data.Groups, "ショートカットの追加"))
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            AddItems(new[] { item });
        }

        private void AddTextWithDialog()
        {
            var item = new ShortcutItem { Group = _group ?? "" };
            using (var dialog = new TextForm(item, _data.Groups, "文字列の追加"))
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            AddItems(new[] { item });
        }

        private void AddItems(IEnumerable<ShortcutItem> items)
        {
            int added = 0, skipped = 0;
            ShortcutItem last = null;
            foreach (var item in items)
            {
                if (_data.Contains(item)) { skipped++; continue; }
                _data.MoveTo(item, item.Group);
                _data.Shortcuts.Add(item);
                last = item;
                added++;
            }
            if (added > 0)
            {
                Save();
                if (_group != null) _group = last.Group; // 追加した項目が見えるグループを表示する
                _search.Clear();
                RefreshList(last);
            }
            SetStatus((added == 1 ? "「" + last.Name + "」を登録しました" : added + " 件を登録しました") +
                      (skipped > 0 ? "(" + skipped + " 件は登録済み)" : ""));
        }

        private void EditSelected()
        {
            var item = Selected;
            if (item == null) return;
            using (Form dialog = item.IsText
                ? (Form)new TextForm(item, _data.Groups, "文字列の編集")
                : new EditForm(item, _data.Groups, "ショートカットの編集"))
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _data.MoveTo(item, item.Group); // 新しいグループ名が入力された場合に追加する
            Save();
            RefreshList(item);
        }

        private void DeleteSelected()
        {
            var item = Selected;
            if (item == null) return;
            if (MessageBox.Show(this, "「" + item.Name + "」を一覧から削除しますか?\n(元のファイルは削除されません)", AppTitle,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _data.Shortcuts.Remove(item);
            Save();
            RefreshList();
        }

        private void ShowSettings()
        {
            if (OwnedForms.Length > 0) return;
            NativeMethods.UnregisterHotKey(Handle, HotkeyId); // 入力欄で現在のキーも受け取れるように
            using (var dialog = new SettingsForm(_data.HotkeyEnabled, _data.HotkeyModifiers, _data.HotkeyKey, ExportData, ImportData))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _data.HotkeyEnabled = dialog.HotkeyEnabled;
                    _data.HotkeyModifiers = dialog.HotkeyModifiers;
                    _data.HotkeyKey = dialog.HotkeyKey;
                    Save();
                }
            }
            if (!RegisterHotkey())
                ShowError(HotkeyText() + " は他のアプリが使用中です。\n設定で別のキーを指定してください。");
        }

        // ---- エクスポートとインポート ----

        private void ExportData(IWin32Window owner)
        {
            string group, path;
            bool includeFiles;
            using (var form = new ExportForm(_data))
            {
                if (form.ShowDialog(owner) != DialogResult.OK) return;
                group = form.Group;
                includeFiles = form.IncludeFiles;
            }
            using (var d = new SaveFileDialog
            {
                Title = "エクスポート先", Filter = TransferFilter, DefaultExt = "zip",
                FileName = "ショートカット_" + DateTime.Now.ToString("yyyyMMdd") + ".zip"
            })
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                path = d.FileName;
            }
            try
            {
                var failed = WaitForm.Run(owner, "エクスポートしています...", () => Transfer.Export(_data, group, includeFiles, path));
                int count = _data.Shortcuts.FindAll(s => group == null || s.Group == group).Count;
                string message = count + " 件をエクスポートしました。\n" + path;
                if (failed.Count > 0)
                    message += "\n\n次の添付ファイルは読めなかったため、中身を入れていません。\n" + string.Join("\n", failed);
                MessageBox.Show(owner, message, AppTitle, MessageBoxButtons.OK,
                    failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
            catch (Exception ex) when (IsTransferError(ex))
            {
                MessageBox.Show(owner, "エクスポートできませんでした。\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ImportData(IWin32Window owner)
        {
            string path;
            using (var d = new OpenFileDialog { Title = "インポートするファイル", Filter = TransferFilter + "|保存データ (*.json)|*.json" })
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                path = d.FileName;
            }
            try
            {
                var package = WaitForm.Run(owner, "ファイルを読んでいます...", () => Transfer.Open(path));
                bool replace;
                using (var form = new ImportForm(path, package, _data.Shortcuts.Count))
                {
                    if (form.ShowDialog(owner) != DialogResult.OK) return;
                    replace = form.Replace;
                }
                if (replace && _data.Shortcuts.Count > 0 && MessageBox.Show(owner,
                        "今の登録 " + _data.Shortcuts.Count + " 件を消して、ファイルの " + package.Data.Shortcuts.Count + " 件に置き換えます。よろしいですか?",
                        AppTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;

                // 控えと添付の取り出しが済むまで、今の登録には触らない。
                string backup = WaitForm.Run(owner, "インポートしています...", () =>
                {
                    string file = _store.NewBackupPath(DateTime.Now);
                    Transfer.Export(_data, null, false, file);
                    Transfer.ExtractFiles(package, _store.FilesFolder);
                    return file;
                });
                var result = Transfer.Apply(_data, package, replace);
                Save();
                _group = null;
                _search.Clear();
                RefreshList();
                MessageBox.Show(owner, result.Added + " 件をインポートしました。" +
                    (result.Skipped > 0 ? "\n" + result.Skipped + " 件は登録済みのため飛ばしました。" : "") +
                    "\n\nインポート前の登録の控え:\n" + backup, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) when (IsTransferError(ex))
            {
                MessageBox.Show(owner, "インポートできませんでした。今の登録は変わっていません。\n" + ex.Message, AppTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private const string TransferFilter = "エクスポートファイル (*.zip)|*.zip";

        private static bool IsTransferError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                   ex is ArgumentException || ex is NotSupportedException;
        }

        private void Save()
        {
            try { _store.Save(_data); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("保存できませんでした。\n" + ex.Message);
            }
        }

        private void ShowError(string message)
        {
            MessageBox.Show(this, message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ---- 表示と常駐 ----

        public void ShowLauncher()
        {
            RememberPreviousWindow();
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (OwnedForms.Length > 0) { OwnedForms[0].Activate(); return; }
            NativeMethods.SetForegroundWindow(Handle);
            CloseSnippetPanel();
            _search.Focus();
            _search.SelectAll();
        }

        private void RememberPreviousWindow()
        {
            var window = NativeMethods.ForegroundOfOtherApp();
            if (window != IntPtr.Zero) _previousWindow = window;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            Post(RememberPreviousWindow); // 切り替えが済んでから調べる
        }

        private void HideLauncher()
        {
            Hide();
            _search.Clear();
            RefreshList();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (_startHidden)
            {
                // 自動起動時はウィンドウを出さず、ホットキー用のハンドルだけ作る。
                _startHidden = false;
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!RegisterHotkey())
                _tray.ShowBalloonTip(5000, AppTitle,
                    HotkeyText() + " は他のアプリが使用中です。設定で別のキーを指定してください。", ToolTipIcon.Warning);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            base.OnHandleDestroyed(e);
        }

        /// <summary>呼び出しキーを使う設定なら登録する。他のアプリと重なって使えないときだけ false。</summary>
        private bool RegisterHotkey()
        {
            HelpForm.Hotkey = HotkeyText();
            return !_data.HotkeyEnabled || NativeMethods.RegisterHotKey(Handle, HotkeyId,
                (uint)_data.HotkeyModifiers | NativeMethods.MOD_NOREPEAT, (uint)_data.HotkeyKey);
        }

        private string HotkeyText() { return SettingsForm.Describe(_data.HotkeyModifiers, _data.HotkeyKey); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                if (Visible && ActiveForm == this) HideLauncher();
                else ShowLauncher();
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !_exiting)
            {
                e.Cancel = true;
                HideLauncher();
                if (!_data.TrayNoticeShown)
                {
                    _data.TrayNoticeShown = true;
                    Save();
                    _tray.ShowBalloonTip(5000, AppTitle,
                        "常駐しています。" + (_data.HotkeyEnabled ? HotkeyText() + " か、" : "") + "このアイコンのクリックで開きます。終了は右クリックから。", ToolTipIcon.Info);
                }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tray.Dispose();
            base.Dispose(disposing);
        }

        // ---- キーボード ----

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool inButtons = !_search.Focused && !_list.Focused;
            int page = Math.Max(1, _list.ClientSize.Height / _list.ItemHeight - 1);
            switch (keyData)
            {
                case Keys.Escape:
                    if (_search.TextLength > 0) _search.Clear(); else HideLauncher();
                    return true;
                case Keys.Enter: if (inButtons) break; LaunchSelected(false); return true;
                case Keys.Control | Keys.Enter: LaunchSelected(true); return true;
                case Keys.Up: MoveSelection(-1); return true;
                case Keys.Down: MoveSelection(1); return true;
                case Keys.PageUp: MoveSelection(-page); return true;
                case Keys.PageDown: MoveSelection(page); return true;
                case Keys.Control | Keys.Tab: CycleGroup(1); return true;
                case Keys.Control | Keys.Shift | Keys.Tab: CycleGroup(-1); return true;
                case Keys.Control | Keys.N: AddWithDialog(); return true;
                case Keys.Control | Keys.T: AddTextWithDialog(); return true;
                case Keys.Control | Keys.O: OpenSelectedLocation(); return true;
                case Keys.Control | Keys.F: _search.Focus(); _search.SelectAll(); return true;
                case Keys.F1: HelpForm.Open(this, null); return true;
                case Keys.F2: EditSelected(); return true;
                case Keys.Delete: if (!_list.Focused) break; DeleteSelected(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- ドラッグ&ドロップ ----

        /// <summary>一覧の項目を左のグループへ動かすドラッグを始める。</summary>
        private void DragSelected(Point p)
        {
            var size = SystemInformation.DragSize;
            if (Math.Abs(p.X - _dragStart.X) < size.Width && Math.Abs(p.Y - _dragStart.Y) < size.Height) return;
            if (Selected == null || _data.Groups.Count == 0 || !SelectAt(_dragStart)) return;
            DoDragDrop(new DataObject(typeof(ShortcutItem).FullName, Selected), DragDropEffects.Move);
            SetDropIndex(-1);
        }

        private static ShortcutItem DraggedItem(IDataObject data)
        {
            return data.GetData(typeof(ShortcutItem).FullName) as ShortcutItem;
        }

        private void SetDropIndex(int index)
        {
            if (_dropIndex == index) return;
            _dropIndex = index;
            _groups.Invalidate();
        }

        /// <summary>登録できるものが画面の上にある間、一覧に色を付けて下の欄で知らせる。null で元に戻す。</summary>
        private void ShowDropHint(string text)
        {
            if (text == null && !_dropHint) return;
            _dropHint = text != null;
            _list.BackColor = _empty.BackColor = text == null ? BackColor : Color.FromArgb(239, 246, 255);
            _status.ForeColor = text == null ? Color.DimGray : Color.FromArgb(37, 99, 235);
            if (text == null) RefreshStatus(); else SetStatus(text);
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            if (DraggedItem(e.Data) != null) _dropEffect = DragDropEffects.Move;
            else if (!DropData.HasFiles(e.Data) && DropData.TextItem(e.Data) == null) _dropEffect = DragDropEffects.None;
            else _dropEffect = DropData.Effect(e);
            OnDragOver(e);
            base.OnDragEnter(e);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            int index = GroupIndexAt(_groups.PointToClient(new Point(e.X, e.Y)));
            bool moving = _dropEffect == DragDropEffects.Move;
            if (moving && index >= 0 && GroupAt(index).Key == null) index = -1; // 「すべて」へは移動できない
            e.Effect = moving && index < 0 ? DragDropEffects.None : _dropEffect;
            SetDropIndex(_dropEffect == DragDropEffects.None ? -1 : index);
            if (!moving && _dropEffect != DragDropEffects.None)
            {
                string group = index >= 0 ? GroupAt(index).Key : _group;
                ShowDropHint("離すと" + (string.IsNullOrEmpty(group) ? "" : "「" + group + "」に") + "登録します");
            }
            base.OnDragOver(e);
        }

        protected override void OnDragLeave(EventArgs e)
        {
            SetDropIndex(-1);
            ShowDropHint(null);
            base.OnDragLeave(e);
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            int index = _dropIndex;
            SetDropIndex(-1);
            ShowDropHint(null);
            string group = (index >= 0 ? GroupAt(index).Key : _group) ?? "";

            var moved = DraggedItem(e.Data);
            var items = new List<ShortcutItem>();
            if (moved != null) { if (index >= 0) MoveItem(moved, group); }
            else
            {
                if (DropData.HasFiles(e.Data)) foreach (var f in DropData.Files(e.Data)) items.Add(ShortcutFactory.FromPath(f));
                else { var item = DropData.TextItem(e.Data); if (item != null) items.Add(item); }
                foreach (var item in items) item.Group = group;
                if (items.Count > 0) AddItems(items);
            }
            base.OnDragDrop(e);
        }
    }
}
