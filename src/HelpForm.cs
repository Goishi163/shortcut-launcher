using System.Drawing;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    /// <summary>使い方の画面。左で項目を選び、右で読む。</summary>
    internal sealed class HelpForm : Form
    {
        /// <summary>説明文に出す、現在の呼び出しキー。</summary>
        public static string Hotkey = "";

        private readonly ListBox _topics = new ListBox();
        private readonly RichTextBox _body = new RichTextBox();
        private readonly Font _titleFont, _headingFont;

        public static void Open(IWin32Window owner, string topic)
        {
            using (var form = new HelpForm(topic)) form.ShowDialog(owner);
        }

        private HelpForm(string topic)
        {
            Text = "ヘルプ(バージョン " + typeof(HelpForm).Assembly.GetName().Version.ToString(3) + ")";
            Font = SystemFonts.MessageBoxFont;
            _titleFont = new Font(Font.FontFamily, Font.Size + 5, FontStyle.Bold);
            _headingFont = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Px(760), Px(520));
            MinimumSize = new Size(Px(520), Px(320));
            MinimizeBox = ShowInTaskbar = ShowIcon = false;
            BackColor = Color.White;

            _topics.Dock = DockStyle.Left;
            _topics.Width = Px(200);
            _topics.BorderStyle = BorderStyle.None;
            _topics.IntegralHeight = false;
            _topics.BackColor = Color.FromArgb(245, 246, 248);
            _topics.DrawMode = DrawMode.OwnerDrawFixed;
            _topics.ItemHeight = Px(34);
            _topics.AccessibleName = "ヘルプの項目";
            _topics.DrawItem += DrawTopic;
            _topics.SelectedIndexChanged += (s, e) => ShowTopic((HelpTopic)_topics.SelectedItem);

            _body.Dock = DockStyle.Fill;
            _body.ReadOnly = true;
            _body.BorderStyle = BorderStyle.None;
            _body.BackColor = Color.White;
            _body.DetectUrls = false;
            _body.LanguageOption = RichTextBoxLanguageOptions.UIFonts; // 英数字だけ別の書体になるのを防ぐ
            _body.ScrollBars = RichTextBoxScrollBars.Vertical;
            _body.AccessibleName = "説明";
            var bodyPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(20), Px(16), Px(8), Px(12)) };
            bodyPanel.Controls.Add(_body);

            Controls.Add(bodyPanel);
            Controls.Add(_topics);

            _topics.Items.AddRange(HelpTopic.Load(Hotkey).ToArray());
            int index = topic == null ? 0 : _topics.FindStringExact(topic);
            Load += (s, e) => _topics.SelectedIndex = index < 0 ? 0 : index;
            ActiveControl = _topics;
        }

        private int Px(int value) { return value * DeviceDpi / 96; }

        private void DrawTopic(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? Color.FromArgb(219, 234, 254) : _topics.BackColor))
                e.Graphics.FillRectangle(back, e.Bounds);
            var r = new Rectangle(e.Bounds.X + Px(14), e.Bounds.Y, e.Bounds.Width - Px(18), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, _topics.Items[e.Index].ToString(), Font, r, Color.FromArgb(24, 24, 27),
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private void ShowTopic(HelpTopic topic)
        {
            _body.Clear();
            Append(topic.Title, _titleFont, Color.FromArgb(24, 24, 27), 0);
            Append("", Font, Color.Black, 0);
            foreach (var line in topic.Lines)
            {
                if (line.StartsWith("## ")) Append(line.Substring(3), _headingFont, Color.FromArgb(37, 99, 235), 0);
                else Append(line, Font, Color.FromArgb(40, 40, 46), line.IndexOf('\t') > 0 ? Px(150) : HangingIndent(line));
            }
            _body.Select(0, 0);
            _body.ScrollToCaret();
        }

        /// <summary>「・」や「1. 」で始まる行は、折り返した 2 行目以降を本文にそろえる。</summary>
        private int HangingIndent(string line)
        {
            if (line.StartsWith("・")) return TextRenderer.MeasureText("・", Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (line.Length > 3 && char.IsDigit(line[0]) && line[1] == '.')
                return TextRenderer.MeasureText("1. ", Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            return 0;
        }

        private void Append(string text, Font font, Color color, int hanging)
        {
            _body.Select(_body.TextLength, 0);
            _body.SelectionHangingIndent = hanging;
            _body.SelectionTabs = hanging > 0 ? new[] { hanging } : new int[0];
            _body.SelectionFont = font;
            _body.SelectionColor = color;
            _body.SelectedText = text + "\n";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape || keyData == Keys.F1) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { _titleFont.Dispose(); _headingFont.Dispose(); }
        }
    }
}
