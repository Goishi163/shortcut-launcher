using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    /// <summary>エクスポートする範囲を選ぶ。</summary>
    internal sealed class ExportForm : DialogBase
    {
        private readonly ComboBox _target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox _files = new CheckBox { Text = "添付ファイルの中身も入れる", AutoSize = true, Checked = true };
        private readonly List<string> _groups;

        protected override string HelpTopicName { get { return HelpTopic.Transfer; } }

        /// <summary>null ならすべて、"" なら未分類。</summary>
        public string Group { get { return _groups[_target.SelectedIndex]; } }
        public bool IncludeFiles { get { return _files.Checked; } }

        public ExportForm(AppData data) : base("エクスポート", 360)
        {
            _groups = new List<string> { null };
            _groups.AddRange(data.Groups);
            if (data.Groups.Count > 0) _groups.Add("");
            foreach (var g in _groups)
            {
                int count = data.Shortcuts.Count(s => g == null || s.Group == g);
                _target.Items.Add((g == null ? "すべて" : g == "" ? "未分類" : g) + "(" + count + " 件)");
            }
            _target.SelectedIndex = 0;

            AddRow("対象", _target);
            AddRow(null, _files);
            AddRow(null, new Label { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(Px(360), 0),
                Text = "登録した文章もそのまま入ります。人に渡すときは中身に注意してください。" });
            AddOkCancel(() => DialogResult = DialogResult.OK);
        }
    }

    /// <summary>インポートの方法を選ぶ。</summary>
    internal sealed class ImportForm : DialogBase
    {
        private readonly RadioButton _add = new RadioButton { Text = "今の登録に追加する(同じものは飛ばします)", AutoSize = true, Checked = true };
        private readonly RadioButton _replace = new RadioButton { Text = "今の登録を消して、置き換える", AutoSize = true };

        protected override string HelpTopicName { get { return HelpTopic.Transfer; } }

        public bool Replace { get { return _replace.Checked; } }

        public ImportForm(string path, Transfer.Package package, int currentCount) : base("インポート", 380)
        {
            AddRow("ファイル", new Label { Text = Path.GetFileName(path), UseMnemonic = false, AutoSize = true, MaximumSize = new Size(Px(380), 0) });
            AddRow("内容", new Label { AutoSize = true, Text = package.Data.Shortcuts.Count + " 件、グループ " + package.Data.Groups.Count +
                " 個、添付ファイル " + package.FileCount + " 個" });
            AddRow("方法", _add);
            AddRow(null, _replace);
            AddRow(null, new Label { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(Px(380), 0),
                Text = "どちらの場合も、今の登録(" + currentCount + " 件)の控えを先に自動で保存します。" });
            AddOkCancel(() => DialogResult = DialogResult.OK);
        }
    }

    /// <summary>時間のかかる処理の間、画面を固めずに待つための小窓。</summary>
    internal sealed class WaitForm : DialogBase
    {
        private readonly Task _task;

        private WaitForm(string text, Task task) : base("お待ちください", 260)
        {
            _task = task;
            ControlBox = false;
            AddRow(null, new Label { Text = text, AutoSize = true });
            AddRow(null, new ProgressBar { Style = ProgressBarStyle.Marquee, Size = new Size(Px(260), Px(16)) });
            Shown += (s, e) => _task.ContinueWith(t => Post(Close));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_task.IsCompleted) e.Cancel = true;
            base.OnFormClosing(e);
        }

        /// <summary>別スレッドで実行して結果を返す。中で起きた例外はそのまま投げる。すぐ終われば小窓は出さない。</summary>
        public static T Run<T>(IWin32Window owner, string text, Func<T> work)
        {
            var task = Task.Run(work);
            if (!((IAsyncResult)task).AsyncWaitHandle.WaitOne(300))
                using (var form = new WaitForm(text, task)) form.ShowDialog(owner);
            return task.GetAwaiter().GetResult();
        }
    }
}
